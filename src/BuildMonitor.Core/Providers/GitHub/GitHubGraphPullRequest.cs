class GitHubGraphPullRequest
{
    public long Number { get; init; }
    public string Title { get; init; } = "";
    // Empty on a search result that is not a pull request, which the fragment leaves as {}.
    public string Url { get; init; } = "";
    public bool IsDraft { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
    // APPROVED, CHANGES_REQUESTED or REVIEW_REQUIRED; null where the repository requires no review.
    public string? ReviewDecision { get; init; }
    // MERGEABLE, CONFLICTING, or UNKNOWN while GitHub is still working it out.
    public string? Mergeable { get; init; }
    public string HeadRefName { get; init; } = "";
    public string BaseRefName { get; init; } = "";
    // Null for a deleted account.
    public GitHubGraphActor? Author { get; init; }
    public GitHubGraphRepository? Repository { get; init; }
    // Null once the fork the head branch was in is deleted.
    public GitHubGraphRepository? HeadRepository { get; init; }
    public GitHubGraphCommits? Commits { get; init; }
    public GitHubGraphComments? Comments { get; init; }
    public GitHubGraphReviews? Reviews { get; init; }
}
