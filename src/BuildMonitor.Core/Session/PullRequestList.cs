/// <summary>
/// Which pull requests are shown, and in what order: the one rule every reader of
/// <see cref="SessionState.PullRequests"/> goes through, as <see cref="RowProjection"/> is for the
/// builds.
/// </summary>
static class PullRequestList
{
    /// <summary>
    /// The pull requests the filters and the deferrals leave, those waiting on the user's review
    /// first, then their own, of which those waiting on them come first, sent back by a reviewer,
    /// failing their checks or in conflict. Within each, by <see cref="Settings.PullRequestOrder"/>:
    /// by <see cref="PullRequestOrder.Created"/>, the review requests waiting longest first, since
    /// they have waited on the user longest, and their own most recently touched first; by
    /// <see cref="PullRequestOrder.Modified"/>, the most recently pushed to, commented on or
    /// reviewed first in both. Empty while the option is off, so nothing polled before it was
    /// turned off is served after. Each with the tray's own builds of its head commit counted in its
    /// checks, by <see cref="BranchChecks"/>, so one failing its branch's build is waiting on its
    /// author as one failing a check its host reports is.
    /// </summary>
    public static ImmutableArray<PullRequest> Shown(SessionState state)
    {
        if (!state.Settings.ShowPullRequests)
        {
            return [];
        }

        var filters = state.Settings.Filters;
        var deferrals = state.Settings.Deferrals;
        var shown = BranchChecks.Of(state)
            .Where(_ => !Filters.ExcludesRepo(filters, _.RepoName) &&
                        !Deferrals.HidesPullRequest(deferrals, _))
            .ToList();
        var reviews = shown.Where(_ => _.Role == PullRequestRole.Review);
        var authored = shown
            .Where(_ => _.Role == PullRequestRole.Authored)
            .OrderByDescending(WaitsOnAuthor);
        if (state.Settings.PullRequestOrder == PullRequestOrder.Modified)
        {
            return
            [
                .. reviews
                    .OrderByDescending(_ => _.Modified)
                    .ThenBy(_ => _.Url, StringComparer.Ordinal),
                .. authored
                    .ThenByDescending(_ => _.Modified)
                    .ThenBy(_ => _.Url, StringComparer.Ordinal)
            ];
        }

        return
        [
            .. reviews
                .OrderBy(_ => _.Created)
                .ThenBy(_ => _.Url, StringComparer.Ordinal),
            .. authored
                .ThenByDescending(_ => _.Updated)
                .ThenBy(_ => _.Url, StringComparer.Ordinal)
        ];
    }

    /// <summary>
    /// What a row's age counts from, which is what its section is ordered by: how long a review
    /// request has waited and how long since one of the user's own last moved, or under
    /// <see cref="PullRequestOrder.Modified"/>, how long since anything was pushed, said or
    /// reviewed.
    /// </summary>
    public static DateTimeOffset AgeFrom(Settings settings, PullRequest pullRequest)
    {
        if (settings.PullRequestOrder == PullRequestOrder.Modified)
        {
            return pullRequest.Modified;
        }

        if (pullRequest.Role == PullRequestRole.Review)
        {
            return pullRequest.Created;
        }

        return pullRequest.Updated;
    }

    /// <summary>
    /// Whether the author has something to do before anyone else does.
    /// </summary>
    public static bool WaitsOnAuthor(PullRequest pullRequest) =>
        pullRequest.Review == PullRequestReview.ChangesRequested ||
        pullRequest.Checks == PullRequestChecks.Failing ||
        pullRequest.Conflicts;

    /// <summary>
    /// Whether one of the user's own waits only on others: a review the repository requires is
    /// still to come, and nothing is the author's to do first. Not one approved, nor one needing no
    /// review, either of which the author can merge, and not a draft, which is theirs to finish:
    /// passing checks alone would have put those out of sight.
    /// </summary>
    public static bool WaitsOnReview(PullRequest pullRequest) =>
        pullRequest is {Role: PullRequestRole.Authored, Review: PullRequestReview.Required, Draft: false} &&
        !WaitsOnAuthor(pullRequest);

    public static PullRequestSection SectionOf(PullRequest pullRequest)
    {
        if (pullRequest.Role == PullRequestRole.Review)
        {
            return PullRequestSection.Review;
        }

        return WaitsOnReview(pullRequest) ? PullRequestSection.Waiting : PullRequestSection.Yours;
    }
}
