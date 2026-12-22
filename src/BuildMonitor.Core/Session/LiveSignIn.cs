/// <summary>
/// The sign in that can still land: the one whose connection's editor is the form open. The tray's
/// menu opens another page over the sign in without ending it, and from there an editor for another
/// connection, so a flow counted as live by its id alone signed that editor in, while the token went
/// under the first connection's id and the second was saved with none.
/// </summary>
static class LiveSignIn
{
    public static SignInState? Of(SessionState state)
    {
        if (state is {SignIn: { } signIn, Form: ConnectionFormState form} &&
            form.ConnectionId == signIn.Connection.Id)
        {
            return signIn;
        }

        return null;
    }

    public static bool Is(SessionState state, Guid flowId) =>
        Of(state)?.FlowId == flowId;
}
