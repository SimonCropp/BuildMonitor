/// <summary>
/// What list_code_scanning_alerts returns: the alerts, and what may be missing from them, which is
/// said for the reason <see cref="PullRequestListDto"/> says it. An assistant that took an empty
/// list to mean the code was clean would report as much of repositories nobody had asked about.
/// </summary>
record CodeAlertListDto(
    // Whether the tray polls alerts at all, which the user can turn off in its options. False, the
    // list is empty for that reason alone.
    bool Watching,
    // The most severe first, and within a severity the newest.
    List<CodeAlertDto> Alerts,
    // How many more there are than the list holds. Absent when it holds them all.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? LeftOut = null,
    // A connection that has not answered yet, or whose last poll failed, and why. What it found
    // before a failure is still listed. Absent when every connection answered.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    List<string>? Problems = null);
