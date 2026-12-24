/// <summary>
/// What the two connection editors share: the fields below the provider, and the id a credential
/// is stored under. The id is fixed when the page opens rather than picked at save from whichever
/// of two nullable ids was set, which could store one connection's token under another's id.
/// </summary>
abstract record ConnectionFormState : FormState
{
    /// <summary>
    /// A new connection's draft id, or the id of the connection being edited. Known before the
    /// save so a browser sign in can store its token before the connection exists.
    /// </summary>
    public required string ConnectionId { get; init; }

    /// <summary>
    /// A credential is stored under <see cref="ConnectionId"/>: always for a connection being
    /// edited, and for a new one once its sign in has finished.
    /// </summary>
    public bool SignedIn { get; init; }

    /// <summary>
    /// A result line: a test outcome, who signed in.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// The test this editor is waiting on, or null where it waits on none. Its result is taken
    /// under this id and no other: taken by whichever form was open when it came, a test of one
    /// connection wrote who it had signed in as onto another connection's editor opened since, or
    /// its failure onto the options, and the slower of two tests of one editor replaced the answer
    /// to the later one.
    /// </summary>
    public Guid? TestId { get; init; }

    /// <summary>
    /// The connections page this editor was opened from, which closing the editor goes back to.
    /// Null where it was opened from anywhere else, such as a row's menu or the footer, which go
    /// back to the builds page. Every way out used to go to the builds page, so adding a second
    /// connection meant finding the list again.
    /// </summary>
    public ConnectionsFormState? Connections { get; init; }

    public abstract ProviderDescriptor Descriptor { get; }
}
