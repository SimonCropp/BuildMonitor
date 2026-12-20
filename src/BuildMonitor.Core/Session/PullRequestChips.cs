/// <summary>
/// The buttons a pull request's row carries: a prompt for an AI app and its checkout, or a clone
/// where there is none, as a build's row offers them. The pull request itself, its repository and
/// its review are links in the row's text and marks rather than chips. One list for the row, its
/// drop down and the click, as <see cref="RowChips"/> is for a build's, so the three cannot offer
/// different things.
/// </summary>
static class PullRequestChips
{
    public static IReadOnlyList<RowChip> Of(SessionState state, PullRequest pullRequest)
    {
        if (Directory(state, pullRequest) is { } directory)
        {
            // The build's triage chip, in kind and picture, so every head draws it as the one AI
            // button and a click reaches the one command. Only with a checkout, for the reason the
            // build's is: the prompt sends an assistant there, and the Claude app's link will not
            // open without a folder.
            var assistant = Assistants.Resolve(state.Settings.TriageAssistant, state.InstalledAssistants);
            return
            [
                new(ChipKind.Triage, PullRequestPrompt.Label(pullRequest), $"{Tooltip(pullRequest, assistant)}\n{directory}", "triage"),
                new(ChipKind.OpenDirectory, "Open dir", $"Open folder: {directory}", "folder")
            ];
        }

        if (GitHubDesktop.CloneLink(state, pullRequest) is not null)
        {
            return [new(ChipKind.Clone, "Clone", $"Clone in GitHub Desktop: {GitHubDesktop.CloneUrl(pullRequest)}", "clone")];
        }

        return [];
    }

    /// <summary>
    /// Names the app before the click, as the build's triage chip does, since the click is what
    /// brings it forward, and says what the prompt asks for, since the one picture stands for a
    /// review and a triage alike.
    /// </summary>
    static string Tooltip(PullRequest pullRequest, Assistant? assistant)
    {
        var what = What(pullRequest);
        if (assistant is null)
        {
            return $"Copy a prompt to {what}";
        }

        return $"Open a prompt in {assistant.Name} to {what}";
    }

    static string What(PullRequest pullRequest)
    {
        if (PullRequestPrompt.Triages(pullRequest))
        {
            return "triage this pull request";
        }

        if (pullRequest.Role == PullRequestRole.Authored)
        {
            return "review your pull request";
        }

        return "review this pull request";
    }

    /// <summary>
    /// Where the pull request is checked out under the code directory, the fork its branch is in
    /// or the repository it merges into, or null. See <see cref="LocalRepos.Find(ImmutableDictionary{string, string}, PullRequest)"/>.
    /// </summary>
    public static string? Directory(SessionState state, PullRequest pullRequest) =>
        LocalRepos.Find(state.LocalRepos, pullRequest);

    /// <summary>
    /// The one checkout every one of the pull requests is found in, or null where any has none or
    /// they are in different ones, as <see cref="LocalRepos.Shared"/> is for several builds:
    /// opening one of several would be opening one picked at random.
    /// </summary>
    public static string? SharedDirectory(SessionState state, ImmutableArray<PullRequest> pullRequests)
    {
        string? shared = null;
        foreach (var pullRequest in pullRequests)
        {
            if (Directory(state, pullRequest) is not { } directory)
            {
                return null;
            }

            if (shared is null)
            {
                shared = directory;
                continue;
            }

            if (!string.Equals(shared, directory, StringComparison.Ordinal))
            {
                return null;
            }
        }

        return shared;
    }
}
