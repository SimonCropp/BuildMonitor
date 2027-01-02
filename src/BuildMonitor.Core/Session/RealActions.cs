/// <summary>
/// The <see cref="MonitorActions"/> the app runs with. Anything slow goes to the thread pool
/// and reports back through the host; the applier that asked has long since returned.
/// </summary>
static class RealActions
{
    public static MonitorActions Create(SessionHost host, Poller poller, LocalRepoWatcher repos, ArtifactStore artifacts, ISecretStore secrets, SignInCoordinator signIn, IRunAtLogin runAtLogin, HttpMessageHandler handler, ChooserRequest chooser)
    {
        var outcomes = new ActionOutcomes();
        return new(
            OpenUrl: LinkLauncher.OpenUrl,
            SaveSettings: settings =>
            {
                // The applier saves from inside the host's mutation, so what the host holds is still
                // the state from before the change being saved.
                var current = host.State;
                DeferralLog.Changed(current.Settings.Deferrals, settings.Deferrals, current.Builds, current.PullRequests, DateTimeOffset.UtcNow);
                poller.Sync(settings);
                repos.Sync(settings.CodeDirectory);
                // Queued here, in the order the changes were made, rather than by the task that
                // writes, which the pool is free to run after a later save's.
                SettingsHelper.Queue(settings);
                Background(SettingsHelper.Flush, host, outcomes, "Saving settings");
            },
            Refresh: poller.Refresh,
            Retry: build => Background(
                () => poller.Retry(build, Cancel.None),
                host,
                outcomes,
                $"Retrying {build.PipelineName}",
                $"Retried {build.PipelineName} {build.RunNumberLabel()}".TrimEnd(),
                build.ConnectionId),
            Cancel: build => Background(
                () => poller.Cancel(build, Cancel.None),
                host,
                outcomes,
                $"Cancelling {build.PipelineName}",
                $"Cancelled {build.PipelineName} {build.RunNumberLabel()}".TrimEnd(),
                build.ConnectionId),
            RunNext: build => Background(
                () => poller.RunNext(build, Cancel.None),
                host,
                outcomes,
                $"Moving {build.PipelineName} to the front of the queue",
                // Without the run number the other two carry: a build still in the queue often has
                // none yet, since several of the services only number a run once it starts.
                $"Moved {build.PipelineName} to the front of the queue",
                build.ConnectionId,
                ActionFailure.DescribeRunNext),
            CopyLog: build => _ = Task.Run(async () =>
            {
                var name = $"{build.PipelineName} {build.RunNumberLabel()}".TrimEnd();
                try
                {
                    var log = await poller.FetchLog(build, Cancel.None);
                    host.Mutate(_ =>
                    {
                        if (log.Length == 0)
                        {
                            return MonitorSession.SetStatus(_, $"{name} has no log to copy");
                        }

                        return MonitorSession.Copy(_, log, $"Copied the log of {name}");
                    });
                }
                catch (Exception exception)
                {
                    Log.Error(exception, "Copying the log of {Build} failed", name);
                    host.Mutate(_ => MonitorSession.SetStatus(_, $"Copying the log of {name} failed: {exception.Message}"));
                }
            }),
            // Every way out of here ends the triage, through Triaged or TriageFailed, or the row's
            // chip would stay busy and refuse the click that could start it again.
            Triage: (build, fix) => _ = Task.Run(async () =>
            {
                var name = $"{build.PipelineName} {build.RunNumberLabel()}".TrimEnd();
                try
                {
                    // Before the download rather than after it, which is when freeing the disk
                    // actually helps, and on the task that already catches and logs.
                    artifacts.Sweep();
                    // Through the same projection the MCP tools read, so the prompt on the clipboard
                    // and the one an assistant composes describe a build identically.
                    if (Snapshot.Find(host.State, build.Key, DateTimeOffset.UtcNow) is not { } dto)
                    {
                        host.Mutate(_ => MonitorSession.TriageFailed(_, build, $"{name} is no longer in the build list"));
                        return;
                    }

                    var files = await ArtifactCollector.Collect(artifacts, poller, build, Cancel.None);
                    // fix is what the user chose from the menu, never decided here: this text lands in
                    // whatever session they paste it into, and authorising edits there is theirs to do.
                    var prompt = TriagePrompt.One(dto, files, fix);
                    // Looked for again now rather than taken from the state: the download can take
                    // minutes, long enough for the app to have been installed or removed.
                    var installed = Assistants.Installed();
                    var assistant = Assistants.Resolve(host.State.Settings.TriageAssistant, installed);
                    var (opened, lead) = PromptHandoff.Hand($"a {(fix ? "fix" : "triage")} prompt for {name}", prompt, dto.Directory ?? "", assistant, OpenAssistant);
                    host.Mutate(_ => MonitorSession.Triaged(MonitorSession.FoundAssistants(_, installed), build, prompt, Collected(lead, files), opened));
                }
                catch (Exception exception)
                {
                    Log.Error(exception, "Collecting {Build} for triage failed", name);
                    var what = fix ? $"Preparing a fix for {name}" : $"Triaging {name}";
                    host.Mutate(_ => MonitorSession.TriageFailed(_, build, ActionFailure.Describe(_, build.ConnectionId, what, exception)));
                }
            }),
            FindAssistants: () => _ = Task.Run(() =>
            {
                var found = Assistants.Installed();
                host.Mutate(_ => MonitorSession.FoundAssistants(_, found));
            }),
            FindGitHubDesktop: () => _ = Task.Run(() => GitHubDesktop.Find(host, GitHubDesktop.Installed, GitHubDesktop.Waits)),
            OpenAssistant: OpenAssistant,
            SignIn: signIn.Start,
            CancelSignIn: signIn.Abandon,
            Test: (connection, token, testId) => _ = Task.Run(async () =>
            {
                try
                {
                    var result = await poller.Test(connection, token, Cancel.None);
                    var message = result.Describe(ProviderDescriptors.Get(connection.ProviderId));
                    host.Mutate(_ => MonitorSession.TestCompleted(_, testId, result.Ok, message));
                }
                catch (Exception exception)
                {
                    host.Mutate(_ => MonitorSession.TestCompleted(_, testId, false, exception.Message));
                }
            }),
            StoreSecret: (key, secret) => Secret(() => secrets.Write(key, secret), "Storing", key),
            DeleteSecret: key => Secret(() => secrets.Delete(key), "Deleting", key),
            BrowseDirectory: chooser.Ask,
            OpenLogs: Logging.OpenDirectory,
            OpenDirectory: OpenDirectory,
            RaiseIssue: IssueLauncher.Launch,
            RunningServers: McpServers.Find,
            CheckForUpdate: () => _ = Task.Run(async () =>
            {
                UpdateCheck check;
                try
                {
                    check = await UpdateCheck.Fetch(handler, Cancel.None);
                    Log.Information("Newest version published is {Newest}, running {Running}", check.Newest, VersionReader.VersionString);
                }
                catch (Exception exception)
                {
                    Log.Warning(exception, "Could not check {Index} for a newer version", UpdateCheck.Index);
                    check = UpdateCheck.Failed(exception.Message);
                }

                host.Mutate(_ => MonitorSession.UpdateChecked(_, check));
            }),
            Update: Updater.Start,
            SetRunAtLogin: enabled =>
            {
                try
                {
                    runAtLogin.Set(enabled);
                    return null;
                }
                catch (Exception exception)
                {
                    Log.Error(exception, "Could not change run at login");
                    return $"Run at startup failed: {exception.Message}";
                }
            });
    }

    /// <summary>
    /// The secret store's failure as words for the page, rather than an exception out of the
    /// applier, which ran it inside the frame loop and so ended the tray. The store is the desktop's:
    /// a locked keyring, a Keychain that says no, or no Secret Service running at all on a bare
    /// window manager. The key is logged and the secret never is.
    /// </summary>
    static string? Secret(Action work, string doing, string key)
    {
        try
        {
            work();
            return null;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "{Doing} the credential {Key} failed", doing, key);
            return exception.Message;
        }
    }

    /// <summary>
    /// A checkout's folder in the desktop's file manager. One deleted since its row was drawn
    /// opens nothing and is not created, which PlatformHeads' <see cref="FileManager"/> sees to.
    /// </summary>
    static void OpenDirectory(string directory)
    {
        if (!FileManager.TryOpen(directory, out var error))
        {
            Log.Error(error, "Could not open {Directory}", directory);
        }
    }

    /// <summary>
    /// The link is not logged: it carries the whole prompt, commit messages and paths included, and
    /// the log is what goes on an issue.
    /// </summary>
    static bool OpenAssistant(string link)
    {
        if (LinkOpener.TryOpen(link, out var error))
        {
            return true;
        }

        Log.Error(error, "Could not open a prompt's link ({Length} characters)", link.Length);
        return false;
    }

    /// <summary>
    /// What the status line says once a triage lands. It names the directory because this is the
    /// only place the user, as opposed to the assistant reading the prompt, finds out where the
    /// files went, and shortens it because the line is cut off where the window ends.
    /// </summary>
    /// <param name="copied">What became of the prompt, from <see cref="PromptHandoff.Hand"/>.</param>
    static string Collected(string copied, TriageFilesDto triage)
    {
        var files = triage.Files;
        if (files.Count == 0)
        {
            return $"{copied}: it published no artifacts and has no log";
        }

        if (files is [ArtifactCollector.LogName])
        {
            return $"{copied}: the log only, in {ShortPath.Of(triage.Directory)}";
        }

        return $"{copied}: {files.Count} files in {ShortPath.Of(triage.Directory)}";
    }

    /// <summary>
    /// Whether the service answered and said no, such as retrying a run already running or
    /// cancelling one that has finished. Logged as an error with its stack, each read as a bug in
    /// this app on an issue. A 401 is not one: a dead token needs a sign-in, so it stays an error.
    /// </summary>
    internal static bool Refused(Exception exception)
    {
        if (exception is AuthException auth)
        {
            return auth.Status == HttpStatusCode.Forbidden;
        }

        if (exception is HttpRequestException { StatusCode: { } status })
        {
            var code = (int) status;
            return code is >= 400 and < 500 &&
                   status is not (HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests);
        }

        return false;
    }

    static void Background(Func<Task> work, SessionHost host, ActionOutcomes outcomes, string what, string? done = null, string? connectionId = null, Func<SessionState, string?, string, Exception, string>? describe = null) =>
        _ = Task.Run(async () =>
        {
            try
            {
                await work();
                if (done is not null)
                {
                    host.Mutate(_ => outcomes.Succeeded(_, done));
                }
            }
            catch (Exception exception)
            {
                if (Refused(exception))
                {
                    Log.Warning("{What} was refused: {Reason}", what, exception.Message);
                }
                else
                {
                    Log.Error(exception, "{What} failed", what);
                }

                var failure = describe ?? ActionFailure.Describe;
                host.Mutate(_ => outcomes.Failed(_, failure(_, connectionId, what, exception)));
            }
        });
}
