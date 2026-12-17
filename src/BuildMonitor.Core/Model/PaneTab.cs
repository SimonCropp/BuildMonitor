/// <summary>
/// One list's tab, or in a split window the header cell over it. Composed here, like every other
/// string on a <see cref="Screen"/>, so three heads cannot label or count a list three ways.
/// </summary>
/// <param name="Label">The list's name.</param>
/// <param name="Count">What the list's header counts, which is its page's
/// <see cref="BuildsPage.Header"/>.</param>
/// <param name="Attention">Whether the list holds something waiting on the user, a failure or a
/// review, so a head can mark the tab not being shown: the count is only read once someone looks
/// at it.</param>
/// <param name="Tooltip">What a click on the tab does, and its key.</param>
record PaneTab(Pane Pane, string Label, string Count, bool Attention, string Tooltip)
{
    public string Tooltip { get; } = Tooltips.Wrap(Tooltip);
}
