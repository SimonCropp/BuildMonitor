class OctopusPage<T>
{
    public required List<T> Items { get; init; }
    // Across every page: a server may hand back fewer than were asked for on a page that is not the last.
    public int? TotalResults { get; init; }
}
