/// <summary>
/// What <see cref="BranchChecks.Of"/> last returned and what it was folded from, which it hands
/// back while a state holds the same instances of them. The settings are compared whole, since the
/// filters that leave a pipeline's builds out live there.
/// </summary>
sealed record FoldedChecks(ImmutableArray<Build> Builds, ImmutableArray<PullRequest> Source, Settings Settings, ImmutableArray<PullRequest> PullRequests)
{
    public bool IsFor(SessionState state) =>
        Builds == state.Builds &&
        Source == state.PullRequests &&
        ReferenceEquals(Settings, state.Settings);
}
