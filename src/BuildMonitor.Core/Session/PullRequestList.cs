/// <summary>
/// Which pull requests are shown, and in what order: the one rule every reader of
/// <see cref="SessionState.PullRequests"/> goes through, as <see cref="RowProjection"/> is for the
/// builds.
/// </summary>
static class PullRequestList
{
    static ShownPullRequests? lastShown;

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
    /// <para>
    /// Others' last, while <see cref="Settings.ShowOtherPullRequests"/> is on, by repository and
    /// within each the newest first, whatever the order: Azure DevOps lists them with no date but
    /// when each was opened, which is all they can be ordered by on both hosts alike.
    /// </para>
    /// </summary>
    public static ImmutableArray<PullRequest> Shown(SessionState state)
    {
        var settings = state.Settings;
        if (!settings.ShowPullRequests)
        {
            return [];
        }

        var pullRequests = BranchChecks.Of(state);
        if (lastShown is { } last &&
            last.IsFor(pullRequests, settings))
        {
            return last.Shown;
        }

        var shown = Order(pullRequests, settings);
        lastShown = new(pullRequests, settings.Filters, settings.Deferrals, settings.ShowOtherPullRequests, settings.PullRequestOrder, shown);
        return shown;
    }

    /// <summary>
    /// The pull request at an address, or null where none is held there or the filters leave it
    /// out. One the user deferred is found, as get_build finds a deferred build: put off is not
    /// hidden, and its address may be asked about by name. The address is a page's, which a person
    /// may give in another case or with a slash after it.
    /// </summary>
    public static PullRequest? Find(SessionState state, string? url)
    {
        var settings = state.Settings;
        if (!settings.ShowPullRequests ||
            string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        var address = url.Trim().TrimEnd('/');
        return state.PullRequests.FirstOrDefault(_ =>
            string.Equals(_.Url, address, StringComparison.OrdinalIgnoreCase) &&
            (settings.ShowOtherPullRequests || _.Role != PullRequestRole.Other) &&
            !Filters.ExcludesRepo(settings.Filters, _.RepoName));
    }

    static ImmutableArray<PullRequest> Order(ImmutableArray<PullRequest> pullRequests, Settings settings)
    {
        // Boxed once rather than for each pull request, and not asked at all with no filter set.
        IEnumerable<Filter>? filters = null;
        if (!settings.Filters.IsEmpty)
        {
            filters = settings.Filters;
        }

        var deferrals = settings.Deferrals;
        var showOthers = settings.ShowOtherPullRequests;
        var shown = pullRequests
            .Where(_ => (filters is null || !Filters.ExcludesRepo(filters, _.RepoName)) &&
                        !Deferrals.HidesPullRequest(deferrals, _) &&
                        (showOthers || _.Role != PullRequestRole.Other))
            .ToList();
        var reviews = shown.Where(_ => _.Role == PullRequestRole.Review);
        var authored = shown
            .Where(_ => _.Role == PullRequestRole.Authored)
            .OrderByDescending(WaitsOnAuthor);
        var others = shown
            .Where(_ => _.Role == PullRequestRole.Other)
            .OrderBy(_ => _.RepoName, StringComparer.OrdinalIgnoreCase)
            .ThenByDescending(_ => _.Created)
            .ThenBy(_ => _.Url, StringComparer.Ordinal);
        if (settings.PullRequestOrder == PullRequestOrder.Modified)
        {
            return
            [
                .. reviews
                    .OrderByDescending(_ => _.Modified)
                    .ThenBy(_ => _.Url, StringComparer.Ordinal),
                .. authored
                    .ThenByDescending(_ => _.Modified)
                    .ThenBy(_ => _.Url, StringComparer.Ordinal),
                .. others
            ];
        }

        return
        [
            .. reviews
                .OrderBy(_ => _.Created)
                .ThenBy(_ => _.Url, StringComparer.Ordinal),
            .. authored
                .ThenByDescending(_ => _.Updated)
                .ThenBy(_ => _.Url, StringComparer.Ordinal),
            .. others
        ];
    }

    /// <summary>
    /// The repositories of a connection's builds that the filters leave, for
    /// <see cref="ProviderContext.WatchedRepos"/>: each once, in one order, so a listing of the same
    /// ones holds. None while the option, or the pull requests as a whole, are off.
    /// <para>
    /// Not one whose every build is <see cref="Build.OwnPullRequestsOnly"/>: the user contributes
    /// to it rather than watches it, and a pull request of theirs to a busy project would bring
    /// that project's own in with it.
    /// </para>
    /// </summary>
    public static ImmutableArray<WatchedRepo> Watched(SessionState state, string connectionId)
    {
        if (!state.Settings.ShowPullRequests ||
            !state.Settings.ShowOtherPullRequests)
        {
            return [];
        }

        return
        [
            .. Filters.Apply(state.Settings.Filters, state.Builds.Where(_ => _.ConnectionId == connectionId))
                .Where(_ => _ is {RepoUrl.Length: > 0, OwnPullRequestsOnly: false})
                .Select(_ => new WatchedRepo(_.RepoName, _.RepoUrl!, _.Project))
                .DistinctBy(_ => _.Url, StringComparer.OrdinalIgnoreCase)
                .OrderBy(_ => _.Url, StringComparer.OrdinalIgnoreCase)
        ];
    }

    /// <summary>
    /// What a row's age counts from, which is what its section is ordered by: how long a review
    /// request has waited and how long since one of the user's own last moved, or under
    /// <see cref="PullRequestOrder.Modified"/>, how long since anything was pushed, said or
    /// reviewed. Someone else's from when it was opened, whatever the order, as they are ordered.
    /// </summary>
    public static DateTimeOffset AgeFrom(Settings settings, PullRequest pullRequest)
    {
        if (pullRequest.Role == PullRequestRole.Other)
        {
            return pullRequest.Created;
        }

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

    /// <summary>
    /// Whether the user has something to do on it: review it, or move one of their own. What the
    /// tab lights up for. Not someone else's, failing or not, which is its author's to move.
    /// </summary>
    public static bool WaitsOnUser(PullRequest pullRequest) =>
        pullRequest.Role == PullRequestRole.Review ||
        (pullRequest.Role == PullRequestRole.Authored && WaitsOnAuthor(pullRequest));

    public static PullRequestSection SectionOf(PullRequest pullRequest)
    {
        if (pullRequest.Role == PullRequestRole.Review)
        {
            return PullRequestSection.Review;
        }

        if (pullRequest.Role == PullRequestRole.Other)
        {
            return PullRequestSection.Others;
        }

        if (WaitsOnReview(pullRequest))
        {
            return PullRequestSection.Waiting;
        }

        return PullRequestSection.Yours;
    }
}
