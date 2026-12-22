/// <summary>
/// What <see cref="DurationHistory"/> saves: the durations of each pipeline's recent passes, and
/// which runs they were, so a run seen again after a restart is not recorded twice. A file of the
/// durations alone, as written before the runs were kept, reads with no runs.
/// </summary>
record HistoryFile(
    Dictionary<string, List<double>>? Durations,
    Dictionary<string, List<string>>? Runs);
