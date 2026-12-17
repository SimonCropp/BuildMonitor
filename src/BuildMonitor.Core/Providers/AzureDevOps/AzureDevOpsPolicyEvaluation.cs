class AzureDevOpsPolicyEvaluation
{
    // queued, running, approved, rejected, notApplicable or broken.
    public string? Status { get; set; }

    public AzureDevOpsPolicyConfiguration? Configuration { get; set; }
}
