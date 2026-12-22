/// <summary>
/// A footer button is what the screen clicked on drew there. The footer changes without any input,
/// a poll putting a connection's Sign in up or taking it down, so by the time a click is read the
/// slot under it can hold the button beside the one the user saw.
/// </summary>
public class DrawnButtonTests
{
    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    /// <summary>
    /// The Undo was last when drawn, and a poll that found GitHub refusing put Sign in in its slot:
    /// by the slot alone, the click opened GitHub's editor rather than undoing.
    /// </summary>
    [Test]
    public async Task AButtonMovedByAPollStillGetsTheClick()
    {
        var actions = new RecordingActions();
        var builds = Fixtures.WithBuilds();
        var row = Fixtures.RowOf(builds, _ => _.Build?.Key == "gh/Verify/test.yml/feature/inline");
        var state = Apply(builds, new(RightClickedRow: row), actions);
        state = Apply(state, new(ClickedMenuItem: state.Menu!.Items.ToList().FindIndex(_ => _.Command == CommandKind.ExcludeBranch)), actions);
        var drawn = ScreenBuilder.Build(state, Fixtures.Now);
        var undo = drawn.Buttons.ToList().FindIndex(_ => _.Command == CommandKind.UndoExclude);

        state = MonitorSession.SetHealth(state, Fixtures.GitHub.Id, ConnectionHealth.NeedsAuth, "401");
        await Assert.That(ScreenBuilder.Buttons(state)[undo].Command).IsEqualTo(CommandKind.EditUnhealthyConnection);

        state = Apply(state, MonitorProgram.Stamp(new(ClickedButton: undo), drawn), actions);
        await Assert.That(state.Page).IsEqualTo(Page.Builds);
        await Assert.That(state.Undo).IsNull();
        await Assert.That(state.Status).StartsWith("Showing the");
    }

    /// <summary>
    /// The sign in finished between the frame and the click on its Cancel, and the editor it went
    /// back to has Test in that slot: a click on a button no longer offered does nothing.
    /// </summary>
    [Test]
    public async Task AButtonNoLongerOfferedDoesNothing()
    {
        var actions = new RecordingActions();
        var signingIn = Fixtures.SignInDevice();
        var drawn = ScreenBuilder.Build(signingIn, Fixtures.Now);
        var cancel = drawn.Buttons.ToList().FindIndex(_ => _.Command == CommandKind.CancelSignIn);
        var state = MonitorSession.SignInCompleted(signingIn, signingIn.SignIn!.FlowId, "simon");
        await Assert.That(ScreenBuilder.Buttons(state)[cancel].Command).IsEqualTo(CommandKind.TestConnection);

        var next = Apply(state, MonitorProgram.Stamp(new(ClickedButton: cancel), drawn), actions);
        await Assert.That(next.Page).IsEqualTo(Page.AddConnection);
        await Assert.That(actions.Calls).IsEmpty();
    }

    [Test]
    public async Task TheLoopStampsTheDrawnCommand()
    {
        var drawn = ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now);
        await Assert.That(MonitorProgram.Stamp(new(ClickedButton: 1), drawn).ClickedButtonCommand).IsEqualTo(drawn.Buttons[1].Command);
        await Assert.That(MonitorProgram.Stamp(new(ClickedButton: -1), drawn).ClickedButtonCommand).IsNull();
        await Assert.That(MonitorProgram.Stamp(new(ClickedButton: 1), null).ClickedButtonCommand).IsNull();
    }
}
