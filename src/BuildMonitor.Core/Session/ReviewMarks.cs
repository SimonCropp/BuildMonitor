/// <summary>
/// The mark leading a pull request's second cell: where its review stands, or what stops it being
/// merged, whichever matters most. One mark rather than a column for each, because a row has room
/// for one, and the most pressing of them is the one a glance at the list is for: changes asked
/// for, then a conflict, then an approval, then a review still to give, then a draft.
/// </summary>
static class ReviewMarks
{
    const string changes = "review-changes";
    const string conflict = "review-conflict";
    const string approved = "review-approved";
    const string required = "review-required";
    const string draft = "review-draft";

    /// <summary>
    /// Every name <see cref="Of"/> can return. A head hands its pictures over once, before the first
    /// frame, rather than as a row asks for one.
    /// </summary>
    public static readonly string[] All = [changes, conflict, approved, required, draft];

    /// <summary>
    /// The mark for the pull request, or empty for one with nothing to mark: no review asked for,
    /// none given, and nothing in the way.
    /// </summary>
    public static string Of(PullRequest pullRequest)
    {
        if (pullRequest.Review == PullRequestReview.ChangesRequested)
        {
            return changes;
        }

        if (pullRequest.Conflicts)
        {
            return conflict;
        }

        if (pullRequest.Review == PullRequestReview.Approved)
        {
            return approved;
        }

        if (pullRequest.Review == PullRequestReview.Required)
        {
            return required;
        }

        if (pullRequest.Draft)
        {
            return draft;
        }

        return "";
    }

    /// <summary>
    /// The mark as a word, for the text renderer, which cannot draw it, and for the hover over it.
    /// </summary>
    public static string Word(string mark) =>
        mark switch
        {
            changes => "changes",
            conflict => "conflict",
            approved => "approved",
            required => "review",
            draft => "draft",
            _ => ""
        };

    /// <summary>
    /// What the mark means, said in full, for its hover.
    /// </summary>
    public static string Tooltip(string mark) =>
        mark switch
        {
            changes => "Changes requested",
            conflict => "Conflicts with its base branch",
            approved => "Approved",
            required => "Review required",
            draft => "Draft",
            _ => ""
        };
}
