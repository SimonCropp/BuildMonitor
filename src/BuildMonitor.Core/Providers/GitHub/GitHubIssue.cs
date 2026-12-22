// An issue search result, which for a pull request names its repository only by API address.
class GitHubIssue
{
    public long Number { get; init; }
    public string RepositoryUrl { get; init; } = "";
    // Moved by a push, a comment or a review, so a pull request not updated since it was last
    // asked for its branch need not be asked again.
    public DateTimeOffset? UpdatedAt { get; init; }
}
