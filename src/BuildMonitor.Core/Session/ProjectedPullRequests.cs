/// <summary>
/// What <see cref="PullRequestProjection.Rows"/> last returned and what it was projected from,
/// which it hands back while a state holds the same instances of them. The settings are compared
/// whole, as <see cref="SortedBuilds"/> compares them: the option and the filters both live there,
/// and any change to either replaces the instance.
/// </summary>
sealed record ProjectedPullRequests(ImmutableArray<PullRequest> PullRequests, Settings Settings, string Search, ImmutableHashSet<PullRequestSection> ClosedSections, ImmutableArray<PullRequestRow> Rows)
{
    public bool IsFor(SessionState state) =>
        PullRequests == state.PullRequests &&
        ReferenceEquals(Settings, state.Settings) &&
        Search == state.Search &&
        ReferenceEquals(ClosedSections, state.ClosedSections);
}
