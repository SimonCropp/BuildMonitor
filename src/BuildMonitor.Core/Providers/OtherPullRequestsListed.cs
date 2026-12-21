/// <summary>
/// What <see cref="OtherPullRequests"/> last listed, of which repositories, and when, kept in the
/// connection's <see cref="ProviderMemory"/> between polls.
/// </summary>
record OtherPullRequestsListed(DateTimeOffset At, ImmutableArray<WatchedRepo> Repos, IReadOnlyList<PullRequest> PullRequests)
{
    /// <summary>
    /// Whether this listing still answers for <paramref name="repos"/>: they are the ones it
    /// listed, and it is younger than <see cref="OtherPullRequests.Interval"/>. A repository newly
    /// watched or dropped lists again at once, rather than the list missing it, or keeping it, for
    /// up to the interval.
    /// </summary>
    public bool Holds(ImmutableArray<WatchedRepo> repos, DateTimeOffset now) =>
        now - At < OtherPullRequests.Interval &&
        Repos.SequenceEqual(repos);
}
