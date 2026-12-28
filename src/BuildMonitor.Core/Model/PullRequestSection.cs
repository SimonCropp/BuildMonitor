/// <summary>
/// Which section of the window's list a pull request is under. The user's own are split by whether
/// they wait on the user: one asked only to wait for a review has nothing to do, and thirty of those
/// buried the few that had been sent back, were failing, or could be merged.
/// </summary>
enum PullRequestSection
{
    // Someone asked the user to review it.
    Review,
    // The user's own, waiting on them: sent back, failing, in conflict, a draft, or ready to merge.
    Yours,
    // The user's own, waiting only on a review still to come.
    Waiting,
    // Someone else's, in a repository the builds list watches: under a header for each repository.
    Others,
    // Not a pull request at all but a code scanning alert, which waits on the user as one does.
    Alerts
}
