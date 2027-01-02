/// <summary>
/// The whole app, as one immutable value. <see cref="MonitorSession"/> maps one of these to the
/// next; <see cref="SessionHost"/> guards the single mutable reference; <see cref="ScreenBuilder"/>
/// projects it into a frame. Nothing in here touches IO.
/// <para>
/// Rows are not stored: <see cref="RowProjection.Rows"/> derives them from the builds, the
/// filters and the open groups, so there is exactly one rule about what is shown and every reader of
/// <see cref="SelectedRow"/> agrees on what it indexes.
/// </para>
/// </summary>
record SessionState(
    Settings Settings,
    ImmutableArray<ConnectionState> Connections,
    ImmutableArray<Build> Builds,
    // Pipeline key to median duration of recent successful runs, from DurationHistory.
    ImmutableDictionary<string, TimeSpan> Medians,
    // Repository name to the directory it is checked out in, from LocalRepoWatcher. See
    // LocalRepos.Index for what a repository is keyed by.
    ImmutableDictionary<string, string> LocalRepos,
    Page Page,
    FormState? Form,
    SignInState? SignIn,
    MenuState? Menu,
    int SelectedRow,
    int ScrollTop,
    int Columns,
    int Rows,
    // The last thing worth telling the user, shown on the status line until the next input.
    string Status,
    bool Hidden,
    bool Exit,
    // The runs a triage is still collecting, as they were when it started, so the row's chip and
    // the footer can say so for as long as the download takes. Only the end of it puts anything on
    // the clipboard, and without this the next click cleared the one line saying it had not yet.
    ImmutableArray<TriageRun> Triaging,
    // Waiting for the loop to hand it to the tray. Null once shown.
    Notification? Notification = null,
    // Text waiting for the loop to put on the clipboard, which belongs to the window and so to the
    // loop's thread rather than the thread pool a log is fetched on. Null once copied.
    PendingCopy? Clipboard = null,
    // What is typed in the filter box: only builds whose project, pipeline or branch contain it are
    // rows. Never saved, unlike Settings.Filters, which exclude for good.
    string Search = "",
    // The exclude or deferral the status line has just reported, which the Undo beside it takes back. Gone with
    // that message, on the next input that is not the Undo itself.
    ExcludeUndo? Undo = null,
    // The positions the last poll changed, and when, so a click on one of them that came too soon
    // after is not taken as meant for the build now there.
    MovedRows? Moved = null,
    // The button of a row the pointer is on, which holds the rows still until it is clicked.
    HoverState? Hover = null,
    // Set while the desktop session is locked: polling slows to PollSchedule.LockedInterval and
    // failures wait for the unlock to be announced. See LockWatcher.
    LockedState? Locked = null,
    // The window is minimized. Unlike Hidden it still has rows, which a restore shows at once.
    bool Minimized = false)
{
    public static SessionState Start(Settings settings) =>
        new(
            Settings: settings,
            Connections: [..settings.Connections.Select(ConnectionState.Start)],
            Builds: [],
            Medians: [],
            LocalRepos: ImmutableDictionary<string, string>.Empty,
            Page: Page.Builds,
            Form: null,
            SignIn: null,
            Menu: null,
            SelectedRow: 0,
            ScrollTop: 0,
            Columns: 120,
            Rows: 30,
            Status: "",
            Hidden: !settings.ShowWindowAtStart,
            Exit: false,
            Triaging: []);

    /// <summary>
    /// What the services holding repositories said about failed branches, by
    /// <see cref="BranchVerdicts.KeyOf(Build)"/>: a branch whose pull request was merged or closed,
    /// or that was deleted, has no row, nor has a tag a newer one has passed since. Only ever in
    /// memory, since a restart asks again in a poll.
    /// </summary>
    public ImmutableDictionary<string, BranchVerdict> Verdicts { get; init; } = ImmutableDictionary<string, BranchVerdict>.Empty;

    /// <summary>
    /// The failures <see cref="Notification"/> was made of, for as long as it waits on the loop, so
    /// a poll that finds more before it is shown announces them all as one rather than in its
    /// place. Emptied with it, once the loop has shown it.
    /// </summary>
    public ImmutableArray<Build> Announcing { get; init; } = [];

    /// <summary>
    /// The open pull requests waiting on the user's review and those they opened, from every
    /// connection that lists them, each once however many connections list it. Apart from
    /// <see cref="Connections"/>, as <see cref="Verdicts"/> is: the connections are part of what the
    /// rows are cached on, and a pull request poll would otherwise sort every build again. Only
    /// ever in memory, since a restart polls them again. The filters are not applied here, so an
    /// exclude added since the last poll hides its pull requests at once; see
    /// <see cref="PullRequestList.Shown"/>.
    /// </summary>
    public ImmutableArray<PullRequest> PullRequests { get; init; } = [];

    /// <summary>
    /// How each connection's last pull request poll went, by connection id.
    /// </summary>
    public ImmutableDictionary<string, PullRequestPoll> PullRequestPolls { get; init; } = ImmutableDictionary<string, PullRequestPoll>.Empty;

    /// <summary>
    /// The open code scanning alerts of the repositories watched, from every connection that lists
    /// them, each once however many connections list it. Kept as <see cref="PullRequests"/> are, and
    /// for the same reasons: apart from the connections, only in memory, and with the filters not
    /// applied, which <see cref="AlertList.Shown"/> does.
    /// </summary>
    public ImmutableArray<CodeAlert> CodeAlerts { get; init; } = [];

    /// <summary>
    /// How each connection's last poll for alerts went, by connection id.
    /// </summary>
    public ImmutableDictionary<string, CodeAlertPoll> CodeAlertPolls { get; init; } = ImmutableDictionary<string, CodeAlertPoll>.Empty;

    /// <summary>
    /// The list shown behind the tabs, or the one the keyboard goes to side by side. Kept when the
    /// page holds the builds alone, so widening and narrowing the window, or turning pull requests
    /// off and on, comes back to the list that was being read. What it means this frame is
    /// <see cref="ActivePane"/>.
    /// </summary>
    public Pane Pane { get; init; }

    /// <summary>
    /// The pull request list's selection and scroll, as <see cref="SelectedRow"/> and
    /// <see cref="ScrollTop"/> are the builds'. Counted in <see cref="PullRequestProjection.Rows"/>.
    /// </summary>
    public ListPosition PullRequestPosition { get; init; }

    /// <summary>
    /// The pull request sections closed from their row. Open is the default for the two that hold
    /// what is waiting on the user, which is the reason to look; the user's own that wait only on a
    /// review start closed, as a group of passing builds does, having nothing for them to do. The
    /// alerts start open, being the user's to see to and there only when there are any. Only ever in
    /// memory, as the pull requests are.
    /// </summary>
    public ImmutableHashSet<PullRequestSection> ClosedSections { get; init; } = [PullRequestSection.Waiting];

    /// <summary>
    /// The repositories whose header of others' pull requests has been opened, by
    /// <see cref="PullRequest.RepoName"/>. Kept the other way round to
    /// <see cref="ClosedSections"/>, since every one starts closed: a busy organisation's others
    /// would otherwise bury what waits on the user under rows nobody asked for. Only ever in memory,
    /// as the pull requests are.
    /// </summary>
    public ImmutableHashSet<string> OpenedOtherRepos { get; init; } = ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The pull request headers closed from their row while the filter box held what it holds now,
    /// by <see cref="PullRequestRow.HeaderId"/>. A filter opens every header, so a match hidden
    /// under one does not read as no match, and a click on a header under a filter toggled
    /// <see cref="ClosedSections"/> instead: nothing moved on screen, so the header would not
    /// collapse, and clearing the filter then showed it the other way round from how it was left.
    /// Emptied whenever the filter's text changes, since that opens every header again.
    /// </summary>
    public ImmutableHashSet<string> ClosedWhileFiltering { get; init; } = ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The build rows picked out together with Control or Shift, by <see cref="Build.Key"/>, so a
    /// poll that re-sorts the rows leaves the same builds picked rather than whichever moved into
    /// their places. Empty unless two or more are: one alone is just the selection, which
    /// <see cref="SelectedRow"/> holds. What a command acts on is <see cref="MonitorSession.Marked"/>,
    /// which reads only those still shown, so a build a filter or a poll took off the page is never
    /// acted on unseen.
    /// </summary>
    public ImmutableHashSet<string> Marked { get; init; } = [];

    /// <summary>
    /// The build a Shift click, or Shift and an arrow, ranges from, by <see cref="Build.Key"/>: the
    /// row last clicked with Control, or where the selection was when the range began. Null for the
    /// selected row, which is where a plain click or key leaves it, so the next range starts there.
    /// </summary>
    public string? Anchor { get; init; }

    /// <summary>
    /// The pull request rows picked out together, by <see cref="PullRequest.Url"/>, as
    /// <see cref="Marked"/> holds the builds'. Kept apart from those, as each list keeps its own
    /// selection: a Control click in one list leaves what the other has picked. Compared ignoring
    /// case, as the list's selection finds a pull request again after a poll.
    /// </summary>
    public ImmutableHashSet<string> MarkedPullRequests { get; init; } = ImmutableHashSet.Create<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The pull request a Shift click ranges from, by <see cref="PullRequest.Url"/>, as
    /// <see cref="Anchor"/> is the builds'.
    /// </summary>
    public string? PullRequestAnchor { get; init; }

    /// <summary>
    /// The list keys, the wheel and a head that names no list act on: <see cref="Pane"/>, unless
    /// the page holds the builds alone. Read rather than stored, so a window narrowed past the
    /// split, or pull requests turned off, can never leave the keyboard on a list no one can see.
    /// </summary>
    public Pane ActivePane =>
        Panes.Arrangement(this) == PaneArrangement.Single ? Pane.Builds : Pane;

    /// <summary>
    /// The AI apps this machine has a link handler for, as <see cref="Assistants.Installed"/> last
    /// found them: at startup, on opening the options, and at each triage. Held here because the
    /// options and the triage chip's hover say which app a triage opens, and the screen is built
    /// from the state alone.
    /// </summary>
    public ImmutableArray<Assistant> InstalledAssistants { get; init; } = [];

    /// <summary>
    /// Whether GitHub Desktop's link handler was found when <see cref="MonitorActions.FindGitHubDesktop"/>
    /// last asked: at startup and on opening the options. Held here for the reason
    /// <see cref="InstalledAssistants"/> is: the clone chip is on the screen, which is built from
    /// the state alone.
    /// </summary>
    public bool GitHubDesktop { get; init; }

    /// <summary>
    /// The code directory <see cref="LocalRepos"/> was scanned from, or null before the first scan
    /// lands and while no code directory is set. An empty index is otherwise the same whether the
    /// scan found nothing or has not run yet, and the clone chip is offered only where it found
    /// nothing: offered from an index still empty at startup, every GitHub row carried a clone
    /// until the scan came back and turned the ones already checked out into folders.
    /// </summary>
    public string? ScannedCodeDirectory { get; init; }

    /// <summary>
    /// Whether nobody can see the window: hidden, minimized, or behind a locked session. The loop
    /// idles as it does while hidden and the clock stops rebuilding the screen, rather than build
    /// and draw a frame every second, and on the native heads pump sixty a second, for nobody. The
    /// loop never stops outright, since it is what answers the tray, the socket and the clipboard.
    /// Only Hidden empties the rows: the others keep the last screen for when they end.
    /// </summary>
    public bool Unseen =>
        Hidden ||
        Minimized ||
        Locked is not null;

    public ConnectionState? Connection(string id) =>
        Connections.FirstOrDefault(_ => _.Connection.Id == id);

    /// <summary>
    /// Whether the rows must not move: a context menu is open on one, or the pointer is on a button
    /// of one and has not clicked it yet. A poll re-sorts the list, so <see cref="ConnectionPoller"/>
    /// holds its cycle back while this is true, rather than take the row the user is aiming at out
    /// from under the pointer. <see cref="ConnectionPoller.HoldLimit"/> caps how long.
    /// <para>
    /// Never while <see cref="Unseen"/>: nothing is on screen to be aimed at, and a window hidden
    /// with the pointer on a chip reports no move off it, so the last hover would hold every poll
    /// back until it timed out.
    /// </para>
    /// </summary>
    public bool HoldsRows =>
        !Unseen &&
        (Menu is not null ||
         Hover is {Clicked: false});
}
