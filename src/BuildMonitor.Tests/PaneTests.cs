/// <summary>
/// What the two lists do: which arrangement a width gets, how the keyboard, the mouse and the
/// commands find the list they act on, and what the tray and the footer say of the pull requests.
/// </summary>
public class PaneTests
{
    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions? actions = null, FakeWindow? window = null) =>
        InputApplier.Apply(state, input, (actions ?? new()).Actions, window ?? new());

    [Test]
    public async Task UnwatchedIsOneList()
    {
        var screen = ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now);
        await Assert.That(screen.Panes).IsNull();
        await Assert.That(screen.PullRequests).IsNull();
    }

    /// <summary>
    /// Watched, but no connection can list them: Jenkins and Octopus alone have nothing to fill a
    /// second list.
    /// </summary>
    [Test]
    public async Task NoConnectionThatListsThemIsOneList()
    {
        var state = Fixtures.Connected();
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            Connections = [Fixtures.Jenkins, Fixtures.Octopus],
            ShowPullRequests = true
        });
        await Assert.That(Panes.Arrangement(state)).IsEqualTo(PaneArrangement.Single);
        await Assert.That(ScreenBuilder.Tray(state).Items.Select(_ => _.Id)).DoesNotContain(TrayMenu.PullRequests);
    }

    [Test]
    [Arguments(120, PaneArrangement.Tabs)]
    [Arguments(Panes.SplitColumns - 1, PaneArrangement.Tabs)]
    [Arguments(Panes.SplitColumns, PaneArrangement.Split)]
    [Arguments(200, PaneArrangement.Split)]
    public async Task TheWidthDecides(int columns, PaneArrangement expected)
    {
        var state = MonitorSession.Resize(PullRequestFixtures.WithPullRequests(), columns, 30);
        await Assert.That(Panes.Arrangement(state)).IsEqualTo(expected);
        await Assert.That(ScreenBuilder.Build(state, Fixtures.Now).Panes!.Arrangement).IsEqualTo(expected);
    }

    [Test]
    public async Task TheTabsCountAndMark()
    {
        var tabs = ScreenBuilder.Build(PullRequestFixtures.WithPullRequests(), Fixtures.Now).Panes!.Tabs;
        await Assert.That(tabs.Select(_ => _.Label)).IsEquivalentTo(["Builds", "Waiting on you"]);
        await Assert.That(tabs[1].Count).IsEqualTo("2 to review, 3 yours, 2 in review");
        await Assert.That(tabs[0].Attention).IsTrue();
        await Assert.That(tabs[1].Attention).IsTrue();
    }

    /// <summary>
    /// None waiting on a review leaves that count out, as the builds' none failing is.
    /// </summary>
    [Test]
    public async Task TheTabLeavesOutNoneWaiting()
    {
        var approved = PullRequestFixtures.Make(2, PullRequestRole.Authored) with
        {
            Review = PullRequestReview.Approved
        };
        var state = MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", [PullRequestFixtures.Make(1), approved]);
        var tabs = ScreenBuilder.Build(state, Fixtures.Now).Panes!.Tabs;
        await Assert.That(tabs[1].Count).IsEqualTo("1 to review, 1 yours");
    }

    [Test]
    public async Task NextPaneSwitchesAndBack()
    {
        var state = PullRequestFixtures.WithPullRequests();
        var switched = Apply(state, new(Key: CommandKind.NextPane));
        await Assert.That(switched.ActivePane).IsEqualTo(Pane.PullRequests);
        var back = Apply(switched, new(Key: CommandKind.NextPane));
        await Assert.That(back.ActivePane).IsEqualTo(Pane.Builds);
        await Assert.That(Apply(state, new(Key: CommandKind.ShowPullRequestsPane)).ActivePane).IsEqualTo(Pane.PullRequests);
        await Assert.That(Apply(switched, new(Key: CommandKind.ShowBuildsPane)).ActivePane).IsEqualTo(Pane.Builds);
    }

    [Test]
    public async Task PaneKeysDoNothingOnAForm()
    {
        var state = MonitorSession.OpenOptions(PullRequestFixtures.WithPullRequests());
        await Assert.That(Apply(state, new(Key: CommandKind.NextPane)).Pane).IsEqualTo(Pane.Builds);
    }

    [Test]
    public async Task PaneKeysDoNothingWithOneList()
    {
        var state = Fixtures.WithBuilds();
        var keyed = Apply(state, new(Key: CommandKind.ShowPullRequestsPane));
        await Assert.That(keyed.Pane).IsEqualTo(Pane.Builds);
        await Assert.That(keyed.ActivePane).IsEqualTo(Pane.Builds);
    }

    /// <summary>
    /// Turning the option off with the pull requests' tab shown leaves the keyboard on the builds,
    /// the one list left, and turning it on again comes back to the tab that was shown.
    /// </summary>
    [Test]
    public async Task TurningThemOffGivesTheBuildsTheKeyboard()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var off = MonitorSession.ApplySettings(state, state.Settings with
        {
            ShowPullRequests = false
        });
        await Assert.That(off.ActivePane).IsEqualTo(Pane.Builds);
        var on = MonitorSession.ApplySettings(off, off.Settings with
        {
            ShowPullRequests = true
        });
        await Assert.That(on.ActivePane).IsEqualTo(Pane.PullRequests);
    }

    [Test]
    public async Task ArrowsMoveTheActiveList()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var moved = Apply(state, new(Key: CommandKind.NextRow));
        await Assert.That(moved.PullRequestPosition.SelectedRow).IsEqualTo(1);
        await Assert.That(moved.SelectedRow).IsEqualTo(state.SelectedRow);
    }

    /// <summary>
    /// Retry reads the selected build, which is out of sight behind the pull requests' tab.
    /// </summary>
    [Test]
    public async Task ABuildsCommandDoesNothingOnThePullRequests()
    {
        var builds = PullRequestFixtures.WithPullRequests();
        var failed = Fixtures.RowOf(builds, _ => _.Build?.Status == BuildStatus.Failed);
        var state = MonitorSession.ShowPane(MonitorSession.SelectRow(builds, failed), Pane.PullRequests);
        var actions = new RecordingActions();
        Apply(state, new(Key: CommandKind.Retry), actions);
        await Assert.That(actions.Calls).IsEmpty();
    }

    [Test]
    public async Task EnterOpensThePullRequest()
    {
        var state = PullRequestFixtures.OnPullRequests();
        state = MonitorSession.SelectPullRequestRow(state, PullRequestFixtures.RowOf(state, "301"));
        var actions = new RecordingActions();
        Apply(state, new(Key: CommandKind.OpenBuild), actions);
        await Assert.That(actions.Calls).IsEquivalentTo(["OpenUrl https://github.com/SimonCropp/Polyfill/pull/301"]);
    }

    [Test]
    public async Task EnterOnAHeaderClosesItsSection()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var closed = Apply(state, new(Key: CommandKind.OpenBuild));
        var rows = PullRequestProjection.Rows(closed);
        await Assert.That(rows[0].Expanded).IsFalse();
        await Assert.That(rows.Count(_ => _.Section == PullRequestSection.Review)).IsEqualTo(1);
        await Assert.That(closed.PullRequestPosition.SelectedRow).IsEqualTo(0);
    }

    /// <summary>
    /// The user's own waiting only on a review start closed, counted under their header, so the
    /// ones with something to do are not buried under them.
    /// </summary>
    [Test]
    public async Task WaitingOnReviewStartsClosed()
    {
        var rows = PullRequestProjection.Rows(PullRequestFixtures.OnPullRequests());
        var header = rows.Single(_ => _.Section == PullRequestSection.Waiting);
        await Assert.That(header.PullRequest).IsNull();
        await Assert.That(header.Expanded).IsFalse();
        await Assert.That(header.Count).IsEqualTo(2);
        await Assert.That(rows[^1]).IsEqualTo(header);
    }

    [Test]
    public async Task EnterOnTheWaitingHeaderOpensIt()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var header = PullRequestProjection.Rows(state).Length - 1;
        var opened = Apply(MonitorSession.SelectPullRequestRow(state, header), new(Key: CommandKind.OpenBuild));
        var rows = PullRequestProjection.Rows(opened);
        await Assert.That(rows[header].Expanded).IsTrue();
        await Assert.That(rows.Skip(header + 1).Select(_ => _.PullRequest!.Number)).IsEquivalentTo(["305", "1415"]);
        await Assert.That(opened.PullRequestPosition.SelectedRow).IsEqualTo(header);
    }

    /// <summary>
    /// A filter opens the closed section, as it does a closed group of builds, so a match under its
    /// header is not read as no match.
    /// </summary>
    [Test]
    public async Task ASearchOpensTheWaitingSection()
    {
        var state = MonitorSession.Search(PullRequestFixtures.OnPullRequests(), "argon");
        var rows = PullRequestProjection.Rows(state);
        await Assert.That(rows.Select(_ => _.PullRequest?.Number)).IsEquivalentTo([null, "1415"]);
        await Assert.That(rows[0].Section).IsEqualTo(PullRequestSection.Waiting);
    }

    /// <summary>
    /// Under a filter, which opens every section, a click still closes one and a second opens it.
    /// Closed through the sections closed without a filter, the click changed nothing on screen,
    /// and clearing the filter showed the section the other way round from how it was left.
    /// </summary>
    [Test]
    public async Task AClickClosesASectionUnderAFilter()
    {
        var state = MonitorSession.Search(PullRequestFixtures.OnPullRequests(), "argon");
        var closed = Apply(state, new(ClickedRow: 0, Pane: Pane.PullRequests));
        var rows = PullRequestProjection.Rows(closed);
        await Assert.That(rows.Length).IsEqualTo(1);
        await Assert.That(rows[0].Expanded).IsFalse();
        await Assert.That(closed.PullRequestPosition.SelectedRow).IsEqualTo(0);

        var opened = Apply(closed, new(ClickedRow: 0, Pane: Pane.PullRequests));
        await Assert.That(PullRequestProjection.Rows(opened).Select(_ => _.PullRequest?.Number)).IsEquivalentTo([null, "1415"]);

        var cleared = MonitorSession.Search(closed, "");
        await Assert.That(cleared.ClosedSections).IsEquivalentTo(state.ClosedSections);
        await Assert.That(cleared.ClosedWhileFiltering).IsEmpty();
    }

    /// <summary>
    /// A section closed under a filter opens again when the filter changes, as the first letter
    /// opened it, since what it holds changed with it. Space typed around the text matches nothing
    /// new, so it leaves the section closed.
    /// </summary>
    [Test]
    public async Task ChangingTheFilterOpensASectionClosedUnderIt()
    {
        var state = MonitorSession.Search(PullRequestFixtures.OnPullRequests(), "argon");
        state = Apply(state, new(ClickedRow: 0, Pane: Pane.PullRequests));

        var spaced = MonitorSession.Search(state, "argon ");
        await Assert.That(PullRequestProjection.Rows(spaced)[0].Expanded).IsFalse();

        var changed = MonitorSession.Search(state, "argo");
        await Assert.That(PullRequestProjection.Rows(changed).Select(_ => _.PullRequest?.Number)).IsEquivalentTo([null, "1415"]);
    }

    [Test]
    public async Task CopyTakesThePullRequestsUrl()
    {
        var state = PullRequestFixtures.OnPullRequests();
        state = MonitorSession.SelectPullRequestRow(state, PullRequestFixtures.RowOf(state, "1412"));
        var window = new FakeWindow();
        var copied = Apply(state, new(Key: CommandKind.CopyBuildUrl), window: window);
        await Assert.That(window.Calls).Contains("SetClipboard https://github.com/VerifyTests/Verify/pull/1412");
        await Assert.That(copied.Status).IsEqualTo("Copied pull request URL");
    }

    /// <summary>
    /// Side by side, a click on a pull request gives that list the keyboard, and selects the row.
    /// </summary>
    [Test]
    public async Task AClickFocusesItsList()
    {
        var state = PullRequestFixtures.Split();
        var clicked = Apply(state, new(ClickedRow: 2, Pane: Pane.PullRequests));
        await Assert.That(clicked.ActivePane).IsEqualTo(Pane.PullRequests);
        await Assert.That(clicked.PullRequestPosition.SelectedRow).IsEqualTo(2);
        await Assert.That(clicked.SelectedRow).IsEqualTo(state.SelectedRow);
    }

    /// <summary>
    /// The wheel scrolls the list under the pointer and leaves the keyboard where it was.
    /// </summary>
    [Test]
    public async Task TheWheelScrollsTheListUnderThePointer()
    {
        var state = MonitorSession.Resize(PullRequestFixtures.Split(), 180, 10);
        var scrolled = Apply(state, new(ScrollDelta: 2, Pane: Pane.PullRequests));
        await Assert.That(scrolled.ActivePane).IsEqualTo(Pane.Builds);
        await Assert.That(scrolled.PullRequestPosition.ScrollTop).IsEqualTo(2);
        await Assert.That(scrolled.ScrollTop).IsEqualTo(state.ScrollTop);
    }

    [Test]
    public async Task AChipOpensTheCheckout()
    {
        var state = PullRequestFixtures.OnPullRequests(Fixtures.WithLocalRepos());
        var row = PullRequestFixtures.RowOf(state, "640");
        var actions = new RecordingActions();
        Apply(state, new(ClickedChipRow: row, ClickedChip: ChipKind.OpenDirectory), actions);
        await Assert.That(actions.Calls).IsEquivalentTo(["OpenDirectory /code/DiffEngine"]);
    }

    /// <summary>
    /// The square is the checks, which the pull request's page lists.
    /// </summary>
    [Test]
    public async Task TheSquareOpensThePullRequest()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var row = PullRequestFixtures.RowOf(state, "1412");
        var actions = new RecordingActions();
        Apply(state, new(ClickedChipRow: row, ClickedChip: ChipKind.PullRequest), actions);
        await Assert.That(actions.Calls).IsEquivalentTo(["OpenUrl https://github.com/VerifyTests/Verify/pull/1412"]);
    }

    /// <summary>
    /// The rule is the one a build's row adds, so the repository's builds go with its pull
    /// requests, and the Undo beside the message brings both back.
    /// </summary>
    [Test]
    public async Task ExcludingTheRepoTakesItsBuildsToo()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var row = PullRequestFixtures.RowOf(state, "640");
        var opened = Apply(state, new(RightClickedRow: row));
        var exclude = opened.Menu!.Items.IndexOf(opened.Menu.Items.Single(_ => _.Command == CommandKind.ExcludeRepo));
        var actions = new RecordingActions();
        var excluded = Apply(opened, new(ClickedMenuItem: exclude), actions);
        await Assert.That(excluded.Status).IsEqualTo("Excluded VerifyTests/DiffEngine repo");
        await Assert.That(PullRequestProjection.Rows(excluded).Any(_ => _.PullRequest?.Number == "640")).IsFalse();
        await Assert.That(RowProjection.Builds(excluded).Any(_ => _.RepoName == "VerifyTests/DiffEngine")).IsFalse();
        await Assert.That(actions.SavedSettings).IsNotNull();
        var undo = ScreenBuilder.Buttons(excluded).ToList().FindIndex(_ => _.Command == CommandKind.UndoExclude);
        var undone = Apply(excluded, new(ClickedButton: undo));
        await Assert.That(PullRequestProjection.Rows(undone).Any(_ => _.PullRequest?.Number == "640")).IsTrue();
    }

    /// <summary>
    /// A poll that re-sorts the list keeps the selection on its pull request.
    /// </summary>
    [Test]
    public async Task TheSelectionFollowsItsPullRequest()
    {
        var state = PullRequestFixtures.OnPullRequests();
        state = MonitorSession.SelectPullRequestRow(state, PullRequestFixtures.RowOf(state, "1409"));
        var polled = MonitorSession.ApplyPullRequests(state, "gh", [.. PullRequestFixtures.Canonical().Where(_ => _.Number != "1412")]);
        await Assert.That(MonitorSession.SelectedPullRequest(polled)!.Number).IsEqualTo("1409");
    }

    [Test]
    public async Task TheTrayOpensOnThePullRequests()
    {
        var state = MonitorSession.Hide(MonitorSession.OpenOptions(PullRequestFixtures.WithPullRequests()));
        var shown = Apply(state, new(TrayItem: TrayMenu.PullRequests));
        await Assert.That(shown.Page).IsEqualTo(Page.Builds);
        await Assert.That(shown.Hidden).IsFalse();
        await Assert.That(shown.ActivePane).IsEqualTo(Pane.PullRequests);
    }

    /// <summary>
    /// A failure's notification names a build, which is on the other tab.
    /// </summary>
    [Test]
    public async Task ANotificationClickShowsTheBuilds()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var clicked = Apply(state, new(ClickedNotification: ""));
        await Assert.That(clicked.ActivePane).IsEqualTo(Pane.Builds);
    }

    [Test]
    public async Task TheTrayCountsTheReviews()
    {
        var tooltip = ScreenBuilder.Tray(PullRequestFixtures.WithPullRequests()).Tooltip;
        await Assert.That(tooltip).EndsWith(", 2 reviews requested");
        await Assert.That(tooltip.Length).IsLessThanOrEqualTo(ScreenBuilder.TrayTooltipLimit);
    }

    [Test]
    public async Task TheFooterNamesAFailedSearch()
    {
        var state = MonitorSession.PullRequestsFailed(PullRequestFixtures.WithPullRequests(), "gh", "Searching for pull requests failed: Bad credentials");
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("GitHub pull requests: Searching for pull requests failed: Bad credentials");
    }

    /// <summary>
    /// A menu opened on one list goes when the other is shown, rather than hang over rows it does
    /// not belong to.
    /// </summary>
    [Test]
    public async Task SwitchingClosesTheMenu()
    {
        var state = PullRequestFixtures.OnPullRequests();
        var opened = MonitorSession.OpenPullRequestMenu(state, 1);
        await Assert.That(opened.Menu).IsNotNull();
        await Assert.That(Apply(opened, new(Key: CommandKind.NextPane)).Menu).IsNull();
    }
}
