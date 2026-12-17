class GitHubGraphReview
{
    // Null on a review still pending, which only its author sees and which the query leaves out.
    public DateTimeOffset? SubmittedAt { get; init; }
}
