/// <summary>
/// One monitored pipeline, including one that has produced no build inside the history window
/// and so has no row. <see cref="Runs"/> is how many of its runs the tray holds, and a zero is
/// the thing a list of builds cannot say: watched, but quiet.
/// </summary>
record PipelineDto(
    string Key,
    string Connection,
    string Name,
    string Repo,
    string? Group,
    string Url,
    int Runs,
    // As on a build: where this pipeline's repository is checked out, or absent.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Directory = null);
