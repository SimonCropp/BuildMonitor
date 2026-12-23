/// <summary>
/// The answer to the request for one pull request's comments. One the token may not see, or that is
/// gone, is a null beside an error naming it.
/// </summary>
class GitHubGraphDiscussionResponse
{
    public GitHubGraphDiscussionData? Data { get; init; }
    public List<GitHubGraphError>? Errors { get; init; }
}
