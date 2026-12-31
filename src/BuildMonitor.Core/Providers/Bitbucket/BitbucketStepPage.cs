class BitbucketStepPage
{
    public required List<BitbucketStep> Values { get; init; }
    [Uri]
    public string? Next { get; init; }
}