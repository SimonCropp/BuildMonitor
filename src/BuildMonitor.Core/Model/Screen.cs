/// <summary>
/// Everything needed to draw one frame, and nothing else. Built by <see cref="ScreenBuilder"/>,
/// rendered either as text by <see cref="AsciiRenderer"/> or as pixels by a head. Both consume
/// the identical structure, which is what makes the text snapshots meaningful.
/// <para>
/// Exactly one of <see cref="Builds"/> and <see cref="Form"/> is set, decided by
/// <see cref="Page"/>. <see cref="BuildsPage.Rows"/> holds only the visible slice, so a renderer
/// never decides what scrolls into view.
/// </para>
/// </summary>
record Screen(
    string Title,
    Page Page,
    BuildsPage? Builds,
    FormPage? Form,
    IReadOnlyList<Button> Buttons,
    string Status,
    // The footer in full, for a hover: the footer line is one line and a connection's error is
    // usually longer, so the one place that says a connection is failing says only its start.
    string StatusTooltip,
    TrayModel Tray,
    int Columns,
    int Rows,
    // The open context menu, or null. Anchored to a visible row.
    MenuOverlay? Menu = null,
    // What the tray should pop this frame, or null.
    Notification? Notification = null,
    // The saved theme, not the draft on the options page, so the palette changes on save.
    Theme Theme = Theme.System,
    // How the builds page holds its two lists, or null where it holds the builds alone. Set only
    // on the builds page.
    PaneLayout? Panes = null,
    // The pull requests waiting on the user, sliced to the visible rows as Builds is, or null where
    // Panes is. Set in every arrangement but Single, the list a tab hides included, so a head can
    // size its columns before the tab is shown.
    BuildsPage? PullRequests = null);
