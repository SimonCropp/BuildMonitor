/// <summary>
/// What the pull requests are ordered by within each section, and what each row's age counts from.
/// </summary>
enum PullRequestOrder
{
    /// <summary>
    /// When each was opened, the review requests waiting longest first, and the user's own by when
    /// GitHub last saw anything change on them, most recent first.
    /// </summary>
    Created,

    /// <summary>
    /// When each last got a commit, a comment or a review, most recent first in every section, so
    /// a pull request someone has just pushed to or answered rises to the top of its section.
    /// </summary>
    Modified
}
