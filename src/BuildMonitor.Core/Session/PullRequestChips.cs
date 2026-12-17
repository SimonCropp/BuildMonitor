/// <summary>
/// The buttons a pull request's row carries: its checkout, or a clone where there is none, as a
/// build's row offers them. The pull request itself, its repository and its review are links in
/// the row's text and marks rather than chips. One list for the row, its drop down and the click,
/// as <see cref="RowChips"/> is for a build's, so the three cannot offer different things.
/// </summary>
static class PullRequestChips
{
    public static IReadOnlyList<RowChip> Of(SessionState state, PullRequest pullRequest)
    {
        if (Directory(state, pullRequest) is { } directory)
        {
            return [new(ChipKind.OpenDirectory, "Open dir", $"Open folder: {directory}", "folder")];
        }

        if (GitHubDesktop.CloneLink(state, pullRequest) is not null)
        {
            return [new(ChipKind.Clone, "Clone", $"Clone in GitHub Desktop: {GitHubDesktop.CloneUrl(pullRequest)}", "clone")];
        }

        return [];
    }

    /// <summary>
    /// Where the pull request is checked out under the code directory, the fork its branch is in
    /// or the repository it merges into, or null. See <see cref="LocalRepos.Find(ImmutableDictionary{string, string}, PullRequest)"/>.
    /// </summary>
    public static string? Directory(SessionState state, PullRequest pullRequest) =>
        LocalRepos.Find(state.LocalRepos, pullRequest);
}
