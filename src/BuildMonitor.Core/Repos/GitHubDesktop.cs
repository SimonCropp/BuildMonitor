/// <summary>
/// Cloning a GitHub repository that has no checkout under the code directory, through the link
/// GitHub Desktop registers, the one github.com's own "Open with GitHub Desktop" uses. Desktop
/// answers it with its clone dialog, the address filled in and the folder left for the user to
/// pick, so nothing is cloned until a second click there; for a repository it already has, it
/// opens that one instead.
/// <para>
/// <see cref="CloneLink(SessionState, Build)"/> is the one rule: the chip, the menu item and the
/// click all go through it, so a row cannot offer a clone that then opens nothing, and a checkout
/// found between the frame and the click opens nothing rather than a second clone of it.
/// </para>
/// </summary>
static class GitHubDesktop
{
    /// <summary>
    /// What GitHub Desktop registers on Windows and macOS. There is no Linux build of it, so there
    /// the scheme is never found and no row offers a clone.
    /// </summary>
    public const string Scheme = "x-github-client";

    /// <summary>
    /// Whether this machine has an app for <see cref="Scheme"/> links. Replaceable so a test never
    /// asks the desktop.
    /// </summary>
    public static Func<bool> Installed { get; set; } = () => LinkHandlers.Exists(Scheme);

    /// <summary>
    /// How long to wait before each time <see cref="Find"/> asks again: soon, for an app whose files
    /// were being replaced as it asked, then once more for a slower install.
    /// </summary>
    public static ImmutableArray<TimeSpan> Waits { get; } = [TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(1)];

    /// <summary>
    /// Asks whether the link has an app and puts the answer in the state, asking again after each of
    /// <paramref name="waits"/> until it has one.
    /// <para>
    /// A no can be only for now. Windows says nothing opens a scheme while the program registered
    /// for it is missing, as it is for a moment while that app updates. A tray and another dotnet
    /// tool that had taken the links were updated together, and the tray, asking once as it started,
    /// asked in the second before the other's program was back and offered no clone until it was
    /// next restarted.
    /// </para>
    /// </summary>
    public static async Task Find(SessionHost host, Func<bool> installed, IEnumerable<TimeSpan> waits)
    {
        if (Look(host, installed))
        {
            return;
        }

        foreach (var wait in waits)
        {
            await Task.Delay(wait);
            if (Look(host, installed))
            {
                return;
            }
        }
    }

    static bool Look(SessionHost host, Func<bool> installed)
    {
        var found = installed();
        Log.Information("GitHub Desktop {Found}", found ? "found" : "not found");
        host.Mutate(_ => MonitorSession.FoundGitHubDesktop(_, found));
        return found;
    }

    public static string? CloneLink(SessionState state, Build build) =>
        CloneLink(state.GitHubDesktop, state.ScannedCodeDirectory, state.LocalRepos, build);

    /// <summary>
    /// The link that hands <paramref name="build"/>'s repository to GitHub Desktop, or null where
    /// no clone is offered: Desktop was not found, no code directory has been scanned, the
    /// repository is checked out there already, or it is not on GitHub.
    /// <para>
    /// "Not checked out" is only known of a directory that was looked in. With no code directory
    /// set, or before the first scan lands, every GitHub row would offer a clone, the repositories
    /// checked out included.
    /// </para>
    /// </summary>
    /// <param name="installed">Whether Desktop's link handler was found.</param>
    /// <param name="scanned">The code directory <paramref name="localRepos"/> was scanned from, or
    /// null.</param>
    public static string? CloneLink(bool installed, string? scanned, ImmutableDictionary<string, string> localRepos, Build build) =>
        CloneLink(installed, scanned, build.RepoUrl, LocalRepos.Find(localRepos, build));

    /// <summary>
    /// The same rule for a pull request, offered only where neither the fork its branch is in nor
    /// the repository it merges into is checked out, and handing over <see cref="CloneUrl"/>.
    /// </summary>
    public static string? CloneLink(SessionState state, PullRequest pullRequest) =>
        CloneLink(state.GitHubDesktop, state.ScannedCodeDirectory, CloneUrl(pullRequest), LocalRepos.Find(state.LocalRepos, pullRequest));

    /// <summary>
    /// The same rule for the repository a code scanning alert is in.
    /// </summary>
    public static string? CloneLink(SessionState state, CodeAlert alert) =>
        CloneLink(state.GitHubDesktop, state.ScannedCodeDirectory, alert.RepoUrl, LocalRepos.Find(state.LocalRepos, alert.RepoName));

    /// <summary>
    /// What a clone of <paramref name="pullRequest"/> is of: the fork its branch is in, where it
    /// is from one, and otherwise the repository it merges into. The fork is where the branch is
    /// pushed, so a clone of the repository it merges into has nothing of the branch to check out
    /// and nowhere to push a fix to. A fork is on its repository's host, so its page is that host
    /// and the fork's owner/name, as a run's branch link is built.
    /// </summary>
    public static string CloneUrl(PullRequest pullRequest)
    {
        if (pullRequest.HeadRepository is not { } fork ||
            !Uri.TryCreate(pullRequest.RepoUrl, UriKind.Absolute, out var page))
        {
            return pullRequest.RepoUrl;
        }

        return $"{page.GetLeftPart(UriPartial.Authority)}/{fork}";
    }

    /// <summary>
    /// The owner/name of what <see cref="CloneUrl"/> is the page of.
    /// </summary>
    public static string CloneName(PullRequest pullRequest) =>
        pullRequest.HeadRepository ?? pullRequest.RepoName;

    /// <param name="checkout">Where the repository is checked out already, or null.</param>
    static string? CloneLink(bool installed, string? scanned, string? repoUrl, string? checkout)
    {
        if (!installed ||
            string.IsNullOrEmpty(scanned) ||
            !RepoHosts.IsGitHub(repoUrl) ||
            checkout is not null)
        {
            return null;
        }

        // Desktop takes the repository's page as it is and adds the .git itself.
        return $"{Scheme}://openRepo/{repoUrl!.TrimEnd('/')}";
    }
}
