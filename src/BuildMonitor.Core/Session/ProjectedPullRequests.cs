/// <summary>
/// What <see cref="PullRequestProjection.Rows"/> last returned and what it was projected from,
/// which it hands back while a state holds the same instances of them. The settings are compared
/// whole, as <see cref="SortedBuilds"/> compares them: the options and the filters live there, and
/// any change to one replaces the instance. The pull requests are those
/// <see cref="BranchChecks.Of"/> folded the builds into, which is the same array across a poll of
/// builds that moved none of their checks.
/// </summary>
sealed record ProjectedPullRequests(
    ImmutableArray<PullRequest> PullRequests,
    ImmutableArray<CodeAlert> CodeAlerts,
    Settings Settings,
    string Search,
    ImmutableHashSet<PullRequestSection> ClosedSections,
    ImmutableHashSet<string> OpenedOtherRepos,
    ImmutableHashSet<string> ClosedWhileFiltering,
    ImmutableArray<PullRequestRow> Rows)
{
    public bool IsFor(SessionState state) =>
        PullRequests == BranchChecks.Of(state) &&
        CodeAlerts == state.CodeAlerts &&
        ReferenceEquals(Settings, state.Settings) &&
        Search == state.Search &&
        ReferenceEquals(ClosedSections, state.ClosedSections) &&
        ReferenceEquals(OpenedOtherRepos, state.OpenedOtherRepos) &&
        ReferenceEquals(ClosedWhileFiltering, state.ClosedWhileFiltering);
}
