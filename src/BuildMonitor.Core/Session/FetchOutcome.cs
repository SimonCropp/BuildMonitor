/// <summary>
/// What one scheduled cycle produced for a connection: the pipelines as discovered now, the
/// pipelines it fetched and their builds, which of those were fetched for the first time, the
/// health to show, what the credential may do to builds as last asked, and whether an Error is
/// only some of the groups failing.
/// </summary>
record FetchOutcome(
    ImmutableArray<Pipeline> Pipelines,
    ImmutableHashSet<string> Fetched,
    ImmutableHashSet<string> FirstFetch,
    ImmutableArray<Build> Builds,
    ConnectionHealth Health,
    string? Error,
    DateTimeOffset? RetryAfter,
    BuildAccess Access = BuildAccess.Unknown,
    bool Partial = false)
{
    /// <summary>
    /// What <see cref="IProvider.BlockedBy"/> said after this cycle's discovery.
    /// </summary>
    public ImmutableArray<string> BlockedBy { get; init; } = [];
}
