/// <summary>
/// A connection test's answer. The test runs off the loop for as long as the server takes, in
/// which the user can leave the editor, and its answer was written onto whichever form was open
/// when it came: who it signed in as onto another connection's editor, or its failure onto the
/// options.
/// </summary>
public class TestResultTests
{
    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    static SessionState Test(SessionState state, RecordingActions actions) =>
        Apply(state, new(Key: CommandKind.TestConnection), actions);

    [Test]
    public async Task APassIsTheEditorsMessage()
    {
        var actions = new RecordingActions();
        var state = Test(Fixtures.ConnectionEdit(), actions);
        await Assert.That(Fixtures.ConnectionForm(state).Message).IsEqualTo("Testing...");
        await Assert.That(actions.Calls).IsEquivalentTo(["Test jenkins token=False"]);

        state = MonitorSession.TestCompleted(state, actions.TestId, true, "Signed in as simon");
        await Assert.That(Fixtures.ConnectionForm(state).Message).IsEqualTo("Signed in as simon");
        await Assert.That(state.Form!.Error).IsNull();
    }

    [Test]
    public async Task AFailureIsTheEditorsError()
    {
        var actions = new RecordingActions();
        var state = Test(Fixtures.ConnectionEdit(), actions);
        state = MonitorSession.TestCompleted(state, actions.TestId, false, "401 Unauthorized");
        await Assert.That(Fixtures.ConnectionForm(state).Message).IsNull();
        await Assert.That(state.Form!.Error).IsEqualTo(new("401 Unauthorized"));
    }

    /// <summary>
    /// The editor of another connection, opened from the tray's menu while the first one's test
    /// ran, said the first one's account had signed in.
    /// </summary>
    [Test]
    public async Task AnotherConnectionsEditorDoesNotTakeIt()
    {
        var actions = new RecordingActions();
        Test(Fixtures.ConnectionNew(), actions);
        var other = Fixtures.ConnectionEdit();
        await Assert.That(MonitorSession.TestCompleted(other, actions.TestId, true, "Signed in as simon")).IsSameReferenceAs(other);
        await Assert.That(MonitorSession.TestCompleted(other, actions.TestId, false, "401 Unauthorized")).IsSameReferenceAs(other);
    }

    /// <summary>
    /// A failure went to any form at all, so the options showed the error of a connection whose
    /// editor had been left.
    /// </summary>
    [Test]
    public async Task AFormThatIsNoEditorDoesNotTakeIt()
    {
        var actions = new RecordingActions();
        var state = Test(Fixtures.ConnectionEdit(), actions);
        state = Apply(state, new(TrayItem: TrayMenu.Options), actions);
        await Assert.That(state.Page).IsEqualTo(Page.Options);
        await Assert.That(MonitorSession.TestCompleted(state, actions.TestId, false, "401 Unauthorized")).IsSameReferenceAs(state);
    }

    [Test]
    public async Task TheBuildsPageDoesNotTakeIt()
    {
        var actions = new RecordingActions();
        var state = Test(Fixtures.ConnectionEdit(), actions);
        state = Apply(state, new(Key: CommandKind.CancelForm), actions);
        await Assert.That(MonitorSession.TestCompleted(state, actions.TestId, true, "Signed in as simon")).IsSameReferenceAs(state);
    }

    /// <summary>
    /// Test clicked twice, the server changed between: the answer for the first server came after
    /// the second's and replaced it.
    /// </summary>
    [Test]
    public async Task OnlyTheLatestTestIsTaken()
    {
        var actions = new RecordingActions();
        var state = Test(Fixtures.ConnectionEdit(), actions);
        var first = actions.TestId;
        state = Test(state, actions);
        var second = actions.TestId;
        await Assert.That(second).IsNotEqualTo(first);

        state = MonitorSession.TestCompleted(state, second, true, "Signed in as simon");
        await Assert.That(MonitorSession.TestCompleted(state, first, false, "Timed out")).IsSameReferenceAs(state);
        await Assert.That(Fixtures.ConnectionForm(state).Message).IsEqualTo("Signed in as simon");
    }

    /// <summary>
    /// Taken once, so a second answer under the same id, which nothing sends, is not a way to write
    /// on the editor later.
    /// </summary>
    [Test]
    public async Task AnAnswerIsTakenOnce()
    {
        var actions = new RecordingActions();
        var state = Test(Fixtures.ConnectionEdit(), actions);
        state = MonitorSession.TestCompleted(state, actions.TestId, true, "Signed in as simon");
        await Assert.That(MonitorSession.TestCompleted(state, actions.TestId, false, "Timed out")).IsSameReferenceAs(state);
    }

    /// <summary>
    /// Remove clicked while the test ran, then answered no: the editor it goes back to has the
    /// test's answer rather than a "Testing..." nothing would ever replace.
    /// </summary>
    [Test]
    public async Task TheEditorBehindARemoveStillTakesIt()
    {
        var actions = new RecordingActions();
        var state = Test(Fixtures.ConnectionEdit(), actions);
        state = MonitorSession.OpenRemoveConnection(state);
        await Assert.That(state.Page).IsEqualTo(Page.RemoveConnection);

        state = MonitorSession.TestCompleted(state, actions.TestId, true, "Signed in as simon");
        state = MonitorSession.CancelRemoveConnection(state);
        await Assert.That(state.Page).IsEqualTo(Page.EditConnection);
        await Assert.That(Fixtures.ConnectionForm(state).Message).IsEqualTo("Signed in as simon");
    }
}
