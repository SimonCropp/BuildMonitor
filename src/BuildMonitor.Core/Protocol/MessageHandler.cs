/// <summary>
/// Answers the socket. Reads go straight to the state; actions go through the poller, which
/// is what the window's own retry does, so the two cannot disagree.
/// </summary>
sealed class MessageHandler(SessionHost host, Poller poller, Action<string> openUrl, Action<WindowCommand> window, ArtifactStore artifacts, Func<DateTimeOffset>? clock = null)
{
    public async Task<Response> Handle(Message message)
    {
        var state = host.State;
        var now = clock?.Invoke() ?? DateTimeOffset.UtcNow;
        var context = DtoContext.Default;
        switch (message.Verb)
        {
            case Verb.Ping:
                return Response.Success(VersionReader.VersionString);
            case Verb.Show:
                host.Mutate(MonitorSession.Show);
                window(WindowCommand.Show);
                return Response.Success();
            case Verb.Hide:
                host.Mutate(MonitorSession.Hide);
                window(WindowCommand.Hide);
                return Response.Success();
            case Verb.Quit:
                host.Mutate(MonitorSession.Quit);
                return Response.Success();
            case Verb.List:
                return Response.Success(Snapshot.Builds(state, now), context.ListBuildDto);
            case Verb.Failing:
                return Response.Success(Snapshot.Failing(state, now), context.ListBuildDto);
            case Verb.Rows:
                return Response.Success(Snapshot.Rows(state, now), context.BuildListDto);
            case Verb.Deferred:
                return Response.Success(Snapshot.Deferred(state, now), context.ListBuildDto);
            case Verb.PullRequests:
                return Response.Success(Snapshot.PullRequests(state), context.PullRequestListDto);
            case Verb.CodeAlerts:
                return Response.Success(Snapshot.CodeAlerts(state), context.CodeAlertListDto);
            case Verb.PullRequestComments:
            {
                // Said apart from one it does not hold, since only the user can turn them on.
                if (!state.Settings.ShowPullRequests)
                {
                    return Response.Error("The user has turned pull requests off, so none is held: Show pull requests in the tray's options turns them on");
                }

                if (PullRequestList.Find(state, message.Key) is not { } pullRequest)
                {
                    return Response.Error($"No open pull request at {message.Key} is held: list_pull_requests lists the url of each");
                }

                var comments = await poller.FetchComments(pullRequest, Cancel.None);
                return Response.Success(CommentLimit.Take(comments, message.Body == CommentLimit.WithResolved), context.PullRequestCommentsDto);
            }
            case Verb.Get:
            {
                if (message.Run is not null)
                {
                    if (message.Key is null ||
                        Snapshot.Find(state, message.Key, message.Run, now) is not { } run)
                    {
                        return Response.Error(NoRun(message));
                    }

                    return Response.Success(run, context.BuildDto);
                }

                if (message.Key is null ||
                    Snapshot.Find(state, message.Key, now) is not { } build)
                {
                    return Response.Error($"No build with key {message.Key}");
                }

                return Response.Success(build, context.BuildDto);
            }
            case Verb.Runs:
            {
                if (message.Key is null ||
                    Snapshot.Runs(state, message.Key, now) is not { } runs)
                {
                    return Response.Error($"No pipeline with key {message.Key}");
                }

                return Response.Success(runs, context.ListBuildDto);
            }
            case Verb.PushRuns:
            {
                if (message.Key is null ||
                    message.Body is null ||
                    Snapshot.Push(state, message.Key, message.Body, now) is not { } runs)
                {
                    return Response.Error($"No run {message.Body} of {message.Key}");
                }

                if (runs.Count == 0)
                {
                    return Response.Error($"Run {message.Body} of {message.Key} has no commit, so the runs of its push cannot be told apart");
                }

                return Response.Success(runs, context.ListBuildDto);
            }
            case Verb.Pipelines:
                return Response.Success(Snapshot.Pipelines(state), context.ListPipelineDto);
            case Verb.Refresh:
                // Refused rather than answered as though a poll had started: a mistyped id would
                // otherwise leave whoever asked waiting on a refresh that never happens.
                if (!string.IsNullOrEmpty(message.Key) &&
                    state.Connections.All(_ => _.Connection.Id != message.Key))
                {
                    return Response.Error($"No connection with id {message.Key}");
                }

                poller.Refresh(string.IsNullOrEmpty(message.Key) ? null : message.Key);
                return Response.Success();
            case Verb.Nudge:
            {
                // Refused for the same reason as a mistyped connection id.
                if (Resolve(state, message.Key) is not { } build)
                {
                    return Response.Error($"No build with key {message.Key}");
                }

                poller.Nudge(build);
                return Response.Success();
            }
            case Verb.Retry:
            case Verb.Cancel:
            case Verb.RunNext:
            {
                var build = Resolve(state, message.Key);
                if (build is null)
                {
                    return Response.Error($"No build with key {message.Key}");
                }

                if (message.Verb == Verb.Retry)
                {
                    if (!build.Retryable())
                    {
                        return Response.Error("That build cannot be retried");
                    }

                    await poller.Retry(build, Cancel.None);
                    host.Mutate(_ => MonitorSession.SetStatus(_, $"Retried {build.PipelineName} {build.RunNumberLabel()}".TrimEnd()));
                    return Response.Success("Retried");
                }

                if (message.Verb == Verb.RunNext)
                {
                    // Through the same check the chip is drawn from, so an assistant cannot ask for
                    // something a click could not: the service has the call, and the run is still
                    // queued rather than already going.
                    if (MonitorSession.Descriptor(state, build) is not { } descriptor ||
                        !build.CanRunNext(descriptor))
                    {
                        return Response.Error("That build cannot be moved to the front of the queue");
                    }

                    await poller.RunNext(build, Cancel.None);
                    host.Mutate(_ => MonitorSession.SetStatus(_, $"Moved {build.PipelineName} to the front of the queue"));
                    return Response.Success("Moved to the front of the queue");
                }

                if (!build.CanCancel)
                {
                    return Response.Error("That build cannot be cancelled");
                }

                await poller.Cancel(build, Cancel.None);
                host.Mutate(_ => MonitorSession.SetStatus(_, $"Cancelled {build.PipelineName} {build.RunNumberLabel()}".TrimEnd()));
                return Response.Success("Cancelled");
            }
            case Verb.Connections:
                return Response.Success(Snapshot.Connections(state), context.ListConnectionDto);
            case Verb.Summary:
                return Response.Success(Snapshot.Summary(state, now), context.SummaryDto);
            case Verb.Open:
            {
                var build = Resolve(state, message.Key);
                if (build is null)
                {
                    return Response.Error($"No build with key {message.Key}");
                }

                var url = message.Body switch
                {
                    "branch" => build.BranchUrl,
                    "pr" => build.PullRequestUrl,
                    _ => build.BuildUrl
                };
                if (url is null)
                {
                    return Response.Error($"That build has no {message.Body} link");
                }

                openUrl(url);
                return Response.Success(url);
            }
            case Verb.Log:
            {
                var build = Resolve(state, message);
                if (build is null)
                {
                    return Response.Error(NotFound(message));
                }

                var log = await poller.FetchLog(build, Cancel.None);
                if (log.Length == 0)
                {
                    return Response.Error("That build has no log");
                }

                return Response.Success(LogTail.Take(log, Lines(message.Body)));
            }
            case Verb.Triage:
            {
                var build = Resolve(state, message);
                if (build is null)
                {
                    return Response.Error(NotFound(message));
                }

                if (!build.LogCopyable())
                {
                    return Response.Error("That build did not fail, so there is nothing to collect");
                }

                // Unlike the chip, this does not ask for a local checkout. The chip's promise is to
                // triage the code the user has here; a tool may be asked for a test report on a
                // build nobody has cloned, and the prompt already handles a build with no directory.
                artifacts.Sweep();
                var files = await ArtifactCollector.Collect(artifacts, poller, build, Cancel.None);
                return Response.Success(files, context.TriageFilesDto);
            }
            default:
                return Response.Error($"Unknown verb {message.Verb}");
        }
    }

    /// <summary>
    /// The build a key names as its row has it, and otherwise the newest run the tray holds on that
    /// key, as get_build finds a deferred one. A lane carries the pull request an older run of its
    /// branch named, which its own run may not, so opening the pull request of a build list_builds
    /// showed with one would find none.
    /// <para>
    /// Newest, not first: the tray holds a branch's runs in no order a key can lean on, so a deferred
    /// pipeline, which has no row, was retried, cancelled or opened at whichever of its runs came
    /// first, while get_build had described its newest. The filtered builds, as get_build reads them,
    /// so a key the filters hide is refused here as it is there.
    /// </para>
    /// </summary>
    static Build? Resolve(SessionState state, string? key)
    {
        if (RowProjection.Builds(state).FirstOrDefault(_ => _.HasKey(key)) is { } row)
        {
            return row;
        }

        Build? newest = null;
        foreach (var build in Filters.Apply(state.Settings.Filters, state.Builds))
        {
            if (build.HasKey(key) &&
                (newest is null ||
                 (build.Ordering ?? DateTimeOffset.MinValue) > (newest.Ordering ?? DateTimeOffset.MinValue)))
            {
                newest = build;
            }
        }

        return newest;
    }

    /// <summary>
    /// The build a message names: the run its run line gives, where it gives one, and otherwise
    /// the one the key shows. Runs on one branch share the key, so an older failure list_runs
    /// listed is reached only by its number.
    /// </summary>
    static Build? Resolve(SessionState state, Message message)
    {
        if (message.Run is null)
        {
            return Resolve(state, message.Key);
        }

        if (message.Key is null)
        {
            return null;
        }

        return Snapshot.RunOf(state, message.Key, message.Run);
    }

    static string NotFound(Message message)
    {
        if (message.Run is null)
        {
            return $"No build with key {message.Key}";
        }

        return NoRun(message);
    }

    /// <summary>
    /// Points at list_runs, which says which runs are held: a run past the window the tray polls is
    /// one it no longer has, and the number alone does not say whether it was mistyped or aged out.
    /// </summary>
    static string NoRun(Message message) =>
        $"No run {message.Run} of {message.Key} is held: list_runs lists the runs of a key that can be asked for";

    /// <summary>
    /// How much of the log was asked for. A body that is missing or not a size, as one from a
    /// launcher too old to send one is, takes the default rather than the whole log.
    /// </summary>
    static int Lines(string? body)
    {
        if (int.TryParse(body, NumberStyles.Integer, CultureInfo.InvariantCulture, out var lines) &&
            lines > 0)
        {
            return lines;
        }

        return LogTail.DefaultLines;
    }
}
