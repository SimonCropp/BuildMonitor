/// <summary>
/// A GraphQL answer. GraphQL reports failures as a 200 carrying errors, which the HTTP layer cannot
/// see, so the caller has to look. It can carry both: a pull request in an organization that keeps
/// the token out comes back as a null node and an error naming it, beside every other one.
/// </summary>
class GitHubGraphResponse
{
    public GitHubGraphData? Data { get; init; }
    public List<GitHubGraphError>? Errors { get; init; }
}
