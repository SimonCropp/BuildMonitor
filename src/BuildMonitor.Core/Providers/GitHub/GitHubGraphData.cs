// The two searches of one request, by their aliases.
class GitHubGraphData
{
    public GitHubGraphSearch? Review { get; init; }
    public GitHubGraphSearch? Authored { get; init; }
}
