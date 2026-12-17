/// <summary>
/// Where a pull request's review stands, as the host decides it from the reviews given and the
/// repository's rules.
/// </summary>
enum PullRequestReview
{
    // The host says nothing: no review is required, or the host does not decide.
    None,
    // A review the repository requires has not been given.
    Required,
    Approved,
    ChangesRequested
}
