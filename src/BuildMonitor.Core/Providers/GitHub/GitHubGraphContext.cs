/// <summary>
/// Apart from <see cref="GitHubContext"/>, whose snake case names the REST fields: GraphQL's are
/// camel case, and nameWithOwner read as name_with_owner matches nothing.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true, Converters = [typeof(PooledStringConverter)])]
[JsonSerializable(typeof(GitHubGraphRequest))]
[JsonSerializable(typeof(GitHubGraphResponse))]
[JsonSerializable(typeof(GitHubGraphRepositoriesResponse))]
[JsonSerializable(typeof(GitHubGraphNodesResponse))]
partial class GitHubGraphContext : JsonSerializerContext;
