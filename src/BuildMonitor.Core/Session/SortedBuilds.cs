/// <summary>
/// What <see cref="RowProjection.Pipelines"/> last returned, its builds in that order, and the
/// parts of the state it read, which it hands back while a state holds the same instances of them.
/// See <see cref="RowProjection"/> for why.
/// <para>
/// Keyed on the settings a sort reads rather than the settings whole, and on the connections as the
/// settings name them rather than <see cref="SessionState.Connections"/>: a poll that found nothing
/// new still replaces that array to move when its connection was last polled, and each progress
/// report and health change does the same, as a window settling or a group toggled replaces the
/// settings. Each of those sorted every build again for a screen whose order could not have moved.
/// </para>
/// </summary>
/// <param name="Withheld">The runs a deferral took out of <paramref name="Pipelines"/>, and the
/// other branches of a pipeline it took out whole.</param>
sealed record SortedBuilds(
    ImmutableArray<Connection> Connections,
    ImmutableArray<Filter> Filters,
    bool ShowOtherBranches,
    ImmutableArray<Deferral> Deferrals,
    ImmutableArray<Build> Builds,
    ImmutableDictionary<string, BranchVerdict> Verdicts,
    ImmutableArray<PipelineBuilds> Pipelines,
    ImmutableArray<Build> Sorted,
    ImmutableArray<Build> Withheld)
{
    public static SortedBuilds Of(SessionState state, ImmutableArray<PipelineBuilds> pipelines, ImmutableArray<Build> sorted, ImmutableArray<Build> withheld) =>
        new(state.Settings.Connections, state.Settings.Filters, state.Settings.ShowOtherBranches, state.Settings.Deferrals, state.Builds, state.Verdicts, pipelines, sorted, withheld);

    public bool IsFor(SessionState state) =>
        Connections == state.Settings.Connections &&
        Filters == state.Settings.Filters &&
        ShowOtherBranches == state.Settings.ShowOtherBranches &&
        Deferrals == state.Settings.Deferrals &&
        Builds == state.Builds &&
        ReferenceEquals(Verdicts, state.Verdicts);
}
