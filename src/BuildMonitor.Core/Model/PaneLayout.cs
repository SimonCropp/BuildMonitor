/// <summary>
/// How the builds page holds its two lists this frame. Null on a <see cref="Screen"/> whose page
/// holds the builds alone, so a head that predates the second list draws what it always did.
/// </summary>
/// <param name="Active">The list shown, behind tabs, or the one the keyboard goes to, side by
/// side.</param>
/// <param name="Tabs">One per list, the builds first, in the order they are drawn.</param>
record PaneLayout(PaneArrangement Arrangement, Pane Active, IReadOnlyList<PaneTab> Tabs);
