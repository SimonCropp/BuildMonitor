/// <summary>
/// The open pull requests of other people in the repositories the builds list watches, as each
/// provider that lists them asks its service, on the slower cadence they share.
/// <para>
/// Listed at most every <see cref="Interval"/>, and the last listing handed back between: they ask
/// a request a repository or a project, which every poll of the user's own, a minute apart while
/// the window is open, would have spent on what nobody is waiting on. A listing that fails is
/// logged and the last one kept, for another interval: thrown, it would fail the poll of the
/// user's own, which had answered.
/// </para>
/// </summary>
static class OtherPullRequests
{
    public static TimeSpan Interval { get; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Where the last listing is kept in <see cref="ProviderMemory"/>. Removed by a refresh, so one
    /// asked for lists them again.
    /// </summary>
    public const string MemoryKey = "other-pull-requests";

    /// <summary>
    /// The others of <see cref="ProviderContext.WatchedRepos"/>, from <paramref name="fetch"/> once
    /// the last listing no longer holds. None, and nothing kept, while no repository is watched,
    /// which is also how the option being off reaches a provider.
    /// </summary>
    public static async Task<IReadOnlyList<PullRequest>> Of(ProviderContext context, Func<ImmutableArray<WatchedRepo>, Task<IReadOnlyList<PullRequest>>> fetch, DateTimeOffset now, Cancel cancel)
    {
        var repos = context.WatchedRepos;
        if (repos.IsDefaultOrEmpty)
        {
            context.Memory.Remove(MemoryKey);
            return [];
        }

        context.Memory.TryGet<OtherPullRequestsListed>(MemoryKey, out var known);
        if (known is not null &&
            known.Holds(repos, now))
        {
            return known.PullRequests;
        }

        IReadOnlyList<PullRequest> listed;
        try
        {
            listed = await fetch(repos);
        }
        catch (Exception exception) when (!cancel.IsCancellationRequested)
        {
            Log.Warning(exception, "Listing others' pull requests on {Connection} failed", context.Connection.Name);
            listed = known?.PullRequests ?? [];
        }

        context.Memory.Set(MemoryKey, new OtherPullRequestsListed(now, repos, listed));
        return listed;
    }

    /// <summary>
    /// The user's own, then the others that are not one of them. A pull request the user was
    /// asked to review is in a watched repository too, and listed twice it would show twice, the
    /// second time as nobody's business.
    /// </summary>
    public static IReadOnlyList<PullRequest> Beside(IReadOnlyList<PullRequest> own, IReadOnlyList<PullRequest> others)
    {
        if (others.Count == 0)
        {
            return own;
        }

        var listed = own
            .Select(_ => _.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. own, .. others.Where(_ => listed.Add(_.Url))];
    }
}
