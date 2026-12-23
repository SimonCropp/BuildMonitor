/// <summary>
/// The three places GitHub keeps what is said on a pull request: the conversation on its page, the
/// summary each review was submitted with, and the threads on the lines of its diff.
/// </summary>
class GitHubGraphDiscussion
{
    public GitHubGraphPage<GitHubGraphRemark> Comments { get; init; } = new();
    public GitHubGraphPage<GitHubGraphRemark> Reviews { get; init; } = new();
    public GitHubGraphPage<GitHubGraphThread> ReviewThreads { get; init; } = new();
}
