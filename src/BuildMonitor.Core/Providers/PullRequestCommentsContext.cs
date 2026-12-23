/// <summary>
/// The answers that carry what people wrote on a pull request. Apart from the providers' own
/// contexts for having no <see cref="PooledStringConverter"/>: a comment is read once, when it is
/// asked for, and pooled it would stay in the tray's memory long after it was answered with.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true)]
[JsonSerializable(typeof(GitHubGraphDiscussionResponse))]
[JsonSerializable(typeof(AzureDevOpsList<AzureDevOpsDiscussion>))]
partial class PullRequestCommentsContext : JsonSerializerContext;
