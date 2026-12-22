/// <summary>
/// The answer to the lookup of others' pull requests by node id, for their last comment and review.
/// One gone since its listing is a null beside an error naming it, and the rest still arrive.
/// </summary>
class GitHubGraphNodesResponse
{
    public GitHubGraphNodes? Data { get; init; }
    public List<GitHubGraphError>? Errors { get; init; }
}
