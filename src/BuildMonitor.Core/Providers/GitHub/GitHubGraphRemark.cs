/// <summary>
/// A comment in the conversation or on a line, or a review's summary, which GitHub gives the same
/// fields but for its date.
/// </summary>
class GitHubGraphRemark
{
    // Null for a deleted account.
    public GitHubGraphActor? Author { get; init; }

    // A comment's date. A review has SubmittedAt instead.
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? SubmittedAt { get; init; }

    // A review's is its verdict: APPROVED, CHANGES_REQUESTED, COMMENTED or DISMISSED. A line
    // comment's is SUBMITTED, or PENDING while it is in a review its author has not sent.
    public string? State { get; init; }

    // Empty on a review submitted with nothing but its line comments.
    public string Body { get; init; } = "";
    public bool IsMinimized { get; init; }
}
