/// <summary>
/// Where the focus was on a form page before <see cref="FormPanel"/> rebuilt it, so the rebuild can
/// put it back: the field, as its id and kind and which of the fields sharing those it was, the
/// control within the field, and the caret if that control was a box.
/// </summary>
record FormFocus(string Key, int Occurrence, int Leaf, int SelectionStart, int SelectionLength);
