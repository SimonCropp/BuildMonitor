class GitLabMergeRequest
{
    // opened, closed, locked or merged.
    public string? State { get; init; }
    public string? SourceBranch { get; init; }
    // A fork's, for a merge request from one.
    public long? SourceProjectId { get; init; }
}
