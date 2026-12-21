/// <summary>
/// The answer to the query of each watched repository's open pull requests, keyed by the alias
/// each repository was asked under. A repository the token may not see, or that is gone, is a
/// null beside an error naming it, as a pull request the searches may not see is.
/// </summary>
class GitHubGraphRepositoriesResponse
{
    public Dictionary<string, GitHubGraphRepositoryPullRequests?>? Data { get; init; }
    public List<GitHubGraphError>? Errors { get; init; }
}
