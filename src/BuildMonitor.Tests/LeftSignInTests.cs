/// <summary>
/// A sign in the user has left. The browser or the device code can take minutes, and the flow kept
/// running through every way out but the page's own Cancel: when it ended it stored its token over
/// the credential of the connection the user had backed out of, and marked whichever connection's
/// editor was open by then as signed in.
/// </summary>
public class LeftSignInTests
{
    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    static string Cancelled(SessionState state) =>
        $"CancelSignIn {state.SignIn!.FlowId}";

    [Test]
    public async Task TheCancelButtonEndsTheFlow()
    {
        var actions = new RecordingActions();
        var state = Fixtures.SignInDevice();
        var cancel = ScreenBuilder.Buttons(state).ToList().FindIndex(_ => _.Command == CommandKind.CancelSignIn);
        var next = Apply(state, new(ClickedButton: cancel), actions);
        await Assert.That(next.SignIn).IsNull();
        await Assert.That(next.Page).IsEqualTo(Page.AddConnection);
        await Assert.That(actions.Calls).IsEquivalentTo([Cancelled(state)]);
    }

    /// <summary>
    /// Escape is the page's Cancel: back to the editor. It closed the editor as well, so backing
    /// out of the browser threw away the connection being added and everything typed for it.
    /// </summary>
    [Test]
    public async Task EscapeEndsTheFlowAndGoesBackToTheEditor()
    {
        var actions = new RecordingActions();
        var state = Fixtures.SignInDevice();
        var next = Apply(state, new(Key: CommandKind.CancelForm), actions);
        await Assert.That(next.SignIn).IsNull();
        await Assert.That(next.Page).IsEqualTo(Page.AddConnection);
        await Assert.That(Fixtures.ConnectionForm(next).Value(FormFields.Provider)).IsEqualTo("GitHub Actions");
        await Assert.That(actions.Calls).IsEquivalentTo([Cancelled(state)]);
    }

    /// <summary>
    /// The tray's menu opens a page over the sign in, which used to keep it, waiting for a result
    /// with nowhere to land.
    /// </summary>
    [Test]
    [Arguments(TrayMenu.Options)]
    [Arguments(TrayMenu.Connections)]
    [Arguments(TrayMenu.Filters)]
    [Arguments(TrayMenu.PullRequests)]
    public async Task APageOpenedFromTheTrayEndsTheFlow(string item)
    {
        var actions = new RecordingActions();
        var state = Fixtures.SignInDevice();
        var next = Apply(state, new(TrayItem: item), actions);
        await Assert.That(next.SignIn).IsNull();
        await Assert.That(actions.Calls).Contains(Cancelled(state));
        await Assert.That(actions.Calls.Count(_ => _.StartsWith("CancelSignIn", StringComparison.Ordinal))).IsEqualTo(1);
    }

    /// <summary>
    /// Copying the code again is still signing in.
    /// </summary>
    [Test]
    public async Task StayingOnThePageLeavesTheFlowRunning()
    {
        var actions = new RecordingActions();
        var state = Fixtures.SignInDevice();
        var next = Apply(state, new(Key: CommandKind.CopyUserCode), actions);
        await Assert.That(next.SignIn?.FlowId).IsEqualTo(state.SignIn!.FlowId);
        await Assert.That(actions.Calls).IsEmpty();
    }

    /// <summary>
    /// What the flow reports lands only on the editor of the connection it signs in, so another
    /// connection's editor opened since is not marked signed in with a credential it does not have.
    /// </summary>
    [Test]
    public async Task AResultForAnotherConnectionsEditorIsDropped()
    {
        var signingIn = Fixtures.SignInDevice();
        var flow = signingIn.SignIn!.FlowId;
        var state = MonitorSession.OpenEditConnection(signingIn, Fixtures.Jenkins.Id);
        await Assert.That(state.SignIn?.FlowId).IsEqualTo(flow);
        await Assert.That(MonitorSession.SignInCompleted(state, flow, "simon")).IsSameReferenceAs(state);
        await Assert.That(MonitorSession.SignInFailed(state, flow, "denied")).IsSameReferenceAs(state);
        await Assert.That(MonitorSession.SignInProgress(state, flow, "WXYZ-9876", "https://github.com/login/device")).IsSameReferenceAs(state);
    }

    [Test]
    public async Task AResultUnderAnotherPageIsDropped()
    {
        var signingIn = Fixtures.SignInDevice();
        var flow = signingIn.SignIn!.FlowId;
        var state = MonitorSession.OpenOptions(signingIn);
        await Assert.That(MonitorSession.SignInCompleted(state, flow, "simon")).IsSameReferenceAs(state);
    }
}
