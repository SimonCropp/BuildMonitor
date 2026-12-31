class BitbucketPage
{
    public required List<BitbucketRepository> Values { get; init; }
    [Uri]
    public string? Next { get; init; }
}