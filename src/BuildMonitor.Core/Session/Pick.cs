/// <summary>
/// Where a list's picking stands: the rows picked out together, the row a range starts from, and
/// the selected row, which <see cref="RowPicks"/> moves as a click or a key does.
/// </summary>
/// <param name="Marked">The keys of the rows picked, or empty unless two or more are.</param>
/// <param name="Anchor">The key of the row a range starts from, or null for the selected row.</param>
/// <param name="Selected">The selected row, by index.</param>
readonly record struct Pick(ImmutableHashSet<string> Marked, string? Anchor, int Selected);
