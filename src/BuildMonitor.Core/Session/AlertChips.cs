/// <summary>
/// The buttons a code scanning alert's row carries: its repository's checkout, or a clone where
/// there is none. The alert itself and its repository are links in the row's text. One list for the
/// row, its drop down and the click, as <see cref="PullRequestChips"/> is for a pull request's.
/// </summary>
static class AlertChips
{
    public static IReadOnlyList<RowChip> Of(SessionState state, CodeAlert alert)
    {
        if (Directory(state, alert) is { } directory)
        {
            return [new(ChipKind.OpenDirectory, "Open dir", $"Open folder: {directory}", "folder")];
        }

        if (GitHubDesktop.CloneLink(state, alert) is not null)
        {
            return [new(ChipKind.Clone, "Clone", $"Clone in GitHub Desktop: {alert.RepoUrl}", "clone")];
        }

        return [];
    }

    /// <summary>
    /// Where the alert's repository is checked out under the code directory, or null.
    /// </summary>
    public static string? Directory(SessionState state, CodeAlert alert) =>
        LocalRepos.Find(state.LocalRepos, alert.RepoName);
}
