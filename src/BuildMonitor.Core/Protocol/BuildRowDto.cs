/// <summary>
/// A build as list_builds gives it: what it is and how it stands. Its links, commit, author,
/// checkout and what can be done to it are in get_build, which takes <see cref="Key"/>. They made
/// up two thirds of each row, read for one build in hundreds.
/// </summary>
record BuildRowDto(
    string Key,
    string Connection,
    string Pipeline,
    string Repo,
    string? Branch,
    string Run,
    string Status,
    DateTimeOffset? Finished,
    string Timing,
    // As on BuildDto: true on a run on another branch than its pipeline's own, absent otherwise.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? OtherBranch = null,
    // As on BuildDto: when the user's deferral of this failure ends, on a deferred failure only.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? DeferredUntil = null);
