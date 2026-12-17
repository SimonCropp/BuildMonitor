class GitHubGraphError
{
    public string Message { get; init; } = "";
    // RATE_LIMITED when the GraphQL budget is spent, which comes as a 200 like any other error.
    public string? Type { get; init; }
}
