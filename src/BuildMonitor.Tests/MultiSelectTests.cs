/// <summary>
/// Several builds' rows picked out together, with Control or Shift on a click, Shift and an arrow,
/// or Control and A, and what the menu and the keys then do with them.
/// </summary>
public class MultiSelectTests
{
    const string failed = "gh/Verify/test.yml/feature/inline";
    const string running = "gh/DiffEngine/test.yml/main";
    const string passed = "gh/DiffEngine/docs.yml/main";

    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions? actions = null, FakeWindow? window = null) =>
        InputApplier.Apply(state, input, (actions ?? new()).Actions, window ?? new());

    static int Row(SessionState state, string key) =>
        Fixtures.RowOf(state, _ => _.Build?.Key == key);

    /// <summary>
    /// A plain click on the first build, then a Control click on each of the others.
    /// </summary>
    static SessionState Picked(SessionState state, params string[] keys)
    {
        state = Apply(state, new(ClickedRow: Row(state, keys[0])));
        foreach (var key in keys.Skip(1))
        {
            state = Apply(state, new(ClickedRow: Row(state, key), ClickToggles: true));
        }

        return state;
    }

    static IEnumerable<string> Keys(SessionState state) =>
        MonitorSession.Marked(state).Select(_ => _.Key);

    static IEnumerable<string> Labels(SessionState state) =>
        state.Menu!.Items.Select(_ => _.Label);

    static int ButtonIndex(SessionState state, CommandKind command) =>
        ScreenBuilder.Buttons(state).ToList().FindIndex(_ => _.Command == command);

    [Test]
    public Task AControlClickPicksOutTheSelectedRowAndTheClickedOne() =>
        Verify(Fixtures.Render(Picked(Fixtures.WithBuilds(), failed, running)));

    [Test]
    public async Task AControlClickOnAPickedRowPutsItBack()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running, passed);
        state = Apply(state, new(ClickedRow: Row(state, running), ClickToggles: true));
        await Assert.That(Keys(state)).IsEquivalentTo([failed, passed]);
    }

    /// <summary>
    /// The one row still picked becomes the selection, rather than the row the click put back, which
    /// the keyboard's cursor was left on.
    /// </summary>
    [Test]
    public async Task PuttingBackAllButOneSelectsThatOne()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        state = Apply(state, new(ClickedRow: Row(state, running), ClickToggles: true));
        await Assert.That(state.Marked).IsEmpty();
        await Assert.That(MonitorSession.SelectedBuild(state)!.Key).IsEqualTo(failed);
    }

    [Test]
    public async Task AShiftClickPicksOutEveryRowBetween()
    {
        var builds = Fixtures.WithBuilds();
        var state = Apply(builds, new(ClickedRow: 0));
        state = Apply(state, new(ClickedRow: 3, ClickExtends: true));
        var rows = RowProjection.Rows(state);
        await Assert.That(Keys(state)).IsEquivalentTo(rows.Take(4).Select(_ => _.Build!.Key));
        await Assert.That(state.SelectedRow).IsEqualTo(3);
    }

    /// <summary>
    /// The second Shift click ranges from where the first one started, not from where it ended, so
    /// a range can be narrowed.
    /// </summary>
    [Test]
    public async Task AShiftClickRangesFromTheAnchor()
    {
        var state = Apply(Fixtures.WithBuilds(), new(ClickedRow: 1));
        state = Apply(state, new(ClickedRow: 4, ClickExtends: true));
        state = Apply(state, new(ClickedRow: 2, ClickExtends: true));
        var rows = RowProjection.Rows(state);
        await Assert.That(Keys(state)).IsEquivalentTo([rows[1].Build!.Key, rows[2].Build!.Key]);
    }

    [Test]
    public async Task ShiftAndControlAddARangeToThePicked()
    {
        var state = Picked(Fixtures.WithBuilds(), passed);
        state = Apply(state, new(ClickedRow: 0, ClickToggles: true));
        state = Apply(state, new(ClickedRow: 1, ClickExtends: true, ClickToggles: true));
        var rows = RowProjection.Rows(state);
        await Assert.That(Keys(state)).IsEquivalentTo([rows[0].Build!.Key, rows[1].Build!.Key, passed]);
    }

    [Test]
    public async Task ShiftAndAnArrowExtendFromTheSelection()
    {
        var state = Apply(Fixtures.WithBuilds(), new(ClickedRow: 0));
        state = Apply(state, new(Key: CommandKind.ExtendDown));
        state = Apply(state, new(Key: CommandKind.ExtendDown));
        var rows = RowProjection.Rows(state);
        await Assert.That(Keys(state)).IsEquivalentTo(rows.Take(3).Select(_ => _.Build!.Key));
        state = Apply(state, new(Key: CommandKind.ExtendUp));
        await Assert.That(Keys(state)).IsEquivalentTo(rows.Take(2).Select(_ => _.Build!.Key));
        state = Apply(state, new(Key: CommandKind.ExtendUp));
        await Assert.That(state.Marked).IsEmpty();
        await Assert.That(state.SelectedRow).IsEqualTo(0);
    }

    [Test]
    public async Task ControlAPicksOutEveryBuild()
    {
        var builds = Fixtures.WithBuilds();
        var state = Apply(builds, new(Key: CommandKind.SelectAll));
        await Assert.That(Keys(state)).IsEquivalentTo(RowProjection.Rows(builds).Select(_ => _.Build!.Key));
    }

    /// <summary>
    /// A group's row stands for builds nothing here acts on together, so Control and A passes over
    /// it, and a Control click on it opens it, as any click on it does.
    /// </summary>
    [Test]
    public async Task AGroupsRowIsNeverPicked()
    {
        var builds = Fixtures.WithGreenProject();
        var group = Fixtures.RowOf(builds, _ => _.Kind == RowKind.Group);
        var all = Apply(builds, new(Key: CommandKind.SelectAll));
        await Assert.That(Keys(all)).DoesNotContain(_ => _.StartsWith("gh/Verify/") && _ != failed);
        var clicked = Apply(Picked(builds, failed, running), new(ClickedRow: group, ClickToggles: true));
        await Assert.That(clicked.Marked).IsEmpty();
        await Assert.That(RowProjection.Rows(clicked)[group].Expanded).IsTrue();
    }

    [Test]
    public async Task APlainClickLetsGo()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        state = Apply(state, new(ClickedRow: Row(state, passed)));
        await Assert.That(state.Marked).IsEmpty();
        await Assert.That(MonitorSession.SelectedBuild(state)!.Key).IsEqualTo(passed);
    }

    [Test]
    public async Task AnArrowLetsGo()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        state = Apply(state, new(Key: CommandKind.NextRow));
        await Assert.That(state.Marked).IsEmpty();
    }

    /// <summary>
    /// Escape lets go before it hides, as it empties the filter box first.
    /// </summary>
    [Test]
    public async Task EscapeLetsGoBeforeItHides()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        var window = new FakeWindow();
        state = Apply(state, new(Key: CommandKind.Hide), window: window);
        await Assert.That(state.Marked).IsEmpty();
        await Assert.That(state.Hidden).IsFalse();
        state = Apply(state, new(Key: CommandKind.Hide), window: window);
        await Assert.That(state.Hidden).IsTrue();
    }

    /// <summary>
    /// With Control held, a click on a chip picks out its row rather than running the chip: the user
    /// is choosing which builds to act on, not acting.
    /// </summary>
    [Test]
    public async Task AControlClickOnAChipPicksOutItsRow()
    {
        var actions = new RecordingActions();
        var state = Picked(Fixtures.WithBuilds(), running);
        state = Apply(state, new(ClickedChipRow: Row(state, failed), ClickedChip: ChipKind.Retry, ClickToggles: true), actions);
        await Assert.That(actions.Calls).IsEmpty();
        await Assert.That(Keys(state)).IsEquivalentTo([running, failed]);
    }

    /// <summary>
    /// A chip clicked without a modifier acts on its own row, and lets the others go, rather than
    /// act on every row picked.
    /// </summary>
    [Test]
    public async Task AChipActsOnItsRowAlone()
    {
        var actions = new RecordingActions();
        var builds = Fixtures.WithTwoFailures();
        var state = Picked(builds, failed, "gh/Verify/release.yml/main");
        state = Apply(state, new(ClickedChipRow: Row(state, failed), ClickedChip: ChipKind.Retry), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"Retry {failed}"]);
        await Assert.That(state.Marked).IsEmpty();
    }

    [Test]
    public Task TheMenuOffersWhatAppliesToThem()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running, passed);
        return Verify(Fixtures.Render(Apply(state, new(RightClickedRow: Row(state, running)))));
    }

    /// <summary>
    /// What one build alone can answer, its log, its branch and the like, is not offered, and the
    /// excludes are only those every one of them shares.
    /// </summary>
    [Test]
    public async Task TheMenuLeavesOutWhatOnlyOneBuildCanAnswer()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        state = Apply(state, new(RightClickedRow: Row(state, failed)));
        await Verify(new
        {
            labels = Labels(state),
            keys = Keys(state)
        })
        .Snapshot(
            """
            {
              labels: [
                Open 2 builds,
                Copy 2 build URLs,
                Retry 1 build,
                Cancel 1 build,
                Refresh,
                Group by org: VerifyTests,
                Defer 1 failure for 1 day,
                Defer 1 failure for 3 days,
                Defer 1 failure for 7 days,
                Exclude action: test.yml,
                Exclude org: VerifyTests
              ],
              keys: [
                gh/DiffEngine/test.yml/main,
                gh/Verify/test.yml/feature/inline
              ]
            }
            """);
    }

    [Test]
    public async Task NothingToRetryOffersNoRetry()
    {
        var state = Picked(Fixtures.WithBuilds(), running, passed);
        state = Apply(state, new(RightClickedRow: Row(state, running)));
        await Assert.That(state.Menu!.Items.Any(_ => _.Command == CommandKind.Retry)).IsFalse();
        await Assert.That(state.Menu!.Items.Any(_ => _.Command == CommandKind.Defer)).IsFalse();
    }

    /// <summary>
    /// A right click on a row not picked is that row's menu alone, and lets the others go.
    /// </summary>
    [Test]
    public async Task ARightClickElsewhereLetsGo()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        state = Apply(state, new(RightClickedRow: Row(state, passed)));
        await Assert.That(state.Marked).IsEmpty();
        await Assert.That(Labels(state)).Contains("Open build");
    }

    [Test]
    public async Task RetryRunsEachFailedBuildAgain()
    {
        var actions = new RecordingActions();
        var state = Picked(Fixtures.WithTwoFailures(), failed, running, "gh/Verify/release.yml/main");
        state = Apply(state, new(Key: CommandKind.Retry), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"Retry {failed}", "Retry gh/Verify/release.yml/main"]);
        await Assert.That(state.Status).IsEqualTo("Retrying 2 builds");
    }

    [Test]
    public async Task CancelStopsEachRunningBuild()
    {
        var actions = new RecordingActions();
        var builds = Fixtures.WithBuilds();
        var state = Apply(builds, new(ClickedRow: 0));
        state = Apply(state, new(ClickedRow: 1, ClickExtends: true));
        state = Apply(state, new(RightClickedRow: 0));
        var index = state.Menu!.Items.ToList().FindIndex(_ => _.Command == CommandKind.Cancel);
        state = Apply(state, new(ClickedMenuItem: index), actions);
        var rows = RowProjection.Rows(builds);
        await Assert.That(actions.Calls).IsEquivalentTo([$"Cancel {rows[0].Build!.Key}", $"Cancel {rows[1].Build!.Key}"]);
        await Assert.That(state.Status).IsEqualTo("Cancelling 2 builds");
    }

    [Test]
    public async Task EnterOpensEachBuild()
    {
        var actions = new RecordingActions();
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        state = Apply(state, new(Key: CommandKind.OpenBuild), actions);
        await Assert.That(actions.Calls.Count).IsEqualTo(2);
        await Assert.That(actions.Calls.All(_ => _.StartsWith("OpenUrl "))).IsTrue();
        await Assert.That(state.Status).IsEqualTo("Opened 2 builds");
    }

    [Test]
    public async Task CopyTakesEveryUrlALine()
    {
        var window = new FakeWindow();
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        var urls = string.Join('\n', MonitorSession.Marked(state).Select(_ => _.BuildUrl));
        state = Apply(state, new(Key: CommandKind.CopyBuildUrl), window: window);
        await Assert.That(window.Calls).Contains($"SetClipboard {urls}");
        await Assert.That(state.Status).IsEqualTo("Copied 2 build URLs");
    }

    /// <summary>
    /// A key that acts on one build says so, rather than act on whichever of them has the cursor.
    /// </summary>
    [Test]
    public async Task CopyLogAsksForOneBuild()
    {
        var actions = new RecordingActions();
        var state = Picked(Fixtures.WithBuilds(), failed, running);
        state = Apply(state, new(Key: CommandKind.CopyLog), actions);
        await Assert.That(actions.Calls).IsEmpty();
        await Assert.That(state.Status).IsEqualTo("Select one build to copy its log");
    }

    /// <summary>
    /// Both failures deferred, behind one Undo that brings both back.
    /// </summary>
    [Test]
    public async Task DeferringSeveralIsOneUndo()
    {
        var actions = new RecordingActions();
        var state = Picked(Fixtures.WithTwoFailures(), failed, "gh/Verify/release.yml/main");
        state = Apply(state, new(RightClickedRow: Row(state, failed)));
        var index = state.Menu!.Items.ToList().FindIndex(_ => _.Label == "Defer 2 failures for 3 days");
        state = Apply(state, new(ClickedMenuItem: index), actions);
        await Assert.That(state.Settings.Deferrals.Select(_ => _.Key)).IsEquivalentTo([failed, "gh/Verify/release.yml/main"]);
        await Assert.That(state.Status).IsEqualTo("Deferred the 2 failures for 3 days");
        await Assert.That(RowProjection.Rows(state).Any(_ => _.Build?.Status == BuildStatus.Failed)).IsFalse();
        state = Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.UndoExclude)), actions);
        await Assert.That(state.Settings.Deferrals).IsEmpty();
        await Assert.That(state.Status).IsEqualTo("Showing the 2 failures again");
    }

    [Test]
    public async Task AnExcludeTheyShareDropsThemAll()
    {
        var actions = new RecordingActions();
        var state = Picked(Fixtures.WithBuilds(), failed, running, passed);
        state = Apply(state, new(RightClickedRow: Row(state, failed)));
        var index = state.Menu!.Items.ToList().FindIndex(_ => _.Command == CommandKind.ExcludeOrg);
        state = Apply(state, new(ClickedMenuItem: index), actions);
        await Assert.That(RowProjection.Rows(state).Any(_ => _.Build?.ConnectionId == Fixtures.GitHub.Id)).IsFalse();
        await Assert.That(state.Marked).IsEmpty();
        await Assert.That(state.Status).IsEqualTo("Excluded VerifyTests org");
    }

    /// <summary>
    /// A poll re-sorts the rows, and the picked builds stay picked wherever they went.
    /// </summary>
    [Test]
    public async Task APollKeepsThePickedBuilds()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, passed);
        var builds = state.Builds
            .Where(_ => _.ConnectionId == Fixtures.GitHub.Id)
            .Select(_ => _.Key == running
                ? _ with
                {
                    Status = BuildStatus.Failed,
                    Finished = Fixtures.Now
                }
                : _)
            .ToImmutableArray();
        state = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], builds, Fixtures.Now);
        await Assert.That(Keys(state)).IsEquivalentTo([failed, passed]);
    }

    /// <summary>
    /// A filter that hides one of a pair leaves one picked, which is just the selection, and the
    /// hidden one does not come back picked when the filter is cleared.
    /// </summary>
    [Test]
    public async Task AFilterLetsGoOfWhatItHides()
    {
        var state = Picked(Fixtures.WithBuilds(), failed, passed);
        state = MonitorSession.Search(state, "inline");
        await Assert.That(MonitorSession.Marked(state)).IsEmpty();
        state = MonitorSession.Search(state, "");
        await Assert.That(MonitorSession.Marked(state)).IsEmpty();
    }
}
