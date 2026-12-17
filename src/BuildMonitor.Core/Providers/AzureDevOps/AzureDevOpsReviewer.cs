class AzureDevOpsReviewer
{
    public string? Id { get; set; }

    // 10 approved, 5 approved with suggestions, 0 no vote, -5 waiting for author, -10 rejected.
    public int Vote { get; set; }

    public bool IsRequired { get; set; }
    public bool HasDeclined { get; set; }
}
