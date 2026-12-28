/// <summary>
/// https://docs.github.com/en/rest/code-scanning/code-scanning
/// </summary>
class GitHubAlert
{
    public int Number { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public string HtmlUrl { get; set; } = "";
    public GitHubAlertRule? Rule { get; set; }
    public GitHubAlertTool? Tool { get; set; }
    // As of the default branch, when the request names no other.
    public GitHubAlertInstance? MostRecentInstance { get; set; }
    // Only in an organization's listing: a repository's own leaves it out.
    public GitHubRepository? Repository { get; set; }
}
