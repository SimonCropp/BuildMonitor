/// <summary>
/// Why a pull request is shown. Never two: a host does not ask the author to review their own, and
/// one that is the user's to review or theirs is listed as that, not as someone else's.
/// </summary>
enum PullRequestRole
{
    // Someone asked the user to review it.
    Review,
    // The user opened it.
    Authored,
    // Someone else's, in a repository the builds list watches, that nobody asked the user to review.
    Other
}
