/// <summary>
/// The code scanning section of the list of what waits on the user: when it is there, what its rows
/// say, and what a click, a key and a menu do on one.
/// </summary>
public class CodeAlertListTests
{
    const string highAlert = "https://github.com/SimonCropp/BuildMonitor/security/code-scanning/7";

    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions? actions = null, FakeWindow? window = null) =>
        InputApplier.Apply(state, input, (actions ?? new()).Actions, window ?? new());

    static SessionState Selected(SessionState state, string number) =>
        MonitorSession.SelectPullRequestRow(state, CodeAlertFixtures.RowOf(state, number));

    static SessionState MenuOf(SessionState state, string number) =>
        Apply(state, new(RightClickedRow: CodeAlertFixtures.RowOf(state, number)));

    static SessionState Choose(SessionState state, CommandKind command, RecordingActions actions)
    {
        var index = state.Menu!.Items.IndexOf(state.Menu.Items.Single(_ => _.Command == command));
        return Apply(state, new(ClickedMenuItem: index), actions);
    }

    static IEnumerable<string> Numbers(SessionState state) =>
        PullRequestProjection.Rows(state)
            .Where(_ => _.Alert is not null)
            .Select(_ => _.Alert!.Number);

    static int Header(SessionState state) =>
        PullRequestProjection.Rows(state).ToList().FindIndex(_ => _ is {IsHeader: true, Section: PullRequestSection.Alerts});

    [Test]
    public Task UnderThePullRequests() =>
        Verify(Fixtures.Render(CodeAlertFixtures.OnPullRequests()));

    /// <summary>
    /// With the pull requests turned off the list holds the alerts alone, and says nothing of
    /// reviews.
    /// </summary>
    [Test]
    public Task Alone() =>
        Verify(Fixtures.Render(CodeAlertFixtures.Alone()));

    [Test]
    public Task BesideTheBuilds() =>
        Verify(Fixtures.Render(MonitorSession.Resize(CodeAlertFixtures.OnPullRequests(Fixtures.WithLocalRepos()), 200, 30)));

    [Test]
    public Task MenuOpen() =>
        Verify(Fixtures.Render(MenuOf(CodeAlertFixtures.Alone(Fixtures.WithLocalRepos()), "3")));

    [Test]
    public async Task TheHoverSaysWhereItIs()
    {
        var state = CodeAlertFixtures.Alone();
        var rows = ScreenBuilder.Build(state, Fixtures.Now).PullRequests!.Rows;
        await Assert.That(TooltipOf("7"))
            .IsEqualTo("High: SQL query built from user-controlled sources src/Store/Query.cs:42 CodeQL rule cs/sql-injection Found 2h ago Click to open the alert");
        // About no file and with no rule named, which leaves those lines out rather than empty.
        await Assert.That(TooltipOf("12")).IsEqualTo("Unpinned base image Scorecard Found 5m ago Click to open the alert");

        string TooltipOf(string number) =>
            rows[CodeAlertFixtures.RowOf(state, number)].Tooltips
                .Single(_ => _.Part == RowPart.Pipeline)
                .Text
                .ReplaceLineEndings(" ");
    }

    /// <summary>
    /// With the pull requests turned off, the list is worth its tab only while there is something in
    /// it. The last alert fixed with that tab shown gives the builds the keyboard, rather than
    /// leaving it on a list no longer there.
    /// </summary>
    [Test]
    public async Task WithPullRequestsOffTheTabComesAndGoesWithTheAlerts()
    {
        var none = MonitorSession.ApplyCodeAlerts(Fixtures.WithBuilds(), "gh", []);
        await Assert.That(Panes.Arrangement(none)).IsEqualTo(PaneArrangement.Single);
        await Assert.That(ScreenBuilder.Tray(none).Items.Select(_ => _.Id)).DoesNotContain(TrayMenu.PullRequests);

        var found = CodeAlertFixtures.Alone();
        await Assert.That(Panes.Arrangement(found)).IsEqualTo(PaneArrangement.Tabs);
        await Assert.That(ScreenBuilder.Tray(found).Items.Select(_ => _.Id)).Contains(TrayMenu.PullRequests);
        await Assert.That(found.ActivePane).IsEqualTo(Pane.PullRequests);

        var cleared = MonitorSession.ApplyCodeAlerts(found, "gh", []);
        await Assert.That(Panes.Arrangement(cleared)).IsEqualTo(PaneArrangement.Single);
        await Assert.That(cleared.ActivePane).IsEqualTo(Pane.Builds);
    }

    /// <summary>
    /// The tab counts every alert, and is lit only by one that is an error or worse: dozens of
    /// warnings from a first scan would otherwise keep it lit for good.
    /// </summary>
    [Test]
    [Arguments("High", true)]
    [Arguments("Error", true)]
    [Arguments("Medium", false)]
    [Arguments("Warning", false)]
    [Arguments("Unrated", false)]
    public async Task TheTabIsLitByASevereAlert(string severity, bool lit)
    {
        var alert = CodeAlertFixtures.Make(1, Enum.Parse<AlertSeverity>(severity));
        var state = MonitorSession.ApplyCodeAlerts(Fixtures.WithBuilds(), "gh", [alert]);
        var tab = ScreenBuilder.Build(state, Fixtures.Now).Panes!.Tabs[1];
        await Assert.That(tab.Count).IsEqualTo("1 alert");
        await Assert.That(tab.Attention).IsEqualTo(lit);
    }

    /// <summary>
    /// The square and the text open the alert, and its repository's name the repository.
    /// </summary>
    [Test]
    [Arguments(ChipKind.PullRequest, highAlert)]
    [Arguments(ChipKind.Repo, "https://github.com/SimonCropp/BuildMonitor")]
    public async Task ALinkOpensWhatItNames(ChipKind chip, string url)
    {
        var state = CodeAlertFixtures.OnPullRequests();
        var actions = new RecordingActions();
        var clicked = Apply(state, new(ClickedChipRow: CodeAlertFixtures.RowOf(state, "7"), ClickedChip: chip), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"OpenUrl {url}"]);
        await Assert.That(MonitorSession.SelectedPullRequestRow(clicked)!.Alert!.Number).IsEqualTo("7");
    }

    [Test]
    public async Task EnterOpensTheAlert()
    {
        var actions = new RecordingActions();
        Apply(Selected(CodeAlertFixtures.OnPullRequests(), "7"), new(Key: CommandKind.OpenBuild), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"OpenUrl {highAlert}"]);
    }

    [Test]
    public async Task CopyTakesTheAlertsUrl()
    {
        var window = new FakeWindow();
        var copied = Apply(Selected(CodeAlertFixtures.OnPullRequests(), "7"), new(Key: CommandKind.CopyBuildUrl), window: window);
        await Assert.That(window.Calls).Contains($"SetClipboard {highAlert}");
        await Assert.That(copied.Status).IsEqualTo("Copied alert URL");
    }

    [Test]
    public async Task TheChipOpensTheCheckout()
    {
        var state = CodeAlertFixtures.OnPullRequests(Fixtures.WithLocalRepos());
        var actions = new RecordingActions();
        Apply(state, new(ClickedChipRow: CodeAlertFixtures.RowOf(state, "3"), ClickedChip: ChipKind.OpenDirectory), actions);
        await Assert.That(actions.Calls).IsEquivalentTo(["OpenDirectory /code/DiffEngine"]);
    }

    /// <summary>
    /// Offered where GitHub Desktop is there to answer and nowhere else, as on a build's row.
    /// </summary>
    [Test]
    public async Task WithNoCheckoutTheChipClones()
    {
        var without = CodeAlertFixtures.OnPullRequests(Fixtures.WithLocalRepos());
        await Assert.That(AlertChips.Of(without, Alert("7"))).IsEmpty();

        var state = CodeAlertFixtures.OnPullRequests(Fixtures.WithGitHubDesktop());
        await Assert.That(AlertChips.Of(state, Alert("7")).Select(_ => _.Kind)).IsEquivalentTo([ChipKind.Clone]);
        var actions = new RecordingActions();
        Apply(state, new(ClickedChipRow: CodeAlertFixtures.RowOf(state, "7"), ClickedChip: ChipKind.Clone), actions);
        await Assert.That(actions.Calls).IsEquivalentTo(["OpenUrl x-github-client://openRepo/https://github.com/SimonCropp/BuildMonitor"]);

        static CodeAlert Alert(string number) =>
            CodeAlertFixtures.Canonical().Single(_ => _.Number == number);
    }

    /// <summary>
    /// The one rule for builds, pull requests and alerts, so the repository goes from every list,
    /// and the Undo beside the message brings it back to them all.
    /// </summary>
    [Test]
    public async Task ExcludingTheRepoTakesItsBuildsToo()
    {
        var actions = new RecordingActions();
        var excluded = Choose(MenuOf(CodeAlertFixtures.OnPullRequests(), "3"), CommandKind.ExcludeRepo, actions);
        await Assert.That(excluded.Status).IsEqualTo("Excluded VerifyTests/DiffEngine repo");
        await Assert.That(Numbers(excluded)).IsEquivalentTo(["7", "9", "12"]);
        await Assert.That(RowProjection.Builds(excluded).Any(_ => _.RepoName == "VerifyTests/DiffEngine")).IsFalse();
        await Assert.That(actions.SavedSettings).IsNotNull();

        var undo = ScreenBuilder.Buttons(excluded).ToList().FindIndex(_ => _.Command == CommandKind.UndoExclude);
        await Assert.That(Numbers(Apply(excluded, new(ClickedButton: undo)))).IsEquivalentTo(["7", "3", "9", "12"]);
    }

    [Test]
    public async Task ExcludingTheOrganisationTakesEveryRepository()
    {
        var excluded = Choose(MenuOf(CodeAlertFixtures.OnPullRequests(), "3"), CommandKind.ExcludeOrg, new());
        await Assert.That(Numbers(excluded)).IsEquivalentTo(["7", "12"]);
    }

    /// <summary>
    /// A click on the header closes the section, and a click on an alert, which like a header has no
    /// pull request, does not.
    /// </summary>
    [Test]
    public async Task OnlyAClickOnTheHeaderClosesTheSection()
    {
        var state = CodeAlertFixtures.OnPullRequests();
        var alert = Apply(state, new(ClickedRow: CodeAlertFixtures.RowOf(state, "7"), Pane: Pane.PullRequests));
        await Assert.That(Numbers(alert)).IsEquivalentTo(["7", "3", "9", "12"]);

        var closed = Apply(state, new(ClickedRow: Header(state), Pane: Pane.PullRequests));
        await Assert.That(Numbers(closed)).IsEmpty();
        await Assert.That(ScreenBuilder.Build(closed, Fixtures.Now).PullRequests!.Rows[Header(closed)].DetailText).IsEqualTo("4 alerts");

        var opened = Apply(closed, new(ClickedRow: Header(closed), Pane: Pane.PullRequests));
        await Assert.That(Numbers(opened)).IsEquivalentTo(["7", "3", "9", "12"]);
    }

    /// <summary>
    /// Nothing on this list acts on several alerts at once, so one is never picked out: a Shift
    /// click past the pull requests takes those, and a Control click on an alert only selects it.
    /// </summary>
    [Test]
    public async Task AnAlertIsNotPickedOut()
    {
        var state = CodeAlertFixtures.OnPullRequests();
        state = Apply(state, new(ClickedRow: PullRequestFixtures.RowOf(state, "1412"), Pane: Pane.PullRequests));
        var toggled = Apply(state, new(ClickedRow: CodeAlertFixtures.RowOf(state, "7"), ClickToggles: true, Pane: Pane.PullRequests));
        await Assert.That(MonitorSession.MarkedPullRequests(toggled).Select(_ => _.Number)).DoesNotContain("7");
        await Assert.That(MonitorSession.SelectedPullRequestRow(toggled)!.Alert!.Number).IsEqualTo("7");

        var extended = Apply(state, new(ClickedRow: CodeAlertFixtures.RowOf(state, "9"), ClickExtends: true, Pane: Pane.PullRequests));
        await Assert.That(MonitorSession.MarkedPullRequests(extended).Select(_ => _.Number)).IsEquivalentTo(["1412", "640", "171", "1409"]);

        var all = Apply(state, new(Key: CommandKind.SelectAll));
        await Assert.That(MonitorSession.MarkedPullRequests(all).Length).IsEqualTo(5);
    }

    /// <summary>
    /// What only a pull request or a build can have done to it does nothing on an alert, rather
    /// than reaching whichever of those was selected before.
    /// </summary>
    [Test]
    [Arguments(CommandKind.Triage)]
    [Arguments(CommandKind.Retry)]
    [Arguments(CommandKind.Cancel)]
    public async Task APullRequestsCommandDoesNothing(CommandKind command)
    {
        var state = Selected(CodeAlertFixtures.OnPullRequests(Fixtures.WithLocalRepos()), "3");
        var actions = new RecordingActions();
        var after = Apply(state, new(Key: command), actions);
        await Assert.That(actions.Calls).IsEmpty();
        await Assert.That(after.Settings.Deferrals).IsEquivalentTo(state.Settings.Deferrals);
    }

    /// <summary>
    /// A poll that finds a worse one above it leaves the selection on its alert.
    /// </summary>
    [Test]
    public async Task TheSelectionFollowsItsAlert()
    {
        var state = Selected(CodeAlertFixtures.OnPullRequests(), "9");
        var polled = MonitorSession.ApplyCodeAlerts(state, "gh", [CodeAlertFixtures.Make(20, AlertSeverity.Critical), .. CodeAlertFixtures.Canonical()]);
        await Assert.That(MonitorSession.SelectedPullRequestRow(polled)!.Alert!.Number).IsEqualTo("9");
        await Assert.That(polled.PullRequestPosition.SelectedRow).IsEqualTo(state.PullRequestPosition.SelectedRow + 1);
    }

    /// <summary>
    /// The one filter box, tried against what an alert's row and its hover say.
    /// </summary>
    [Test]
    [Arguments("polyfill", "12")]
    [Arguments("#9", "9")]
    [Arguments("high", "7")]
    [Arguments("does not contain", "3")]
    [Arguments("cs/useless", "9")]
    [Arguments("on-tag-do", "3")]
    [Arguments("nothing has this", "")]
    public async Task TheFilterIsTriedAgainstTheAlerts(string search, string expected)
    {
        var state = MonitorSession.Search(CodeAlertFixtures.Alone(), search);
        await Assert.That(string.Join(' ', Numbers(state))).IsEqualTo(expected);
    }

    /// <summary>
    /// Every alert filtered out leaves the tab and says so, since taking the tab away would take
    /// the reason with it.
    /// </summary>
    [Test]
    public async Task AFilterThatHidesThemAllKeepsTheTab()
    {
        var state = MonitorSession.Search(CodeAlertFixtures.Alone(), "nothing has this");
        var screen = ScreenBuilder.Build(state, Fixtures.Now);
        await Assert.That(screen.PullRequests!.Rows).IsEmpty();
        await Assert.That(screen.PullRequests.Empty).Contains("Nothing matches");
    }
}
