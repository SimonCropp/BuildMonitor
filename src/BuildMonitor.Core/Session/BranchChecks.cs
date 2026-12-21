/// <summary>
/// The pull requests with the tray's own builds of each one's head commit folded into its checks.
/// A host reports on a pull request only what it was told to: Azure DevOps names the build
/// validations and status policies of the branch it targets, so a team that builds every push
/// instead had every pull request grey, however red its branch was on the builds list.
/// <para>
/// Only for a pull request whose provider says its <see cref="PullRequest.HeadCommit"/>: GitHub's
/// rollup counts every check and status on that commit already. By the commit, on the pull
/// request's branch, rather than by the branch alone, so a failure from before the last push does
/// not paint it red while that push builds. Each pipeline counts by its newest run of the commit,
/// so a failure run again and passed counts as the pass, as the builds list judges a branch by its
/// newest run. A pipeline the filters leave out counts for nothing here either.
/// </para>
/// <para>
/// Handed back while the state holds the same instances of what it read, and as the same array as
/// last time where nothing folded in changed: a poll replaces the builds every few seconds, and
/// the pull request rows are projected again only when one of their checks moved.
/// </para>
/// </summary>
static class BranchChecks
{
    static FoldedChecks? last;

    public static ImmutableArray<PullRequest> Of(SessionState state)
    {
        if (last is { } previous &&
            previous.IsFor(state))
        {
            return previous.PullRequests;
        }

        var folded = Fold(state);
        if (last is { } before &&
            folded.SequenceEqual(before.PullRequests))
        {
            folded = before.PullRequests;
        }

        last = new(state.Builds, state.PullRequests, state.Settings, folded);
        return folded;
    }

    static ImmutableArray<PullRequest> Fold(SessionState state)
    {
        var heads = state.PullRequests
            .Select(_ => _.HeadCommit)
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (heads.Count == 0)
        {
            return state.PullRequests;
        }

        var statuses = Statuses(state, heads);
        if (statuses.Count == 0)
        {
            return state.PullRequests;
        }

        var changed = false;
        var builder = ImmutableArray.CreateBuilder<PullRequest>(state.PullRequests.Length);
        foreach (var pullRequest in state.PullRequests)
        {
            if (pullRequest.HeadCommit is not { } head ||
                !statuses.TryGetValue(Key(head, pullRequest.HeadBranch), out var built))
            {
                builder.Add(pullRequest);
                continue;
            }

            var checks = Combine(pullRequest.Checks, built);
            if (checks == pullRequest.Checks)
            {
                builder.Add(pullRequest);
                continue;
            }

            changed = true;
            builder.Add(pullRequest with
            {
                Checks = checks
            });
        }

        if (!changed)
        {
            return state.PullRequests;
        }

        return builder.MoveToImmutable();
    }

    /// <summary>
    /// The status of each pipeline's newest run of each head commit, by commit and branch. Only
    /// the builds of a head commit are looked at, which of a large account's history is a handful.
    /// </summary>
    static Dictionary<(string Commit, string Branch), List<BuildStatus>> Statuses(SessionState state, HashSet<string> heads)
    {
        var newest = new Dictionary<(string Commit, string Branch, string Pipeline), Build>();
        foreach (var build in Filters.Apply(state.Settings.Filters, state.Builds))
        {
            if (build is not {CommitSha: { } commit, Branch: { } branch} ||
                !heads.Contains(commit))
            {
                continue;
            }

            var (keyCommit, keyBranch) = Key(commit, branch);
            var key = (keyCommit, keyBranch, build.PipelineKey);
            if (!newest.TryGetValue(key, out var known) ||
                When(build) > When(known))
            {
                newest[key] = build;
            }
        }

        var statuses = new Dictionary<(string Commit, string Branch), List<BuildStatus>>();
        foreach (var ((commit, branch, _), build) in newest)
        {
            if (!statuses.TryGetValue((commit, branch), out var list))
            {
                list = [];
                statuses[(commit, branch)] = list;
            }

            list.Add(build.Status);
        }

        return statuses;
    }

    /// <summary>
    /// A commit and a branch as one key, ignoring case: a host may give a commit in either, and
    /// Azure DevOps names branches without regard to it.
    /// </summary>
    static (string Commit, string Branch) Key(string commit, string branch) =>
        (commit.ToUpperInvariant(), branch.ToUpperInvariant());

    static DateTimeOffset When(Build build) =>
        build.Ordering ?? DateTimeOffset.MinValue;

    /// <summary>
    /// The host's checks and the builds' together, as a rollup of several checks reads: any failed
    /// is failing, then any still to finish is running, then any passed is passing. A cancelled run
    /// says nothing of the code, and leaves the host's word standing.
    /// </summary>
    public static PullRequestChecks Combine(PullRequestChecks checks, IReadOnlyCollection<BuildStatus> statuses)
    {
        if (checks == PullRequestChecks.Failing ||
            statuses.Contains(BuildStatus.Failed))
        {
            return PullRequestChecks.Failing;
        }

        if (checks == PullRequestChecks.Pending ||
            statuses.Any(_ => _ is BuildStatus.Queued or BuildStatus.Running))
        {
            return PullRequestChecks.Pending;
        }

        if (checks == PullRequestChecks.Passing ||
            statuses.Contains(BuildStatus.Succeeded))
        {
            return PullRequestChecks.Passing;
        }

        return checks;
    }
}
