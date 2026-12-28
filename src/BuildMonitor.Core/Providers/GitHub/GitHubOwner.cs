class GitHubOwner
{
    public string Login { get; set; } = "";
    // Organization or User. Only an organization lists the alerts of all its repositories at once.
    public string Type { get; set; } = "";
}
