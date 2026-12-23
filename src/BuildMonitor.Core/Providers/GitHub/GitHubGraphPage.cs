/// <summary>
/// One page of a list, beside how long the whole list is.
/// </summary>
class GitHubGraphPage<T>
    where T : class
{
    public int TotalCount { get; init; }

    // One the token may not see is a null beside an error.
    public List<T?> Nodes { get; init; } = [];

    public IEnumerable<T> Found => Nodes.OfType<T>();

    /// <summary>
    /// How many the list has that the page did not bring.
    /// </summary>
    public int Missing => Math.Max(0, TotalCount - Found.Count());
}
