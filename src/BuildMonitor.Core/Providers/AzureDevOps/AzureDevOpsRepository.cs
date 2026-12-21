class AzureDevOpsRepository
{
    public string? Id { get; set; }
    public string? Type { get; set; }
    public string? Name { get; set; }

    // Only on a pull request's repository: a build's names none.
    public AzureDevOpsProject? Project { get; set; }

    // Only on a project's listing of its Azure Repos repositories, as the ref: refs/heads/main. None
    // for a repository with nothing pushed to it yet.
    public string? DefaultBranch { get; set; }
}