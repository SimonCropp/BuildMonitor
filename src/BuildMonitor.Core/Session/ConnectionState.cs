/// <summary>
/// The runtime half of a <see cref="Settings"/> connection: how the last poll went.
/// </summary>
record ConnectionState(
    Connection Connection,
    ConnectionHealth Health,
    string? Error,
    DateTimeOffset? LastPolled,
    ImmutableArray<Pipeline> Pipelines,
    DateTimeOffset? RetryAfter,
    // How far the poll in progress has got, when the provider counts. Null between polls.
    PollProgress? Progress = null,
    // What the credential may do to builds, as the poller last asked.
    BuildAccess Access = BuildAccess.Unknown,
    // An Error from some of the connection's groups while the rest still poll, as one request's
    // DNS lookup failing out of a hundred: the rows are mostly current, so it does not outrank a
    // failing build on the tray icon.
    bool Partial = false)
{
    /// <summary>
    /// The organizations that have not granted the sign in access, so whose builds are missing. Beside
    /// the health rather than one of its states: everything else on the connection polls as it should,
    /// and an amber icon until someone else's owner answers a request would be read past.
    /// </summary>
    public ImmutableArray<string> BlockedBy { get; init; } = [];

    public static ConnectionState Start(Connection connection) =>
        new(connection, ConnectionHealth.Unpolled, null, null, [], null);

    public string Describe(DateTimeOffset now) =>
        Health switch
        {
            ConnectionHealth.Unpolled => "not polled yet",
            ConnectionHealth.Polling => Progress is { } progress ? $"polling {progress.Done}/{progress.Total}" : "polling",
            ConnectionHealth.Error => $"error: {Error}",
            ConnectionHealth.NeedsAuth => "sign in required",
            ConnectionHealth.RateLimited => RetryAfter is null
                ? "rate limited"
                : $"rate limited, retrying in {(global::Progress.Age(RetryAfter.Value - now))}",
            _ => ""
        };
}
