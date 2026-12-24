/// <summary>
/// The credential a new connection's sign in stores under the draft's id, before there is a
/// connection to hold it. It outlived what it was for: a change of provider or server left the
/// editor signed in, so the connection was saved with another service's token, and every way out
/// of the editor but its own Cancel left the token in the desktop's keyring for good.
/// </summary>
public class DraftCredentialTests
{
    static readonly string[] deleted = ["DeleteSecret connection:draft1", "DeleteSecret connection:draft1:refresh"];

    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    static int ButtonIndex(SessionState state, CommandKind command) =>
        ScreenBuilder.Buttons(state).ToList().FindIndex(_ => _.Command == command);

    /// <summary>
    /// A new GitHub connection, signed in by device code and not yet saved.
    /// </summary>
    static SessionState SignedIn()
    {
        var state = Fixtures.SignInDevice();
        return MonitorSession.SignInCompleted(state, state.SignIn!.FlowId, "simon");
    }

    [Test]
    [Arguments(FormFields.Provider, "GitLab CI")]
    [Arguments(FormFields.Server, "https://github.example.com")]
    [Arguments(FormFields.Auth, nameof(AuthMethod.Browser))]
    public async Task ChangingWhatTheSignInWasForSignsOut(string field, string value)
    {
        var actions = new RecordingActions();
        var state = Apply(SignedIn(), new(FieldChanges: [new(field, value)]), actions);
        var form = Fixtures.ConnectionForm(state);
        await Assert.That(form.SignedIn).IsFalse();
        await Assert.That(form.Message).IsNull();
        // Not to be saved until it has a credential of its own again.
        await Assert.That(ConnectionDraft.Validate(form)).IsNotNull();
        await Assert.That(actions.Calls).IsEquivalentTo(deleted);
    }

    /// <summary>
    /// A sign in's token is not a token typed in: saved as one, GitLab is sent it in the header it
    /// looks access tokens up by, and refuses it.
    /// </summary>
    [Test]
    public async Task SwitchingToATokenAsksForOne()
    {
        var actions = new RecordingActions();
        var state = Apply(SignedIn(), new(FieldChanges: [new(FormFields.Auth, nameof(AuthMethod.Token))]), actions);
        await Assert.That(ConnectionDraft.Validate(Fixtures.ConnectionForm(state))?.Field).IsEqualTo(FormFields.Token);
        await Assert.That(actions.Calls).IsEquivalentTo(deleted);
    }

    /// <summary>
    /// A head reports a field whenever its text changes, and a server retyped as it was, or with
    /// the slash the save trims, is the server the sign in was for.
    /// </summary>
    [Test]
    public async Task TheSameServerRetypedStaysSignedIn()
    {
        var actions = new RecordingActions();
        var signedIn = SignedIn();
        var server = Fixtures.ConnectionForm(signedIn).Value(FormFields.Server);
        var state = Apply(signedIn, new(FieldChanges: [new(FormFields.Server, $"{server}/")]), actions);
        await Assert.That(Fixtures.ConnectionForm(state).SignedIn).IsTrue();
        await Assert.That(actions.Calls).IsEmpty();
    }

    [Test]
    public async Task AnyOtherFieldStaysSignedIn()
    {
        var actions = new RecordingActions();
        var state = Apply(SignedIn(), new(FieldChanges: [new(FormFields.Name, "Work")]), actions);
        var form = Fixtures.ConnectionForm(state);
        await Assert.That(form.SignedIn).IsTrue();
        await Assert.That(form.Message).IsEqualTo("Signed in as simon.");
        await Assert.That(actions.Calls).IsEmpty();
    }

    /// <summary>
    /// An existing connection's credential is its own, whatever is edited: a server that moved
    /// hosts keeps the token it was given.
    /// </summary>
    [Test]
    public async Task AnEditedConnectionKeepsItsCredential()
    {
        var actions = new RecordingActions();
        var state = Apply(Fixtures.ConnectionEdit(), new(FieldChanges: [new(FormFields.Server, "https://ci.example.com")]), actions);
        await Assert.That(Fixtures.ConnectionForm(state).SignedIn).IsTrue();
        state = Apply(state, new(TrayItem: TrayMenu.Filters), actions);
        await Assert.That(state.Page).IsEqualTo(Page.Filters);
        await Assert.That(actions.Calls.Where(_ => _.StartsWith("DeleteSecret", StringComparison.Ordinal))).IsEmpty();
    }

    /// <summary>
    /// The tray's menu opens a page over the editor, which is the editor left with nothing saved.
    /// Only the editor's own Cancel deleted the token.
    /// </summary>
    [Test]
    [Arguments(TrayMenu.Options)]
    [Arguments(TrayMenu.Connections)]
    [Arguments(TrayMenu.Filters)]
    [Arguments(TrayMenu.PullRequests)]
    [Arguments(TrayMenu.Exit)]
    public async Task LeavingFromTheTrayDeletesIt(string item)
    {
        var actions = new RecordingActions();
        Apply(SignedIn(), new(TrayItem: item), actions);
        await Assert.That(actions.Calls.Where(_ => _.StartsWith("DeleteSecret", StringComparison.Ordinal))).IsEquivalentTo(deleted);
    }

    [Test]
    public async Task CancellingDeletesItOnce()
    {
        var actions = new RecordingActions();
        var state = SignedIn();
        state = Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.CancelForm)), actions);
        await Assert.That(state.Page).IsEqualTo(Page.Builds);
        await Assert.That(actions.Calls).IsEquivalentTo(deleted);
    }

    /// <summary>
    /// Saved, the credential is the connection's.
    /// </summary>
    [Test]
    public async Task SavingKeepsIt()
    {
        var actions = new RecordingActions();
        var state = SignedIn();
        state = Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.Save)), actions);
        await Assert.That(state.Settings.Connections.Any(_ => _.Id == "draft1")).IsTrue();
        await Assert.That(actions.Calls).IsEquivalentTo(["SaveSettings", "Refresh draft1"]);
    }

    /// <summary>
    /// Signing in a second time, and backing out of it, leaves the first sign in standing.
    /// </summary>
    [Test]
    public async Task SigningInAgainKeepsIt()
    {
        var actions = new RecordingActions();
        var state = Apply(SignedIn(), new(Key: CommandKind.SignIn), actions);
        await Assert.That(state.Page).IsEqualTo(Page.SignIn);
        var flow = state.SignIn!.FlowId;
        state = Apply(state, new(Key: CommandKind.CancelForm), actions);
        await Assert.That(state.Page).IsEqualTo(Page.AddConnection);
        await Assert.That(Fixtures.ConnectionForm(state).SignedIn).IsTrue();
        await Assert.That(actions.Calls).IsEquivalentTo(["SignIn github Device", $"CancelSignIn {flow}"]);
    }
}
