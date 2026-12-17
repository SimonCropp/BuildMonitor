/// <summary>
/// The body of a GraphQL request. Serialized rather than written by hand, since the query carries
/// quotes of its own.
/// </summary>
record GitHubGraphRequest(string Query);
