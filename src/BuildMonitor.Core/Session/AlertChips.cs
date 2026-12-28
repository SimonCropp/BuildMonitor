/// <summary>
/// The buttons a code scanning alert's row carries: a prompt for an AI app to fix it and its
/// repository's checkout, or a clone where there is none. The alert itself and its repository are
/// links in the row's text. One list for the row, its drop down and the click, as
/// <see cref="PullRequestChips"/> is for a pull request's.
/// </summary>
static class AlertChips
{
    public static IReadOnlyList<RowChip> Of(SessionState state, CodeAlert alert)
    {
        if (Directory(state, alert) is { } directory)
        {
            // The build's triage chip, in kind and picture, and only with a checkout, both for the
            // reasons a pull request's prompt is.
            var assistant = Assistants.Resolve(state.Settings.TriageAssistant, state.InstalledAssistants);
            return
            [
                new(ChipKind.Triage, AlertPrompt.Label, $"{Tooltip(assistant)}\n{directory}", "triage"),
                new(ChipKind.OpenDirectory, "Open dir", $"Open folder: {directory}", "folder")
            ];
        }

        if (GitHubDesktop.CloneLink(state, alert) is not null)
        {
            return [new(ChipKind.Clone, "Clone", $"Clone in GitHub Desktop: {alert.RepoUrl}", "clone")];
        }

        return [];
    }

    /// <summary>
    /// Names the app before the click, as a pull request's does, since the click is what brings it
    /// forward.
    /// </summary>
    static string Tooltip(Assistant? assistant)
    {
        if (assistant is null)
        {
            return "Copy a prompt to fix this alert";
        }

        return $"Open a prompt in {assistant.Name} to fix this alert";
    }

    /// <summary>
    /// Where the alert's repository is checked out under the code directory, or null.
    /// </summary>
    public static string? Directory(SessionState state, CodeAlert alert) =>
        LocalRepos.Find(state.LocalRepos, alert.RepoName);
}
