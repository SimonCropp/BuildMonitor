/// <summary>
/// Where in the change a thread is.
/// </summary>
class AzureDevOpsThreadContext
{
    // From the root of the repository, behind a slash.
    public string? FilePath { get; init; }

    // The line of the head, or, for a line the change removes, only LeftFileStart, the base's.
    public AzureDevOpsPosition? RightFileStart { get; init; }
    public AzureDevOpsPosition? LeftFileStart { get; init; }
}
