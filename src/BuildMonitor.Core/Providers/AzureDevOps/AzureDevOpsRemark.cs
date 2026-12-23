/// <summary>
/// One comment of an <see cref="AzureDevOpsDiscussion"/>.
/// </summary>
class AzureDevOpsRemark
{
    public AzureDevOpsIdentity? Author { get; init; }

    // Absent on a comment since deleted.
    public string? Content { get; init; }
    public DateTimeOffset PublishedDate { get; init; }

    // text for a person's, system for one Azure DevOps wrote.
    public string? CommentType { get; init; }
    public bool IsDeleted { get; init; }
}
