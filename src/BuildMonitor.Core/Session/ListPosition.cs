/// <summary>
/// Where a list is scrolled to and which of its rows is selected, both counted from its first row.
/// The pull request list keeps one of these beside the builds' own <see cref="SessionState.SelectedRow"/>
/// and <see cref="SessionState.ScrollTop"/>, so switching between the lists finds each where it was
/// left.
/// </summary>
readonly record struct ListPosition(int SelectedRow, int ScrollTop);
