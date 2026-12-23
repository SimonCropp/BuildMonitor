/// <summary>
/// One thing someone said on a pull request.
/// </summary>
record PullRequestCommentDto(
    string? Author,
    DateTimeOffset Created,
    string Text,
    // Approved or ChangesRequested, on the summary of a review that decided so. Absent otherwise.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Verdict = null,
    // How many characters were cut from the end of Text. Absent when it is whole.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? CharactersCut = null);
