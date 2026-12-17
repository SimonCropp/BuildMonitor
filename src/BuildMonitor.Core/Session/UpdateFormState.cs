sealed record UpdateFormState : FormState
{
    /// <summary>
    /// What the update page found running when it opened. Read once rather than rebuilt every
    /// frame, because listing processes is not something to do sixty times a second, and because
    /// the set the user was warned about should be the set they agreed to.
    /// </summary>
    public required McpServers Servers { get; init; }

    /// <summary>
    /// What was found published, or null while the check is still out. The page offers no update
    /// until it is back, since one from the newest version would only start the same one again.
    /// </summary>
    public UpdateCheck? Check { get; init; }

    /// <summary>
    /// The about page this was opened from, which a Cancel goes back to, and through it the options
    /// behind that. Null where the tray opened it, which cancels to the builds page.
    /// </summary>
    public AboutFormState? About { get; init; }

    public override Page Page => Page.Update;
}
