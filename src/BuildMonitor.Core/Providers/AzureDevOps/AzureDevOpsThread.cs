/// <summary>
/// One thread of a pull request: a conversation, or one of the entries Azure DevOps writes itself
/// for a push, a vote or a change of reviewers, which its CodeReviewThreadType property names.
/// </summary>
class AzureDevOpsThread
{
    public DateTimeOffset? PublishedDate { get; set; }
    public DateTimeOffset? LastUpdatedDate { get; set; }

    [JsonConverter(typeof(AzureDevOpsPropertiesConverter))]
    public Dictionary<string, string?>? Properties { get; set; }

    public List<AzureDevOpsComment> Comments { get; set; } = [];

    public string? Property(string name) =>
        Properties?.GetValueOrDefault(name);
}
