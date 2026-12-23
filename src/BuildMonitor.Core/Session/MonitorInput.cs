/// <summary>
/// What the user did during the last frame, already translated out of native terms. Indexes are
/// into the visible slice of the last presented <see cref="Screen"/>, or -1.
/// </summary>
readonly record struct MonitorInput(
    CommandKind Key = CommandKind.None,
    int ClickedButton = -1,
    int ClickedRow = -1,
    // A click on a chip, or the provider icon, of a visible row: which row and which chip.
    int ClickedChipRow = -1,
    ChipKind ClickedChip = ChipKind.None,
    // A click on the overflow chip of a visible row, and the first of the chips it stands in for.
    int ClickedOverflowRow = -1,
    ChipKind OverflowFrom = ChipKind.None,
    // The chip, link or icon of a visible row the pointer is on: which row and which chip, or -1.
    // Reported every frame rather than when it changes, so a head that misses a move out of the
    // window is corrected by the next frame. Not counted in Any: hovering has read nothing.
    int HoveredChipRow = -1,
    ChipKind HoveredChip = ChipKind.None,
    // A right-click on a visible row, or -1. Opens the context menu.
    int RightClickedRow = -1,
    // Whether the click on a row, a chip or an overflow chip above was made with Control (Command
    // on macOS), which picks the row out beside those already picked, or with Shift, which picks out
    // every row from the anchor to it. Either makes a click on a chip or a link a click on its row:
    // one that ran the chip would retry or open a build while the user was still choosing which.
    bool ClickToggles = false,
    bool ClickExtends = false,
    // A click on an item of the open context menu, or -1.
    int ClickedMenuItem = -1,
    // The head's own menu was dismissed by the user rather than by a command.
    bool MenuClosed = false,
    // Edits made to form fields since the last poll, oldest first.
    IReadOnlyList<FieldChange>? FieldChanges = null,
    // A Button, Link, ListRow or EditRow field that was clicked, by id.
    string? ClickedField = null,
    // The filter box's text when it was edited, or null.
    string? Search = null,
    int ScrollDelta = 0,
    // An absolute first visible row, from a scrollbar, or -1.
    int ScrollTo = -1,
    bool CloseRequested = false,
    int Columns = 0,
    int Rows = 0,
    // A tray menu item that was clicked, by id.
    string? TrayItem = null,
    bool TrayIconClicked = false,
    // A click on the notification that last popped: the build it named, or "" where it named
    // several. Null where it was not clicked.
    string? ClickedNotification = null,
    // Where the window settled after a move, a resize, a maximize or a hide, or null. Reported once
    // it has settled rather than every frame of a drag, as each one is saved. Not counted in Any:
    // moving the window has not read the status line.
    WindowPlacement? Placement = null,
    // Whether the window is minimized, reported every poll as a state rather than an event, or null
    // from a head that does not say. Not counted in Any: minimizing has not read the status line.
    bool? Minimized = null,
    // When the input was read, stamped by the loop rather than a head, so a click can be weighed
    // against how long ago a poll moved the row under it. A test that leaves it unset gets a time
    // before any poll, which no move is recent to.
    DateTimeOffset At = default,
    // The list every row index above, the wheel and ScrollTo refer to, or null for the active one.
    // Side by side, a click in a list focuses it, and the wheel scrolls the list under the pointer
    // without taking the keyboard from the other. A head that draws one list leaves it null.
    Pane? Pane = null,
    // The command of the footer button at ClickedButton, as the screen the click landed on drew it,
    // stamped by the loop rather than a head, which knows the slot and not what it said. The footer
    // can change under a click with no input at all, so the slot alone is not what was clicked.
    // Null where nothing says, as in a test, and the slot is read against the state.
    CommandKind? ClickedButtonCommand = null)
{
    /// <summary>
    /// Whether anything happened at all, which is what decides whether the status line's last
    /// message has been seen and can go.
    /// </summary>
    public bool Any =>
        Key != CommandKind.None ||
        ClickedButton >= 0 ||
        ClickedRow >= 0 ||
        ClickedChipRow >= 0 ||
        ClickedOverflowRow >= 0 ||
        RightClickedRow >= 0 ||
        ClickedMenuItem >= 0 ||
        MenuClosed ||
        FieldChanges is { Count: > 0 } ||
        ClickedField is not null ||
        Search is not null ||
        ScrollDelta != 0 ||
        ScrollTo >= 0 ||
        CloseRequested ||
        TrayItem is not null ||
        TrayIconClicked ||
        ClickedNotification is not null;
}
