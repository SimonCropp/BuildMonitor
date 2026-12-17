/// <summary>
/// How the builds page lays out its lists, decided by <see cref="Panes.Arrangement"/> from the
/// window's width in columns, so the text snapshots show it and every head splits at the same
/// width rather than each choosing its own.
/// </summary>
public enum PaneArrangement
{
    // The builds alone, as the page was before it had a second list: pull requests are not watched,
    // or no connection can list them.
    Single,
    // One list at a time behind a tab strip that takes the header's place.
    Tabs,
    // Both lists side by side, the builds on the left.
    Split
}
