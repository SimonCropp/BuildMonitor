/// <summary>
/// The open context menu: the row it belongs to and what each label does. A head draws the
/// labels and reports an index; the command behind it is resolved here, so the three heads
/// cannot disagree about what a click meant.
/// </summary>
/// <param name="Pane">The list <paramref name="Row"/> counts in. A menu opened on a pull request
/// names one by its row in that list, and read as a build's row, it would act on whichever build
/// sat at the same index.</param>
record MenuState(int Row, ImmutableArray<MenuItem> Items, bool Overflow = false, Pane Pane = Pane.Builds);
