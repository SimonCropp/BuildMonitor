// Every check run and commit status on a commit, summed up by GitHub.
class GitHubGraphRollup
{
    // SUCCESS, FAILURE, ERROR, PENDING or EXPECTED.
    public string State { get; init; } = "";
}
