/// <summary>
/// One conversation on a pull request, as <see cref="PullRequestThread"/> holds it.
/// </summary>
record PullRequestThreadDto(
    // Oldest first.
    List<PullRequestCommentDto> Comments,
    // From the root of the repository. Absent on one about the pull request as a whole.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? File = null,
    // Absent on one about a whole file.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? Line = null,
    // True where Line numbers the file as it was before the change, as for a line the change
    // removes. Absent otherwise.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? OnBase = null,
    // True where the code under it has changed since, and Line is where it was then. Absent
    // otherwise, and on Azure DevOps, which does not say.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Outdated = null,
    // Whether someone marked it done. Absent where the host has no such mark for it.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? Resolved = null);
