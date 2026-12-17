/// <summary>
/// The open context menu: the row it belongs to and what each label does. A head draws the
/// labels and reports an index; the command behind it is resolved here, so the three heads
/// cannot disagree about what a click meant.
/// </summary>
/// <param name="Pane">The list <paramref name="Row"/> counts in. A menu opened on a pull request
/// names one by its row in that list, and read as a build's row, it would act on whichever build
/// sat at the same index.</param>
record MenuState(int Row, ImmutableArray<MenuItem> Items, bool Overflow = false, Pane Pane = Pane.Builds);

/// <param name="Target">What the command acts on where the row it was opened on does not say it:
/// which of the offered prefixes a Group by prefix item stands for. Null for every item whose
/// command reads the selected row, which is most of them.</param>
/// <param name="SeparatorAbove">Whether a line goes above it, where the menu moves on to a
/// different kind of item. See MonitorSession.Divided.</param>
record MenuItem(string Label, CommandKind Command, string? Target = null, bool SeparatorAbove = false);
