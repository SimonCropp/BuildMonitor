/// <summary>
/// One thread of a pull request with what was said in it. Apart from <see cref="AzureDevOpsThread"/>,
/// which the poller reads the same threads as for their dates alone: with the text in it, every poll
/// would read and hold every comment of every pull request listed.
/// </summary>
class AzureDevOpsDiscussion
{
    // active, pending, fixed, wontFix, closed, byDesign or unknown. Absent on the threads Azure
    // DevOps writes itself.
    public string? Status { get; init; }
    public bool IsDeleted { get; init; }

    // Null for a thread on the pull request as a whole.
    public AzureDevOpsThreadContext? ThreadContext { get; init; }
    public List<AzureDevOpsRemark> Comments { get; init; } = [];
}
