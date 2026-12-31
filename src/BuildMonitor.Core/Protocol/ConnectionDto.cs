/// <param name="BlockedBy">The organizations that have not granted the sign in access, or null where
/// none is known to be.</param>
record ConnectionDto(
    string Id,
    string Name,
    string Provider,
    string Health,
    string? Error,
    DateTimeOffset? LastPolled,
    int Pipelines,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? BlockedBy = null);
