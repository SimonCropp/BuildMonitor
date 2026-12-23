/// <summary>
/// One thing someone said on a pull request.
/// </summary>
/// <param name="Author">Who said it, or null where the host does not say, as for a deleted
/// account.</param>
/// <param name="Text">What they wrote, in the host's markdown.</param>
/// <param name="Verdict">What the review this is the summary of decided:
/// <see cref="PullRequestReview.Approved"/> or <see cref="PullRequestReview.ChangesRequested"/>, and
/// <see cref="PullRequestReview.None"/> for a comment, or a review that decided nothing or was
/// dismissed.</param>
/// <param name="Hidden">Whether someone hid it on the page, as outdated, resolved, spam or off
/// topic.</param>
record PullRequestComment(
    string? Author,
    DateTimeOffset Created,
    string Text,
    PullRequestReview Verdict = PullRequestReview.None,
    bool Hidden = false);
