class AzureDevOpsPullRequest
{
    public long PullRequestId { get; set; }

    // active, abandoned or completed, which is merged.
    public string? Status { get; init; }

    public string? Title { get; set; }
    public bool IsDraft { get; set; }

    // conflicts, succeeded, queued, notSet, rejectedByPolicy or failure.
    public string? MergeStatus { get; set; }

    public string? SourceRefName { get; set; }
    public string? TargetRefName { get; set; }
    public DateTimeOffset CreationDate { get; set; }
    public AzureDevOpsIdentity? CreatedBy { get; set; }
    public AzureDevOpsRepository? Repository { get; set; }
    public List<AzureDevOpsReviewer> Reviewers { get; set; } = [];
    public AzureDevOpsForkSource? ForkSource { get; set; }

    // The head of the source branch when the pull request was last merged, which it is again
    // after every push.
    public AzureDevOpsCommitRef? LastMergeSourceCommit { get; set; }
}
