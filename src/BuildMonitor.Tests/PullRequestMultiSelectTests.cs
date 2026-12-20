/// <summary>
/// Several pull requests' rows picked out together, as <see cref="MultiSelectTests"/> picks out
/// builds, and what the menu and the keys then do with them.
/// </summary>
public class PullRequestMultiSelectTests
{
    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions? actions = null, FakeWindow? window = null) =>
        InputApplier.Apply(state, input, (actions ?? new()).Actions, window ?? new());

    static int Row(SessionState state, string number) =>
        PullRequestFixtures.RowOf(state, number);

    /// <summary>
    /// A plain click on the first pull request, then a Control click on each of the others.
    /// </summary>
    static SessionState Picked(SessionState state, params string[] numbers)
    {
        state = Apply(state, new(ClickedRow: Row(state, numbers[0]), Pane: Pane.PullRequests));
        foreach (var number in numbers.Skip(1))
        {
            state = Apply(state, new(ClickedRow: Row(state, number), ClickToggles: true, Pane: Pane.PullRequests));
        }

        return state;
    }

    static IEnumerable<string> Numbers(SessionState state) =>
        MonitorSession.MarkedPullRequests(state).Select(_ => _.Number);

    static IEnumerable<string> Labels(SessionState state) =>
        state.Menu!.Items.Select(_ => _.Label);

    static SessionState Choose(SessionState state, string label, RecordingActions actions)
    {
        var index = state.Menu!.Items.ToList().FindIndex(_ => _.Label == label);
        return Apply(state, new(ClickedMenuItem: index), actions);
    }

    static int ButtonIndex(SessionState state, CommandKind command) =>
        ScreenBuilder.Buttons(state).ToList().FindIndex(_ => _.Command == command);

    [Test]
    public Task AControlClickPicksOutTheSelectedRowAndTheClickedOne() =>
        Verify(Fixtures.Render(Picked(PullRequestFixtures.OnPullRequests(), "1412", "640")));

    [Test]
    public async Task AControlClickOnAPickedRowPutsItBack()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301", "640");
        state = Apply(state, new(ClickedRow: Row(state, "301"), ClickToggles: true, Pane: Pane.PullRequests));
        await Assert.That(Numbers(state)).IsEquivalentTo(["1412", "640"]);
    }

    /// <summary>
    /// The section header between them is passed over rather than ending the range.
    /// </summary>
    [Test]
    public async Task AShiftClickPicksOutEveryRowBetween()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412");
        state = Apply(state, new(ClickedRow: Row(state, "1409"), ClickExtends: true, Pane: Pane.PullRequests));
        await Assert.That(Numbers(state)).IsEquivalentTo(["1412", "640", "171", "1409"]);
        await Assert.That(state.PullRequestPosition.SelectedRow).IsEqualTo(Row(state, "1409"));
    }

    [Test]
    public async Task ShiftAndAnArrowExtendFromTheSelection()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "301");
        state = Apply(state, new(Key: CommandKind.ExtendDown));
        await Assert.That(Numbers(state)).IsEquivalentTo(["301", "1412"]);
        await Assert.That(state.Marked).IsEmpty();
    }

    /// <summary>
    /// Down onto a section's header picks out nothing more, and the next Down reaches past it,
    /// rather than the selection going back to the one row picked.
    /// </summary>
    [Test]
    public async Task ShiftAndAnArrowPassAHeader()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412");
        state = Apply(state, new(Key: CommandKind.ExtendDown));
        await Assert.That(Numbers(state)).IsEmpty();
        await Assert.That(state.PullRequestPosition.SelectedRow).IsEqualTo(Row(state, "1412") + 1);
        state = Apply(state, new(Key: CommandKind.ExtendDown));
        await Assert.That(Numbers(state)).IsEquivalentTo(["1412", "640"]);
    }

    /// <summary>
    /// Those under a closed section have no row to show them picked, so are left out.
    /// </summary>
    [Test]
    public async Task ControlAPicksOutEveryShownPullRequest()
    {
        var state = Apply(PullRequestFixtures.OnPullRequests(), new(Key: CommandKind.SelectAll));
        await Assert.That(Numbers(state)).IsEquivalentTo(
            PullRequestProjection.Rows(state)
                .Where(_ => _.PullRequest is not null)
                .Select(_ => _.PullRequest!.Number));
        await Assert.That(Numbers(state)).DoesNotContain("1415");
        await Assert.That(ScreenBuilder.Build(state, Fixtures.Now).Status).IsEqualTo("5 pull requests selected");
    }

    [Test]
    public async Task AControlClickOnASectionOpensOrClosesIt()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301");
        var header = PullRequestProjection.Rows(state).ToList().FindIndex(_ => _ is {PullRequest: null, Section: PullRequestSection.Yours});
        state = Apply(state, new(ClickedRow: header, ClickToggles: true, Pane: Pane.PullRequests));
        await Assert.That(Numbers(state)).IsEmpty();
        await Assert.That(state.ClosedSections).Contains(PullRequestSection.Yours);
    }

    [Test]
    public async Task EscapeLetsGoBeforeItHides()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301");
        var window = new FakeWindow();
        state = Apply(state, new(Key: CommandKind.Hide), window: window);
        await Assert.That(state.MarkedPullRequests).IsEmpty();
        await Assert.That(state.Hidden).IsFalse();
    }

    /// <summary>
    /// Each list keeps its own, as each keeps its own selection: picking pull requests leaves the
    /// builds picked, and Escape lets go only of the list with the keyboard.
    /// </summary>
    [Test]
    public async Task EachListKeepsItsOwn()
    {
        var state = PullRequestFixtures.Split();
        state = Apply(state, new(ClickedRow: 0, Pane: Pane.Builds));
        state = Apply(state, new(Key: CommandKind.SelectAll));
        var builds = MonitorSession.Marked(state).Length;
        state = Picked(state, "1412", "301");
        await Assert.That(MonitorSession.Marked(state).Length).IsEqualTo(builds);
        await Assert.That(builds).IsGreaterThan(1);
        state = Apply(state, new(Key: CommandKind.Hide));
        await Assert.That(Numbers(state)).IsEmpty();
        await Assert.That(MonitorSession.Marked(state).Length).IsEqualTo(builds);
    }

    [Test]
    public Task TheMenuOffersWhatAppliesToThem()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301", "640");
        return Verify(Fixtures.Render(Apply(state, new(RightClickedRow: Row(state, "301"), Pane: Pane.PullRequests))));
    }

    /// <summary>
    /// Pull requests of one repository offer to exclude it, and their org.
    /// </summary>
    [Test]
    public async Task TheMenuOffersTheExcludesTheyShare()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "1409");
        state = Apply(state, new(RightClickedRow: Row(state, "1409"), Pane: Pane.PullRequests));
        await Assert.That(Labels(state)).Contains("Open repo");
        await Assert.That(Labels(state)).Contains("Exclude repo: VerifyTests/Verify");
        await Assert.That(Labels(state)).Contains("Exclude org: VerifyTests");
    }

    [Test]
    public async Task ARightClickElsewhereLetsGo()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301");
        state = Apply(state, new(RightClickedRow: Row(state, "640"), Pane: Pane.PullRequests));
        await Assert.That(state.MarkedPullRequests).IsEmpty();
        await Assert.That(Labels(state)).Contains("Open pull request");
    }

    [Test]
    public async Task EnterOpensEachPullRequest()
    {
        var actions = new RecordingActions();
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301");
        state = Apply(state, new(Key: CommandKind.OpenBuild), actions);
        await Verify(new
        {
            calls = actions.Calls,
            status = state.Status
        })
        .Snapshot(
            """
            {
              calls: [
                OpenUrl https://github.com/SimonCropp/Polyfill/pull/301,
                OpenUrl https://github.com/VerifyTests/Verify/pull/1412
              ],
              status: Opened 2 pull requests
            }
            """);
    }

    [Test]
    public async Task OpenRepoOpensEachRepositoryOnce()
    {
        var actions = new RecordingActions();
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301", "1409");
        state = Apply(state, new(RightClickedRow: Row(state, "1412"), Pane: Pane.PullRequests));
        Choose(state, "Open 2 repos", actions);
        await Verify(actions.Calls)
            .Snapshot(
                """
                [
                  OpenUrl https://github.com/SimonCropp/Polyfill,
                  OpenUrl https://github.com/VerifyTests/Verify
                ]
                """);
    }

    [Test]
    public async Task CopyTakesEveryUrlALine()
    {
        var window = new FakeWindow();
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301");
        state = Apply(state, new(Key: CommandKind.CopyBuildUrl), window: window);
        await Assert.That(window.Calls).Contains("SetClipboard https://github.com/SimonCropp/Polyfill/pull/301\nhttps://github.com/VerifyTests/Verify/pull/1412");
        await Assert.That(state.Status).IsEqualTo("Copied 2 pull request URLs");
    }

    [Test]
    public async Task TriageAsksForOnePullRequest()
    {
        var actions = new RecordingActions();
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "640");
        state = Apply(state, new(Key: CommandKind.Triage), actions);
        await Assert.That(actions.Calls).IsEmpty();
        await Assert.That(state.Status).IsEqualTo("Select one pull request for its prompt");
    }

    [Test]
    public async Task DeferringSeveralIsOneUndo()
    {
        var actions = new RecordingActions();
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301");
        state = Apply(state, new(RightClickedRow: Row(state, "1412"), Pane: Pane.PullRequests));
        state = Choose(state, "Defer 2 pull requests for 3 days", actions);
        await Verify(new
        {
            deferrals = state.Settings.Deferrals.Select(_ => _.Key),
            status = state.Status
        })
        .Snapshot(
            """
            {
              deferrals: [
                https://github.com/SimonCropp/Polyfill/pull/301,
                https://github.com/VerifyTests/Verify/pull/1412
              ],
              status: Deferred the 2 pull requests for 3 days
            }
            """);
        await Assert.That(PullRequestProjection.Rows(state).Any(_ => _.PullRequest?.Number is "1412" or "301")).IsFalse();
        await Assert.That(state.MarkedPullRequests).IsEmpty();
        state = Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.UndoExclude)), actions);
        await Assert.That(state.Settings.Deferrals).IsEmpty();
        await Assert.That(state.Status).IsEqualTo("Showing the 2 pull requests again");
    }

    [Test]
    public async Task AnExcludeTheyShareDropsThemAll()
    {
        var actions = new RecordingActions();
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "1409");
        state = Apply(state, new(RightClickedRow: Row(state, "1412"), Pane: Pane.PullRequests));
        state = Choose(state, "Exclude repo: VerifyTests/Verify", actions);
        await Assert.That(PullRequestProjection.Rows(state).Any(_ => _.PullRequest?.RepoName == "VerifyTests/Verify")).IsFalse();
        await Assert.That(state.Status).IsEqualTo("Excluded VerifyTests/Verify repo");
    }

    [Test]
    public async Task APollKeepsThePickedPullRequests()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "640");
        state = MonitorSession.ApplyPullRequests(state, "gh", [.. PullRequestFixtures.Canonical().Reverse()]);
        await Assert.That(Numbers(state)).IsEquivalentTo(["1412", "640"]);
    }

    [Test]
    public async Task AFilterLetsGoOfWhatItHides()
    {
        var state = Picked(PullRequestFixtures.OnPullRequests(), "1412", "301", "640");
        state = Apply(state, new(Search: "Polyfill"));
        state = Apply(state, new(Search: ""));
        await Assert.That(Numbers(state)).IsEmpty();
    }
}
