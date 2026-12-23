/// <summary>
/// The app, for every head. A head is a Main that picks a window and a tray; everything else
/// is here: settings, the single instance gate, the poller, the socket, and the frame loop.
/// </summary>
static class MonitorProgram
{
    public const int WindowWidth = 1000;
    public const int WindowHeight = 640;

    /// <summary>
    /// Starts the tray with no window, whatever ShowWindowAtStart says. That setting answers "the
    /// user started BuildMonitor, should a window appear", and a tray started as a side effect of
    /// something else was not started by the user: the MCP server needs one running to answer a
    /// question, and taking the screen to do it is not what was asked for.
    /// </summary>
    public const string HiddenArgument = "--hidden";

    /// <summary>
    /// What the run starts from. <paramref name="hidden"/> wins over ShowWindowAtStart, and does it
    /// on the state rather than on the settings: the setting is the user's, and one written back
    /// here would be saved for good by the next save of the options page.
    /// </summary>
    public static SessionState StartState(Settings settings, bool hidden)
    {
        var state = SessionState.Start(settings);
        if (hidden)
        {
            return MonitorSession.Hide(state);
        }

        return state;
    }

    /// <param name="sessionLock">How to tell the desktop session is locked, where
    /// <see cref="SessionLocks.ForPlatform"/> has no answer for this one.</param>
    public static int Run(string[] args, OpenWindow openWindow, OpenTray openTray, ISessionLock? sessionLock = null)
    {
        Logging.Init();
        CrashLog.Register();
        Log.Information("BuildMonitor {Version} starting", VersionReader.VersionString);
        Settings settings;
        try
        {
            settings = SettingsHelper.Read();
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Failed to read settings");
            IssueLauncher.LaunchForException($"Cannot start. Failed to read settings: {AppPaths.Settings}", exception);
            return 2;
        }

        DeferralLog.Loaded(settings.Deferrals);
        var hidden = args.Contains(HiddenArgument);
        var port = Port.Resolve(settings);
        if (!LocalServer.TryBind(port, out var server, TrayKey.PathFor(port)))
        {
            // A tray started to answer a question races one the user started; whichever loses the
            // port must not then pull the winner's window up, which is the thing --hidden is for.
            if (hidden)
            {
                Log.Information("A tray already owns port {Port}. Leaving it as it is.", port);
                return 0;
            }

            // Another tray owns the port: hand it the show and leave.
            Log.Information("A tray already owns port {Port}. Asking it to show.", port);
            try
            {
                new ProtocolClient(port).Send(new(Verb.Show), Cancel.None).GetAwaiter().GetResult();
            }
            catch (TrayUnreachableException exception)
            {
                // Either nothing answered, or what answered is not this user's tray; the
                // exception's message says which.
                Log.Warning(exception, "Port {Port} is taken, and asking it to show failed", port);
                return 3;
            }

            return 0;
        }

        using (server)
        {
            return RunOwned(args, settings, hidden, server, openWindow, openTray, sessionLock ?? SessionLocks.ForPlatform());
        }
    }

    static int RunOwned(string[] args, Settings settings, bool hidden, LocalServer server, OpenWindow openWindow, OpenTray openTray, ISessionLock? sessionLock)
    {
        var host = new SessionHost(StartState(settings, hidden));
        // Read only by the tray that owns the port, so one started beside it and leaving at once
        // does not take the report with it.
        if (UpdateOutcome.Take(AppPaths.UpdateOutcome) is { } outcome)
        {
            host.Mutate(_ => MonitorSession.Notify(_, outcome));
        }

        var secrets = new CachingSecretStore(SecretStores.ForPlatform(AppPaths.Secrets));
        var history = DurationHistory.Load(AppPaths.History);
        var handler = new RedirectingHandler(
            new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                AutomaticDecompression = DecompressionMethods.All,
                // Followed by RedirectingHandler instead, which carries the credential to a host of
                // the same service rather than dropping it at every host boundary. See its summary.
                AllowAutoRedirect = false
            });
        var windowCommands = new ConcurrentQueue<WindowCommand>();
        // Set off the loop's thread, so an idle loop draws a poll's rows or answers the socket at once.
        using var wake = new LoopWake<SessionState>(host);
        var signIn = new SignInCoordinator(host, secrets, handler);
        var runAtLogin = RunAtLogin.ForPlatform(AppLogin.Item);
        host.Mutate(_ => MonitorSession.ApplyMedians(_, history.Medians()));

        var tray = openTray(out var trayError);
        if (tray is null &&
            !hidden)
        {
            // With no icon the window is the only way back to it, so it opens whatever the setting
            // says. Except when this tray is only here to answer the socket: nothing was asked for
            // on screen, and `buildmonitor` still brings it up.
            Log.Warning("No tray: {Error}. Running with the window only.", trayError);
            host.Mutate(MonitorSession.Show);
        }

        var window = openWindow(ScreenBuilder.Title, WindowWidth, WindowHeight, host.State.Hidden, host.State.Settings.Window, out var windowError);
        if (window is null)
        {
            Log.Fatal("Could not open a window: {Error}", windowError);
            Console.Error.WriteLine(windowError);
            tray?.Dispose();
            return 4;
        }

        var sessionEnding = SessionEnding(history, AppPaths.History);
        if (window is ILoopHooks hooks)
        {
            hooks.SessionEnding = sessionEnding;
        }

        // What ends a macOS or Linux session's processes, where the window hears nothing of it: on
        // Linux the X server going is heard through ILoopHooks, and these are the signals systemd
        // sends. Nothing is registered on Windows.
        using var signals = new SessionEndSignals(sessionEnding, _ => Log.Error(_, "Failed while the session was ending"));

        using var cancel = new CancelSource();
        var poller = new Poller(host, secrets, history, handler, new(secrets, handler));
        using var repos = new LocalRepoWatcher(host);
        // One store for the chip and the protocol alike: its record of what is being written is
        // per instance, and a second one could sweep away a bundle the first was still filling.
        var artifacts = new ArtifactStore();
        var chooser = new ChooserRequest();
        var actions = RealActions.Create(host, poller, repos, artifacts, secrets, signIn, runAtLogin, handler, chooser);
        poller.Start();
        if (sessionLock is null)
        {
            Log.Information("No way to tell the session is locked here. Polling as usual while it is.");
        }
        else
        {
            _ = new LockWatcher(host, sessionLock, () => poller.Refresh(null)).Run(cancel.Token);
        }

        // Scans off the loop's thread, so a code directory on a slow or absent network share
        // delays the checkouts being found rather than the window appearing.
        repos.Sync(settings.CodeDirectory);
        // Off the loop's thread for the same reason, and once at startup because a triage is the
        // only thing that fills the directory and the only thing that has to find it small.
        // ReSharper disable once MethodSupportsCancellation
        _ = Task.Run(artifacts.Sweep);
        // So the first triage chip's hover can say which app it opens. Off the loop's thread too,
        // since on Linux asking means starting xdg-mime once for each app.
        actions.FindAssistants();
        // Once, for the clone chip, and off the loop's thread for the same reason. Unlike the
        // assistants it is not asked again: GitHub Desktop installed while the tray runs offers its
        // clones from the next start.
        _ = Task.Run(() =>
        {
            var desktop = GitHubDesktop.Installed();
            Log.Information("GitHub Desktop {Found}", desktop ? "found" : "not found");
            host.Mutate(_ => MonitorSession.FoundGitHubDesktop(_, desktop));
        }, Cancel.None);
        // Started on the thread pool, not this thread. The tray and the window are controls, and
        // creating one installs WinForms' synchronization context here, so an accept awaited on
        // this thread would resume on it. At exit this thread stops pumping and blocks in the
        // finally on `listening`, so the cancelled accept's continuation sat in the queue until
        // that wait timed out: every exit stalled 2 s with the window and the tray menu frozen.
        var messages = new MessageHandler(host, poller, LinkLauncher.OpenUrl, Command, artifacts);
        var listening = Task.Run(() => server.Listen(messages.Handle, cancel.Token), Cancel.None);

        try
        {
            using (tray)
            using (window)
            {
                Loop(host, window, tray, actions, chooser, windowCommands, wake.Handle, args);
            }
        }
        finally
        {
            cancel.Cancel();
            try
            {
                // Off the loop's thread for the same reason as Listen: DisposeAsync awaits the
                // cancellation and each connection's loop, and a poll still in flight leaves those
                // to finish after the await, so its continuation would be posted to this thread.
                Task.Run(() => poller.DisposeAsync().AsTask(), Cancel.None).Wait(TimeSpan.FromSeconds(3));
                listening.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
            }

            history.Save(AppPaths.History);
            Log.Information("BuildMonitor exiting");
            Log.CloseAndFlush();
        }

        return 0;

        void Command(WindowCommand command)
        {
            windowCommands.Enqueue(command);
            wake.Set();
        }
    }

    /// <summary>
    /// How long the loop may idle after presenting a frame built from <paramref name="state"/>:
    /// until the clock would rebuild the screen, one frame while the clipboard pump has a copy to
    /// offer again, and otherwise until something wakes it.
    /// </summary>
    public static TimeSpan Idle(ScreenCache screens, SessionState state, DateTimeOffset now) =>
        Pacing.Idle(screens.UntilTick(now), retrying: state.Clipboard is not null);

    static void Loop(SessionHost host, IMonitorWindow window, ITray? tray, MonitorActions actions, ChooserRequest chooser, ConcurrentQueue<WindowCommand> windowCommands, WaitHandle wake, string[] args)
    {
        if (args.Contains("--options"))
        {
            host.Mutate(MonitorSession.OpenOptions);
        }

        var screens = Screens.Cache();
        var clipboard = new ClipboardPump();
        // The screen the window last drew, which its next input was given on: the loop's, or one a
        // modal loop drew from inside the present or the wait.
        Screen? drawn = null;
        if (window is ILoopHooks hooks)
        {
            hooks.Frame = () => drawn = ModalFrame(host, window, actions, screens, drawn);
        }

        while (true)
        {
            // Socket driven window changes are applied on this thread rather than the listener's,
            // because every head is single threaded.
            while (windowCommands.TryDequeue(out var command))
            {
                switch (command)
                {
                    case WindowCommand.Close:
                        return;
                    case WindowCommand.Focus:
                        window.Focus();
                        break;
                    // The state follows the window, as it does when the tray shows or hides it: the
                    // screen of a hidden window has no rows, and the clock does not tick it.
                    case WindowCommand.Show:
                        host.Mutate(MonitorSession.Show);
                        window.SetHidden(false);
                        window.Focus();
                        break;
                    case WindowCommand.Hide:
                        host.Mutate(MonitorSession.Hide);
                        window.SetHidden(true);
                        break;
                }
            }

            var state = host.State;
            if (state.Exit)
            {
                return;
            }

            var screen = screens.Get(state, DateTimeOffset.UtcNow, out var rebuilt);
            if (rebuilt)
            {
                tray?.Apply(screen.Tray);
            }

            if (screen.Notification is { } notification)
            {
                // Cleared before the tray is asked, so a tray that throws does not pop it every frame.
                host.Mutate(MonitorSession.ClearNotification);
                try
                {
                    tray?.Notify(notification);
                }
                catch (Exception exception)
                {
                    Log.Warning(exception, "Notification failed");
                }
            }

            if (state.Clipboard is { } copy)
            {
                // Not cleared before the window is asked, unlike the notification: see
                // ClipboardPump, which owns the clearing and the few frames of retry.
                ClipboardCopy.Offer(clipboard, host, window, copy);
            }

            drawn = screen;
            if (!window.Present(screen))
            {
                return;
            }

            var idled = window.Wait(Idle(screens, state, DateTimeOffset.UtcNow), wake);
            var input = window.Poll();
            if (tray is not null)
            {
                var trayInput = tray.Poll();
                if (trayInput.ClickedItem is not null ||
                    trayInput.IconClicked ||
                    trayInput.ClickedNotification is not null)
                {
                    input = input with
                    {
                        TrayItem = trayInput.ClickedItem,
                        TrayIconClicked = trayInput.IconClicked,
                        ClickedNotification = trayInput.ClickedNotification
                    };
                }
            }

            input = Stamp(input, drawn);
            host.Mutate(_ => InputApplier.Apply(_, input, actions, window));
            Choose(host, window, chooser);
            if (!idled &&
                host.State.Unseen)
            {
                Thread.Sleep(Pacing.HiddenFrame);
            }
        }
    }

    /// <summary>
    /// What a clean exit saves and a session ending would otherwise lose (<see cref="ILoopHooks.SessionEnding"/>):
    /// the durations of the runs seen since the start, which the estimates and the polling interval
    /// are made from. Saved only on the way out, so a tray that starts at login and goes with the
    /// session, which is how one usually goes, had saved none of them.
    /// </summary>
    internal static Action SessionEnding(DurationHistory history, string path) =>
        () =>
        {
            Log.Information("The session is ending. Saving the run history.");
            history.Save(path);
        };

    /// <summary>
    /// A frame from inside a head's modal loop (<see cref="ILoopHooks.Frame"/>): what the loop
    /// does with the window's input, without the present the head is already inside of. The tray
    /// is left to the loop: it is polled when the modal loop returns, and lost nothing meanwhile.
    /// </summary>
    /// <param name="drawn">The screen the head last drew, which the input was given on.</param>
    internal static Screen ModalFrame(SessionHost host, IMonitorWindow window, MonitorActions actions, ScreenCache screens, Screen? drawn)
    {
        var input = Stamp(window.Poll(), drawn);
        host.Mutate(_ => InputApplier.Apply(_, input, actions, window));
        return screens.Get(host.State, DateTimeOffset.UtcNow, out _);
    }

    /// <summary>
    /// What the loop knows of an input and a head does not: when it was read, and the command of the
    /// footer button clicked as the screen it was clicked on drew it (see
    /// <see cref="MonitorInput.ClickedButtonCommand"/>).
    /// </summary>
    internal static MonitorInput Stamp(MonitorInput input, Screen? drawn) =>
        input with
        {
            At = DateTimeOffset.UtcNow,
            ClickedButtonCommand = drawn?.Buttons.ElementAtOrDefault(input.ClickedButton)?.Command
        };

    /// <summary>
    /// The folder chooser the last input asked for, shown here, once the mutation that asked has
    /// returned, and what it picked applied in a mutation of its own: see <see cref="ChooserRequest"/>.
    /// The frame loop stops while it is up, which is what a modal means, but the host does not.
    /// </summary>
    internal static void Choose(SessionHost host, IMonitorWindow window, ChooserRequest chooser)
    {
        if (chooser.TryTake(out var start) &&
            window.PickDirectory(start) is { } picked)
        {
            host.Mutate(_ => InputApplier.Picked(_, picked));
        }
    }
}
