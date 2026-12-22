/// <summary>
/// A click and a turn of the wheel read in the same frame. The click's row counts from the top of
/// the rows drawn, which the wheel has since moved, and read against the scrolled top it landed that
/// many rows away: a Retry or Cancel chip there acted on another build at once.
/// </summary>
public class ScrolledClickTests
{
    const string failed = "gh/Verify/test.yml/feature/inline";

    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    /// <summary>
    /// Three rows high, so the list has somewhere to scroll.
    /// </summary>
    static SessionState Short() =>
        MonitorSession.Resize(Fixtures.WithBuilds(), 120, 9);

    [Test]
    public async Task TheRowClickedIsTheOneDrawn()
    {
        var actions = new RecordingActions();
        var state = Short();
        await Assert.That(state.ScrollTop).IsEqualTo(0);
        var next = Apply(state, new(ClickedRow: 1, ScrollDelta: 2), actions);
        await Assert.That(next.SelectedRow).IsEqualTo(1);
    }

    [Test]
    public async Task TheChipClickedActsOnTheBuildDrawn()
    {
        var actions = new RecordingActions();
        var state = Short();
        var row = Fixtures.RowOf(state, _ => _.Build?.Key == failed);
        state = MonitorSession.ScrollTo(state, Math.Max(0, row - 1));
        var top = state.ScrollTop;
        var delta = 1;
        if (top > 0)
        {
            delta = -1;
        }

        var next = Apply(state, new(ClickedChipRow: row - top, ClickedChip: ChipKind.Retry, ScrollDelta: delta), actions);
        await Assert.That(next.SelectedRow).IsEqualTo(row);
        await Assert.That(actions.Calls).IsEquivalentTo([$"Retry {failed}"]);
    }

    [Test]
    public async Task TheRowRightClickedIsTheOneDrawn()
    {
        var actions = new RecordingActions();
        var state = Short();
        var row = Fixtures.RowOf(state, _ => _.Build?.Key == failed);
        state = MonitorSession.ScrollTo(state, Math.Max(0, row - 1));
        var top = state.ScrollTop;
        var delta = 1;
        if (top > 0)
        {
            delta = -1;
        }

        var next = Apply(state, new(RightClickedRow: row - top, ScrollDelta: delta), actions);
        await Assert.That(next.Menu?.Row).IsEqualTo(row);
    }
}
