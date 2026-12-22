/// <summary>
/// Which failing builds are news since the last look.
/// <para>
/// A failure is news once: one look to the next, a red pipeline stays red, and said again on every
/// look it would bury the session. It is known by its key, run and finish, so a retry that fails
/// again under the same run number is news too. What has been seen is kept for the life of the
/// watch, not just the last look's, since a tray restarting answers with nothing until it has
/// polled, and every failure it then lists again would otherwise read as new.
/// </para>
/// <para>
/// A failure that finished before the watch began is not news, wherever it turns up. The tray this
/// server started itself, and a tray just restarted, has polled nothing, and its first poll lists
/// every failure the account has, which are not news to anyone: told them, a session started on a
/// red account heard of every one of them a minute in. Whether a connection had been polled did not
/// settle it. A first poll is spread over several cycles where the request quota puts groups off,
/// and a group whose first fetch failed comes a retry later, so once any group of a large account
/// had landed, the red pipelines of every later one were announced as failing just now. Its finish
/// is what says when a failure happened, and a pipeline quiet for so long that the tray polls it
/// rarely, whose first run in weeks fails, is still news when it is first seen.
/// </para>
/// <para>
/// A failure with no finish, which a service may report, falls back to its connection: news only
/// once the connection had been polled by the look before. Known by the connection's id, which the
/// build's key begins with, rather than by its name: nothing makes two connections' names differ,
/// and a second one named as the first had its whole first poll taken for news.
/// </para>
/// </summary>
sealed class FailureWatch(Func<DateTimeOffset>? clock = null)
{
    /// <summary>
    /// How long before the watch began a failure may have finished and still be news. A finish is
    /// the CI service's clock and the start is this machine's, and the tray learns of a failure only
    /// at its next poll of that pipeline: a run that failed a moment before the session started,
    /// polled a moment after, is news to it. Hours and days old is what the rule is for.
    /// </summary>
    public static TimeSpan Allowance { get; } = TimeSpan.FromMinutes(5);

    HashSet<(string Key, string Run, DateTimeOffset? Finished)> seen = [];
    HashSet<string> polled = [];
    DateTimeOffset? began;

    /// <param name="failing">The failing builds now, as list_failing has them.</param>
    /// <param name="connections">Every connection, of which those polled at least once are kept.</param>
    public List<BuildDto> Next(List<BuildDto> failing, List<ConnectionDto> connections)
    {
        List<BuildDto> news = [];
        if (began is { } since)
        {
            news = failing
                .Where(_ => !seen.Contains(Identity(_)) &&
                            IsNews(_, since - Allowance))
                .ToList();
        }
        else
        {
            // The first look says what was failing when the watch began, which is nobody's news.
            began = clock?.Invoke() ?? DateTimeOffset.UtcNow;
        }

        seen.UnionWith(failing.Select(Identity));
        polled = connections
            .Where(_ => _.LastPolled is not null)
            .Select(_ => _.Id)
            .ToHashSet(StringComparer.Ordinal);
        return news;
    }

    bool IsNews(BuildDto build, DateTimeOffset cutoff)
    {
        if (build.Finished is { } finished)
        {
            return finished >= cutoff;
        }

        return polled.Contains(ConnectionId(build.Key));
    }

    /// <summary>
    /// The connection a build key names, as <see cref="Build.Key"/> leads with it.
    /// </summary>
    static string ConnectionId(string key)
    {
        var slash = key.IndexOf('/');
        if (slash < 0)
        {
            return key;
        }

        return key[..slash];
    }

    static (string Key, string Run, DateTimeOffset? Finished) Identity(BuildDto build) =>
        (build.Key, build.Run, build.Finished);
}
