/// <summary>
/// What <see cref="PullRequestList.Shown"/> last returned and what it read, which it hands back
/// while a state holds the same instances of them. A frame asked for it three times over, for the
/// tray's hover, the list's header and the tabs, and each time filtered and sorted every pull
/// request again, though nothing it reads moves between frames. Keyed on the settings it reads
/// rather than the settings whole, so a window settling or a group toggled does not sort them again.
/// The pull requests are those <see cref="BranchChecks.Of"/> folded the builds into, which is the
/// same array across a poll of builds that moved none of their checks.
/// </summary>
sealed record ShownPullRequests(
    ImmutableArray<PullRequest> PullRequests,
    ImmutableArray<Filter> Filters,
    ImmutableArray<Deferral> Deferrals,
    bool ShowOthers,
    PullRequestOrder Order,
    ImmutableArray<PullRequest> Shown)
{
    public bool IsFor(ImmutableArray<PullRequest> pullRequests, Settings settings) =>
        PullRequests == pullRequests &&
        Filters == settings.Filters &&
        Deferrals == settings.Deferrals &&
        ShowOthers == settings.ShowOtherPullRequests &&
        Order == settings.PullRequestOrder;
}
