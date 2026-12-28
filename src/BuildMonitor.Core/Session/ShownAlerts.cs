/// <summary>
/// What <see cref="AlertList.Shown"/> last returned and what it read, which it hands back while a
/// state holds the same instances of them, for the reason <see cref="ShownPullRequests"/> is: a frame
/// asks several times over, and nothing it reads moves between frames.
/// </summary>
sealed record ShownAlerts(
    ImmutableArray<CodeAlert> CodeAlerts,
    ImmutableArray<Filter> Filters,
    ImmutableArray<CodeAlert> Shown)
{
    public bool IsFor(ImmutableArray<CodeAlert> alerts, ImmutableArray<Filter> filters) =>
        CodeAlerts == alerts &&
        Filters == filters;
}
