class AzureDevOpsRepository
{
    public string? Id { get; set; }
    public string? Type { get; set; }
    public string? Name { get; set; }

    // Only on a pull request's repository: a build's names none.
    public AzureDevOpsProject? Project { get; set; }
}