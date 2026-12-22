/// <summary>
/// The pipeline of bitbucket-pipelines.yml a run ran: a custom pipeline by its name, or the
/// branches, tags or pull request pattern that matched. Without it a retry ran whatever the target
/// alone picks, which for a custom pipeline or one started by hand was another pipeline.
/// </summary>
class BitbucketSelector
{
    public string? Type { get; set; }
    public string? Pattern { get; set; }
}
