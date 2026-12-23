/// <summary>
/// The secret store is the desktop's, and can be locked, refuse, or have no daemon to answer. Its
/// exception used to leave the applier, which runs inside the frame loop, and end the tray.
/// </summary>
public class SecretStoreFailureTests
{
    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    static int ButtonIndex(SessionState state, CommandKind command) =>
        ScreenBuilder.Buttons(state).ToList().FindIndex(_ => _.Command == command);

    static SessionState Typed(RecordingActions actions) =>
        Apply(Fixtures.ConnectionNew(), new(FieldChanges:
        [
            new(FormFields.Provider, "GitHub Actions"),
            new(FormFields.Auth, nameof(AuthMethod.Token)),
            new(FormFields.Name, "Work"),
            new(FormFields.Token, "ghp_secret")
        ]), actions);

    /// <summary>
    /// Nothing is saved, so what was typed is still there to save again once the store is unlocked,
    /// rather than a connection with no credential that fails its first poll.
    /// </summary>
    [Test]
    public async Task AStoreThatRefusesKeepsTheEditorOpen()
    {
        var actions = new RecordingActions
        {
            SecretError = "The keyring is locked"
        };
        var state = Typed(actions);
        var connections = state.Settings.Connections.Length;
        state = Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.Save)), actions);
        await Assert.That(state.Page).IsEqualTo(Page.AddConnection);
        await Assert.That(state.Form!.Error).IsEqualTo(new("Could not store the credential: The keyring is locked", FormFields.Token));
        await Assert.That(state.Form!.Value(FormFields.Token)).IsEqualTo("ghp_secret");
        await Assert.That(state.Settings.Connections.Length).IsEqualTo(connections);
        await Assert.That(actions.Calls).IsEquivalentTo(["StoreSecret connection:draft1"]);
    }

    /// <summary>
    /// The connection goes as asked, and the status says its credential did not.
    /// </summary>
    [Test]
    public async Task AStoreThatWillNotDeleteStillRemovesTheConnection()
    {
        var actions = new RecordingActions
        {
            SecretError = "The keyring is locked"
        };
        var state = MonitorSession.OpenRemoveConnection(Fixtures.ConnectionEdit());
        state = Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.ConfirmRemoveConnection)), actions);
        await Assert.That(state.Page).IsEqualTo(Page.Builds);
        await Assert.That(state.Settings.Connections.Any(_ => _.Id == Fixtures.Jenkins.Id)).IsFalse();
        await Assert.That(state.Status).IsEqualTo("Removed Jenkins, but its credential could not be deleted: The keyring is locked");
        await Assert.That(actions.Calls).IsEquivalentTo(["DeleteSecret connection:jenkins", "DeleteSecret connection:jenkins:refresh", "SaveSettings"]);
    }

    /// <summary>
    /// A sign in's refresh token outlives a token pasted over it, and the poller traded it for the
    /// old sign in once the pasted token was refused.
    /// </summary>
    [Test]
    public async Task SavingAPastedTokenDeletesTheRefreshToken()
    {
        var actions = new RecordingActions();
        var state = Typed(actions);
        Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.Save)), actions);
        await Assert.That(actions.Calls).IsEquivalentTo(["StoreSecret connection:draft1", "DeleteSecret connection:draft1:refresh", "SaveSettings", "Refresh draft1"]);
    }
}
