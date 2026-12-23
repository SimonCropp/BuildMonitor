/// <summary>
/// One conversation on a pull request, oldest comment first: on a line of the change, on a file, or
/// on the pull request as a whole.
/// </summary>
/// <param name="File">The file it is on, from the root of the repository. Null for one on the pull
/// request as a whole.</param>
/// <param name="Line">The line it starts at. Null for one on a whole file.</param>
/// <param name="OnBase">Whether <paramref name="Line"/> numbers the file as it was before the
/// change, as a comment on a line the change removes does. Read as a line of the head, it would
/// point at unrelated code.</param>
/// <param name="Outdated">Whether the code under it has changed since, which leaves
/// <paramref name="Line"/> where it was when the comment was made. False where the host does not
/// say.</param>
/// <param name="Resolved">Whether someone marked it done, or null where the host has no such mark
/// for it, as GitHub has none for the conversation on the page.</param>
record PullRequestThread(
    IReadOnlyList<PullRequestComment> Comments,
    string? File = null,
    int? Line = null,
    bool OnBase = false,
    bool Outdated = false,
    bool? Resolved = null);
