/// <summary>
/// Why a pull request is the user's business. Never both: a host does not ask the author to review
/// their own.
/// </summary>
enum PullRequestRole
{
    // Someone asked the user to review it.
    Review,
    // The user opened it.
    Authored
}
