/// <summary>
/// One list of the builds page, owner drawn: one row per <see cref="BuildRow"/> with a status
/// square, a provider icon, the names with the run and branch as links, a progress bar and chips
/// for the pull request and the actions. Hit rectangles are recorded as the rows are drawn, so a
/// click resolves against what was actually on screen. The pull requests are drawn by another of
/// these, as their rows are composed as a build's are: only the columns that no pull request fills
/// are left out.
/// </summary>
sealed class RowsCanvas : Control
{
    const int padding = 10;
    const int chipPadding = 8;
    const int chipSpacing = 6;
    // The icon inside a chip, which is a pill the height of a line of text.
    const int iconSize = 16;
    // How far short of the row's height a logo is drawn: enough that the logos of the rows above
    // and below do not touch, and no more. The marks carry detail, a Jenkins butler's face and the
    // play badge on the Actions mark, that a sixteen pixel square turned to a smudge.
    const int logoInset = 6;
    // The glyph a logo is scaled from: the larger of the two written, scaled down, where a chip's
    // icon is drawn at the size it was written. Scaled up from the smaller a logo came out soft.
    const int logoSource = 32;
    const int spinnerSize = 18;
    const int barLength = 110;
    // A floor rather than the width: the column is as wide as the widest timing text in the font
    // actually in use, since a fixed length that fit at the default size clipped "queued 30s" once
    // the text was scaled up.
    const int minimumTiming = 90;
    const int minimumDetail = 120;
    // How long the pointer rests on one part of a row before that part says what it is. Long
    // enough that crossing a row on the way somewhere else says nothing at all.
    const int tipDelay = 1200;
    // How long it then stays: enough to read a row's whole summary, which runs to four lines.
    const int tipDuration = 20000;
    // Clear of the pointer, so the text is not under the hand that asked for it.
    const int tipOffset = 18;
    // Three rows to a notch of the wheel, whose delta is 120.
    const int wheelPerRow = 40;
    // The flags that decide how wide a run of the detail is, which it is both measured and drawn
    // with. Without padding, so each run starts where the text before it ended.
    const TextFormatFlags runWidthFlags = TextFormatFlags.NoPrefix |
                                          TextFormatFlags.NoPadding;
    const TextFormatFlags runFlags = TextFormatFlags.Left |
                                     TextFormatFlags.VerticalCenter |
                                     TextFormatFlags.EndEllipsis |
                                     runWidthFlags;
    // Stands in for the chips a row has no room for, and opens the drop down that holds them.
    const string overflowLabel = "…";
    // Between a chip's icon and the text after it, where it has both.
    const int chipIconGap = 4;
    // Before a detail run's icon, on top of the space the run already follows: after a space alone
    // the branch's mark sat closer to the pipeline than to the branch it leads.
    const int spanIconLead = 4;
    // The chips of the widest row, which the chips column is as wide as while there is room: a
    // failed pull request build with a checkout carries every one of them. Cancel and Run next are
    // not among them; both belong to a build still going or still waiting, which has neither a log
    // to copy nor anything to triage, so that row is the narrower of the two whatever it carries.
    static (string Icon, string Text)[] widestBuildChips =
    [
        ("pull-request", "9999"),
        ("retry", ""),
        ("log", ""),
        ("folder", ""),
        ("triage", "")
    ];

    /// <summary>
    /// A pull request's chips at their most: its prompt and its checkout, each a picture alone. The
    /// clone that stands in for the checkout never shares a row with the prompt, which needs the
    /// checkout. Sized as the builds' chips, a pull request's row gave a column of empty space the
    /// width of three more chips that its title could have had.
    /// </summary>
    static (string Icon, string Text)[] widestPullRequestChips =
    [
        ("triage", ""),
        ("folder", "")
    ];

    BuildsPage? page;
    int menuShownForRow = -1;
    bool menuShownOverflow;
    int hoverRow = -1;
    // The link in the text under the pointer, underlined so it reads as a link before it is clicked.
    Rectangle hoverLink = Rectangle.Empty;
    // Each clickable thing the last paint drew: a chip, a link in the text, the status square, the
    // provider icon, or an overflow chip, which carries the first of the chips it stands in for.
    List<(int Row, ChipKind Chip, bool Overflow, Rectangle Bounds)> chips = [];
    // Each hover text the last paint drew, in the order drawn, so a later one wins where two
    // overlap: a cell's own text over the one for the whole row.
    List<(int Row, Rectangle Bounds, string Text)> tips = [];
    // Shown by hand rather than by assigning the control a tool and letting it decide when:
    // InitialDelay only governs the first time the pointer enters a tool, and the whole canvas is
    // one tool whose text changes as the pointer crosses cells, so the control re-showed instantly
    // over every cell the pointer passed however long the delays were set to.
    ToolTip toolTip = new()
    {
        ShowAlways = true
    };
    System.Windows.Forms.Timer tipTimer = new()
    {
        Interval = tipDelay
    };
    // What is waiting on the timer, or showing. Compared to decide whether a move is onto something
    // new: within one cell the pointer must be free to drift without restarting the wait.
    string tipPending = "";
    Point tipAt;
    bool tipVisible;
    ContextMenuStrip contextMenu = new();
    Font bold;
    Font underline;
    // A group's name is bold, and now also a link, so hovering it needs both at once.
    Font boldUnderline;
    // Text widths by the text, the font's style and the flags. Measuring was most of a paint: the
    // columns measure every name, detail and author across all rows, and each visible row measured
    // its runs and chips twice, about five hundred strings and 26 ms on a large account.
    Dictionary<(string Text, FontStyle Style, TextFormatFlags Flags), int> widths = new();

    // Pending input, drained once per frame.
    int clickedRow = -1;
    int clickedChipRow = -1;
    ChipKind clickedChip;
    int clickedOverflowRow = -1;
    ChipKind overflowFrom;
    int rightClickedRow = -1;
    // Control or Shift held as the row, chip or overflow chip above was clicked.
    bool clickToggles;
    bool clickExtends;
    int clickedMenuItem = -1;
    bool menuClosed;
    int scrollDelta;

    /// <summary>
    /// What the wheel turned that has yet to make a whole row. A precision touchpad or a smooth
    /// wheel sends deltas far under a notch, and each was divided on its own, so a slow scroll
    /// rounded every one of them to nothing and the rows never moved. Kept rather than cleared by
    /// the drain, as <see cref="PaletteScrollBar"/> keeps its own.
    /// </summary>
    int wheel;

    // Where the pointer is rather than something it did, so it is reported every frame and not
    // cleared by the drain. Polling holds the rows still while it is on a button. See
    // SessionState.HoldsRows.
    int hoverChipRow = -1;
    ChipKind hoverChip = ChipKind.None;

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public CommandKind Key { get; set; }

    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int ScrollTo { get; set; } = -1;

    /// <summary>
    /// The list drawn here, which its input reports so the session counts a click's row in the
    /// list it landed in, and which decides the columns that list has no use for.
    /// </summary>
    [Browsable(false)]
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Pane Pane { get; init; }

    /// <summary>
    /// Whether anything waits to be drained besides where the pointer rests. Two lists side by side
    /// are drained one a frame, as the input says one list, and the other's click waits for the next.
    /// </summary>
    public bool Pending =>
        Key != CommandKind.None ||
        clickedRow >= 0 ||
        clickedChipRow >= 0 ||
        clickedOverflowRow >= 0 ||
        rightClickedRow >= 0 ||
        clickedMenuItem >= 0 ||
        menuClosed ||
        scrollDelta != 0 ||
        ScrollTo >= 0;

    /// <summary>
    /// Whether the pointer is on a chip or link of this list, whose hold on the rows has to reach
    /// the session from this list rather than the other.
    /// </summary>
    public bool HoveringChip => hoverChipRow >= 0;

    public RowsCanvas()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Palette.Background;
        ForeColor = Palette.Text;
        bold = new(Font, FontStyle.Bold);
        underline = new(Font, FontStyle.Underline);
        boldUnderline = new(Font, FontStyle.Bold | FontStyle.Underline);
        tipTimer.Tick += (_, _) => ShowPendingTip();
        MenuTheme.Apply(contextMenu);
        contextMenu.ItemClicked += (_, arguments) =>
        {
            if (arguments.ClickedItem?.Tag is int index)
            {
                clickedMenuItem = index;
            }
        };
        contextMenu.Closed += (_, arguments) =>
        {
            // Forgotten however it closed, so a menu the session opens again for the same row, as
            // a second click on the chip that opened it does, is shown again rather than taken for
            // the one already up.
            menuShownForRow = -1;
            if (arguments.CloseReason != ToolStripDropDownCloseReason.ItemClicked)
            {
                menuClosed = true;
            }
        };
    }

    /// <summary>
    /// The canvas inherits the form's font only once it is parented, after the constructor, so a
    /// bold made there alone would keep the default size and draw group names smaller than rows.
    /// The widths go for the same reason: kept, they would size the columns for the default font,
    /// and after a move to a scaled display, for the display before.
    /// </summary>
    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        widths.Clear();
        bold.Dispose();
        bold = new(Font, FontStyle.Bold);
        underline.Dispose();
        underline = new(Font, FontStyle.Underline);
        boldUnderline.Dispose();
        boldUnderline = new(Font, FontStyle.Bold | FontStyle.Underline);
    }

    /// <summary>
    /// Taken from the font's line height rather than fixed pixels. The app is per monitor DPI
    /// aware, so on a scaled display the font grows and a fixed chip would push its text out of
    /// the bottom.
    /// <para>
    /// From the height the control keeps rather than the font's own, here and wherever else a
    /// height is read: the font makes a device context of the screen to answer each time it is
    /// asked, a row asks a dozen times over, and that was two fifths of a paint. The frame loop
    /// asks too, every frame, for how many rows fit.
    /// </para>
    /// </summary>
    public int RowHeight => FontHeight + LogicalToDeviceUnits(14);

    /// <summary>
    /// The square a row's two marks are drawn in: the host's before the name, and the provider's
    /// before the pipeline. Taken from the row for the same reason its height is, so a scaled
    /// display grows the pictures with the text rather than leaving them in a corner of the row.
    /// </summary>
    int LogoSize => RowHeight - LogicalToDeviceUnits(logoInset);

    int ChipHeight => FontHeight + LogicalToDeviceUnits(2);

    public int VisibleRows => Math.Max(1, Height / RowHeight);

    public void Apply(BuildsPage builds, MenuOverlay? overlay)
    {
        var previous = page;
        page = builds;
        if (overlay is null)
        {
            CloseMenu();
        }
        else if (menuShownForRow != overlay.Row ||
                 menuShownOverflow != overlay.Overflow)
        {
            menuShownForRow = overlay.Row;
            menuShownOverflow = overlay.Overflow;
            ShowMenu(overlay);
        }

        if (Changed(previous, builds) is not { } rows)
        {
            Invalidate();
            return;
        }

        foreach (var row in rows)
        {
            InvalidateRow(row);
        }
    }

    /// <summary>
    /// The rows of <paramref name="next"/> to draw again once <paramref name="previous"/> has been
    /// drawn, or null for all of them. The clock rebuilds the page every second, and most seconds
    /// change no row, or only the ones still running: drawing every row each time was most of what
    /// an open window cost, nearly all of it text drawn exactly where it already was.
    /// <para>
    /// All of them whenever what the columns are sized from has changed, since that moves every
    /// row, and while the page is loading, whose spinner turns only when it is drawn.
    /// </para>
    /// </summary>
    public static List<int>? Changed(BuildsPage? previous, BuildsPage next)
    {
        if (previous is null ||
            next.Loading ||
            !SameColumns(previous, next))
        {
            return null;
        }

        var rows = new List<int>();
        for (var index = 0; index < next.Rows.Count; index++)
        {
            if (!previous.Rows[index].SameAs(next.Rows[index]))
            {
                rows.Add(index);
            }
        }

        return rows;
    }

    /// <summary>
    /// Whether the two pages give every row the same place: as many rows, columns sized from the
    /// same texts, and marks in the same columns.
    /// </summary>
    static bool SameColumns(BuildsPage previous, BuildsPage next) =>
        previous.Rows.Count == next.Rows.Count &&
        previous.Loading == next.Loading &&
        previous.Empty == next.Empty &&
        Same(previous.Names, next.Names) &&
        Same(previous.GroupNames, next.GroupNames) &&
        Same(previous.Details, next.Details) &&
        Same(previous.Authors, next.Authors) &&
        Same(previous.MemberNames, next.MemberNames) &&
        Same(previous.MarkedGroupNames, next.MarkedGroupNames) &&
        Same(previous.MarkedDetails, next.MarkedDetails) &&
        previous.NameMarks == next.NameMarks &&
        previous.DetailMarks == next.DetailMarks;

    /// <summary>
    /// A list that is absent sizes its column as an empty one does, so the two are the same.
    /// </summary>
    static bool Same(IReadOnlyList<string>? previous, IReadOnlyList<string>? next)
    {
        if (ReferenceEquals(previous, next))
        {
            return true;
        }

        if (previous is null)
        {
            return next!.Count == 0;
        }

        if (next is null)
        {
            return previous.Count == 0;
        }

        return previous.SequenceEqual(next);
    }

    /// <summary>
    /// The session closes a menu whose row a poll moved, and the pull requests' menu when their
    /// list goes. The strip is a window of its own, not part of the frame, so it has to be closed
    /// too or it would stay up offering items that do nothing.
    /// </summary>
    public void CloseMenu()
    {
        menuShownForRow = -1;
        if (contextMenu.Visible)
        {
            contextMenu.Close();
        }
    }

    Rectangle RowBounds(int row) =>
        new(0, row * RowHeight, Width, RowHeight);

    void InvalidateRow(int row)
    {
        if (row >= 0)
        {
            Invalidate(RowBounds(row));
        }
    }

    public void Retheme()
    {
        BackColor = Palette.Background;
        ForeColor = Palette.Text;
    }

    void ShowMenu(MenuOverlay overlay)
    {
        MenuTheme.Apply(contextMenu);
        contextMenu.Items.Clear();
        for (var index = 0; index < overlay.Items.Count; index++)
        {
            var item = overlay.Items[index];
            // Before the item and without a tag, so the index a click reports is still the item's.
            if (item.SeparatorAbove)
            {
                contextMenu.Items.Add(new ToolStripSeparator());
            }

            contextMenu.Items.Add(
                new ToolStripMenuItem(item.Label)
                {
                    Tag = index,
                    ForeColor = Palette.Text
                });
        }

        // A drop down hangs under the overflow chip that opened it, a context menu under its row.
        var anchor = chips.LastOrDefault(_ => _.Overflow && _.Row == overlay.Row).Bounds;
        if (overlay.Overflow &&
            anchor != Rectangle.Empty)
        {
            contextMenu.Show(this, new(anchor.Left, anchor.Bottom));
            return;
        }

        var below = Math.Min(Height, (overlay.Row + 1) * RowHeight);
        contextMenu.Show(this, new(LogicalToDeviceUnits(padding + 20), below));
    }

    public MonitorInput Drain()
    {
        var input = new MonitorInput(
            Key: Key,
            ClickedRow: clickedRow,
            ClickedChipRow: clickedChipRow,
            ClickedChip: clickedChip,
            ClickedOverflowRow: clickedOverflowRow,
            OverflowFrom: overflowFrom,
            HoveredChipRow: hoverChipRow,
            HoveredChip: hoverChip,
            RightClickedRow: rightClickedRow,
            ClickToggles: clickToggles,
            ClickExtends: clickExtends,
            ClickedMenuItem: clickedMenuItem,
            MenuClosed: menuClosed,
            ScrollDelta: scrollDelta,
            ScrollTo: ScrollTo,
            Pane: Pane);
        Key = CommandKind.None;
        clickedRow = -1;
        clickedChipRow = -1;
        clickedChip = ChipKind.None;
        clickedOverflowRow = -1;
        overflowFrom = ChipKind.None;
        rightClickedRow = -1;
        clickToggles = false;
        clickExtends = false;
        clickedMenuItem = -1;
        menuClosed = false;
        scrollDelta = 0;
        ScrollTo = -1;
        return input;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        // A poll moves the rows under a pointer that has not moved, and a tooltip stays up for
        // twenty seconds, so without this one could sit there describing the row that used to be
        // under it. Only where the pointer is already hovering something: a repaint is not itself
        // a reason to start showing one.
        if (PaintRows(e.Graphics, e.ClipRectangle) &&
            tipPending.Length > 0)
        {
            ShowTip(PointToClient(MousePosition));
        }
    }

    /// <summary>
    /// Draws the rows that <paramref name="clip"/> takes in, and records what can be clicked and
    /// hovered on them in place of what the last paint recorded there. The rows outside it keep
    /// what they recorded, since they are still on screen as that paint drew them. False where the
    /// page has no rows to draw.
    /// </summary>
    public bool PaintRows(Graphics graphics, Rectangle clip)
    {
        graphics.Clear(Palette.Background);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        // The logos are scaled from a glyph larger than the square they are drawn in, and the
        // default filter left the small detail in one, a play badge or a face, muddy.
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        // Everything, where everything is drawn: a page with fewer rows than the last leaves rows
        // behind that no row drawn now would replace.
        if (clip.Contains(ClientRectangle))
        {
            chips.Clear();
            tips.Clear();
        }
        else
        {
            chips.RemoveAll(_ => clip.IntersectsWith(RowBounds(_.Row)));
            tips.RemoveAll(_ => clip.IntersectsWith(RowBounds(_.Row)));
        }

        if (page is null)
        {
            return false;
        }

        if (page.Rows.Count == 0)
        {
            var gap = LogicalToDeviceUnits(padding);
            var spinner = LogicalToDeviceUnits(spinnerSize);
            var left = gap;
            if (page.Loading)
            {
                DrawSpinner(graphics, new(left, gap + (RowHeight - spinner) / 2, spinner, spinner));
                left += spinner + gap;
            }

            TextRenderer.DrawText(graphics, page.Empty, Font, new Rectangle(left, gap, Width - left - gap, RowHeight), Palette.Dim, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            return false;
        }

        // Reserved on every row once any row has an icon, so a group's row, which has none, keeps
        // its name in line with the rows under it. The same for the host's mark before the name,
        // which a row whose provider gave no repository URL does not have. Any row of the page
        // rather than of those in view, or the columns move as a row with one scrolls in or out.
        var logo = LogoSize + LogicalToDeviceUnits(padding);
        var iconWidth = page.DetailMarks ? logo : 0;
        var markWidth = page.NameMarks ? logo : 0;
        // A detail's runs are measured as the text so far, which differs by row, so the widths would
        // grow without end as builds come and go. Emptied once they hold several times what the
        // columns measure, which leaves room for every row's runs, and here rather than as they
        // fill, so a paint never throws away a width it is about to read again.
        var measured = page.Names.Count + page.GroupNames.Count + page.Details.Count + (page.Authors?.Count ?? 0);
        if (widths.Count > 4 * measured + 1000)
        {
            widths.Clear();
        }

        var layout = ColumnWidths(page, iconWidth, markWidth);
        for (var index = 0; index < page.Rows.Count; index++)
        {
            var top = index * RowHeight;
            if (top > Height)
            {
                break;
            }

            var row = page.Rows[index];
            var bounds = RowBounds(index);
            if (!clip.IntersectsWith(bounds))
            {
                continue;
            }

            if (row.Selected)
            {
                using var brush = new SolidBrush(Palette.SelectedRow);
                graphics.FillRectangle(brush, bounds);
            }
            else if (index == hoverRow)
            {
                using var brush = new SolidBrush(Palette.HoverRow);
                graphics.FillRectangle(brush, bounds);
            }

            DrawRow(graphics, row, bounds, index, iconWidth, markWidth, layout);
        }

        return true;
    }

    /// <summary>
    /// The widths every row shares, so the columns line up. The name column is as wide as the
    /// widest name and the detail column as the widest pipeline and branch, up to a readable
    /// maximum. The bar gives way before anything else, since the timing beside it says the same:
    /// it shows only while the names, the detail and every chip still fit. Then the chips: a row
    /// without room for all of them puts the last behind an overflow chip, where a fixed chips column
    /// cut the names short instead. Only once no chip but that one fits do the names shrink.
    /// </summary>
    (int Name, int Detail, int Bar, int Author, int Chips) ColumnWidths(BuildsPage builds, int iconWidth, int markWidth)
    {
        var gap = LogicalToDeviceUnits(padding);
        // As wide as the widest name shown, up to twenty characters, and gone with its gap when no
        // failed build names anyone.
        var authorWidth = 0;
        if (builds.Authors is { } authors)
        {
            authorWidth = Math.Min(
                authors.Select(_ => MeasureName(_, Font)).DefaultIfEmpty().Max(),
                MeasureName(new('0', 20), Font));
        }

        // After the status square, a gap after each of the name, detail, timing and chips, and the
        // author and its gap when shown.
        var available = Width - RowHeight - TimingWidth() - 5 * gap - (authorWidth > 0 ? authorWidth + gap : 0);
        // The widest cell DrawName makes of any name, from the parts it draws, each name as the
        // kind of row that shows it: every name as a build's, those that are a member's indented
        // as well, every group behind its arrow, and those with a mark with its width as well. A
        // member's blank cell draws nothing, so it wants no room. Taking every name as a member
        // with a mark gave the column an indent's width that no row drew in.
        var nameCells = builds.Names
            .Select(_ => NameCell(_, RowKind.Build, true, markWidth))
            .Concat(builds.GroupNames.Select(_ => NameCell(_, RowKind.Group, false, markWidth)));
        if (builds.MemberNames is { } memberNames)
        {
            nameCells = nameCells.Concat(memberNames.Where(_ => _.Length > 0).Select(_ => NameCell(_, RowKind.Member, true, markWidth)));
        }

        if (builds.MarkedGroupNames is { } markedGroupNames)
        {
            nameCells = nameCells.Concat(markedGroupNames.Select(_ => NameCell(_, RowKind.Group, true, markWidth)));
        }

        var nameWanted = nameCells
            .Select(_ => _.Indent + _.Mark + _.Text)
            .DefaultIfEmpty()
            .Max();
        // Where DrawDetail ends the widest detail, by the offsets it draws at: every detail as
        // text alone, and those that carry the branch's mark with it. Forty characters at most:
        // past that a long pipeline or branch is cut short rather than pushing every row's chips
        // into the drop down.
        var longest = new string('0', 40);
        var detailOffsets = builds.Details
            .Select(_ => Math.Min(DetailOffset(_, 0), DetailOffset(longest, 0)));
        if (builds.MarkedDetails is { } markedDetails)
        {
            detailOffsets = detailOffsets.Concat(markedDetails.Select(_ => Math.Min(DetailOffset(_, 1), DetailOffset(longest, 1))));
        }

        var detailWanted = iconWidth + detailOffsets
            .DefaultIfEmpty()
            .Max();
        var widest = WidestChips();
        var bar = LogicalToDeviceUnits(barLength);
        // Never for the pull requests, whose rows have no progress to show: the bar's room was an
        // empty column between each title and its age.
        var barWidth = Pane == Pane.Builds &&
                       available - bar - gap - nameWanted - detailWanted >= widest
            ? bar
            : 0;
        if (barWidth > 0)
        {
            available -= bar + gap;
        }

        var spare = available - nameWanted - detailWanted;
        var chipsWidth = spare >= widest ? widest : Math.Max(ChipWidth("", overflowLabel), spare);
        var names = Math.Max(LogicalToDeviceUnits(120), available - chipsWidth);
        var narrowest = LogicalToDeviceUnits(40);
        var nameWidth = Math.Clamp(nameWanted, narrowest, Math.Max(narrowest, names - Math.Min(LogicalToDeviceUnits(minimumDetail), detailWanted)));
        return (nameWidth, names - nameWidth, barWidth, authorWidth, chipsWidth);
    }

    /// <summary>
    /// The parts of a name's cell, left to right: the indent, the host's mark, and the name in the
    /// font it is drawn in, with the padding Draw leaves. <see cref="ColumnWidths"/> sizes the
    /// column from these and <see cref="DrawName"/> draws at them, so what is measured is what is
    /// drawn. Each working it out for itself, the column sized a group as the one text "▼ name"
    /// while the arrow and the name were drawn as two, and the widest group's name came out a
    /// text's padding short: cut off with an ellipsis beside an empty column.
    /// </summary>
    (int Indent, int Mark, int Text) NameCell(string name, RowKind kind, bool marked, int markWidth)
    {
        // A group's arrow is drawn in the indent, and a member starts past it, where its group's
        // name does, under the group rather than beside it.
        var indent = kind == RowKind.Build ? 0 : Indent();
        // The mark's width is reserved on every row once any row has one, so the names still line
        // up where a provider gave no repository URL to read a host from. Not on a group with no
        // mark of its own: its arrow already stands where the mark would, and a prefix group,
        // which names no one repository, read as an indented heading.
        var mark = kind == RowKind.Group && !marked ? 0 : markWidth;
        return (indent, mark, MeasureName(name, NameFont(kind)));
    }

    /// <summary>
    /// How far a member's first cell is pushed in: the width of the arrow its group is drawn
    /// behind, so its mark starts where the group's name does and the rows read as being under it.
    /// The open arrow's, whichever is drawn, so a group's name does not move as it opens.
    /// </summary>
    int Indent() =>
        MeasureName("▼ ", bold);

    /// <summary>
    /// The open or closed arrow a group's row is drawn behind, and nothing for any other row.
    /// </summary>
    static string GroupArrow(BuildRow row)
    {
        if (row.Kind == RowKind.Group)
        {
            if (row.Expanded)
            {
                return "▼ ";
            }

            return "▶ ";
        }

        return "";
    }

    int MeasureName(string text, Font font) =>
        TextWidth(text, font, TextFormatFlags.NoPrefix);

    /// <summary>
    /// A pull request's timing is an age alone, "3h", so its column is as wide as the widest age
    /// and no wider: the floor and the countdowns that size a build's left it three times that.
    /// </summary>
    int TimingWidth()
    {
        if (Pane == Pane.PullRequests)
        {
            return MeasureName(Progress.WidestAge, Font);
        }

        return Math.Max(
            LogicalToDeviceUnits(minimumTiming),
            Progress.Widest.Select(_ => MeasureName(_, Font)).Max());
    }

    Font NameFont(RowKind kind)
    {
        if (kind == RowKind.Group)
        {
            return bold;
        }

        return Font;
    }

    void DrawRow(Graphics graphics, BuildRow row, Rectangle bounds, int index, int iconWidth, int markWidth, (int Name, int Detail, int Bar, int Author, int Chips) layout)
    {
        // First, so every cell drawn after it covers it where that cell has something of its own.
        Tip(index, bounds, row.Tooltip(RowPart.Row));
        // The full height of the row and flush with its neighbours, so a run of rows in one status
        // reads as one block rather than a column of dots.
        var square = new Rectangle(bounds.Left, bounds.Top, bounds.Height, bounds.Height);
        using (var brush = new SolidBrush(Palette.Status(row.Status)))
        {
            graphics.FillRectangle(brush, square);
        }

        // The square opens the run. It is the one cell every build row has: where the pipeline is
        // named after the project the second cell leaves it out, and a group's member has no first
        // cell either, so without this such a row named its run nowhere a click could reach.
        if (row.StatusLink != ChipKind.None)
        {
            chips.Add((index, row.StatusLink, false, square));
            Tip(index, square, row.Tooltip(RowPart.Status));
        }

        var gap = LogicalToDeviceUnits(padding);
        var left = bounds.Height + gap;
        var centreY = bounds.Top + bounds.Height / 2;
        var timingWidth = TimingWidth();

        DrawName(graphics, row, index, left, bounds, layout.Name, markWidth);
        left += layout.Name + gap;
        // The second of the row's two marks leads the second cell, beside the pipeline, so a
        // group's members, whose first cell is empty, still show which service each one came from.
        if (row.DetailIcon.Length > 0)
        {
            var side = LogoSize;
            var iconBounds = new Rectangle(left, centreY - side / 2, side, side);
            // Hit tested like a chip, so the mark shows the hand and opens what it stands for
            // rather than selecting the row. Only where one was drawn: a picture that is not there
            // is not something to aim at.
            if (Icons.Draw(graphics, row.DetailIcon, iconBounds, logoSource))
            {
                chips.Add((index, row.DetailIconLink, false, iconBounds));
                Tip(index, iconBounds, row.Tooltip(RowPart.DetailIcon));
            }
        }

        DrawDetail(graphics, row, index, left + iconWidth, bounds, layout.Detail - iconWidth);
        left += layout.Detail + gap;

        if (layout.Bar > 0)
        {
            if (row.Progress >= 0)
            {
                var trackHeight = LogicalToDeviceUnits(8);
                var track = new Rectangle(left, centreY - trackHeight / 2, layout.Bar, trackHeight);
                using var trackBrush = new SolidBrush(Palette.BarTrack);
                graphics.FillRectangle(trackBrush, track);
                using var fillBrush = new SolidBrush(Palette.Status(BuildStatus.Running));
                graphics.FillRectangle(fillBrush, new(track.Left, track.Top, (int) (track.Width * row.Progress), track.Height));
            }

            left += layout.Bar + gap;
        }

        Draw(graphics, row.Timing, Font, left, bounds, timingWidth, Palette.Dim);
        Tip(index, new(left, bounds.Top, timingWidth, bounds.Height), row.Tooltip(RowPart.Timing));
        left += timingWidth + gap;
        if (layout.Author > 0)
        {
            Draw(graphics, row.Author, Font, left, bounds, layout.Author, Palette.Text);
            left += layout.Author + gap;
        }

        DrawChips(graphics, row, index, left, left + layout.Chips, centreY);
    }

    /// <summary>
    /// The first cell, in the link colour where the name opens the run. Its hit rectangle is the text
    /// as drawn rather than the cell, so a click beside a short name still selects the row.
    /// </summary>
    void DrawName(Graphics graphics, BuildRow row, int index, int x, Rectangle bounds, int width, int markWidth)
    {
        // Through NameFont, so a group's name keeps the weight that makes it read as a heading
        // while it takes the link colour, and the hit rectangle is measured in the font drawn.
        var font = NameFont(row.Kind);
        // The same parts the column was sized from, so the name has the room that was measured.
        var cell = NameCell(row.Name, row.Kind, row.NameIcon.Length > 0, markWidth);

        // The arrow is drawn before the name but is no part of it: it is what opens and closes the
        // group, so it stays in the ordinary colour and outside the link's rectangle, and a click
        // on it reaches the row. Inside the link it left a closed group with no way to expand.
        var arrow = GroupArrow(row);
        if (arrow.Length > 0)
        {
            Draw(graphics, arrow, font, x, bounds, width, Palette.Text);
        }

        var indent = Math.Min(cell.Indent, width);
        x += indent;
        width -= indent;

        var markLeft = x;
        if (row.NameIcon.Length > 0)
        {
            var side = LogoSize;
            Icons.Draw(graphics, row.NameIcon, new(x, bounds.Top + (bounds.Height - side) / 2, side, side), logoSource);
        }

        x += cell.Mark;
        width -= cell.Mark;

        if (row.NameLink == ChipKind.None)
        {
            Draw(graphics, row.Name, font, x, bounds, width, Palette.Text);
            return;
        }

        var link = LinkBounds(x, Math.Min(cell.Text, width), bounds);
        if (row.NameIcon.Length > 0)
        {
            // The mark opens what the name does, so the two are one target rather than a link with
            // a picture beside it that does nothing. As tall as the mark, which stands above and
            // below a line of text.
            link = new(markLeft, bounds.Top + (bounds.Height - LogoSize) / 2, link.Right - markLeft, LogoSize);
        }

        Draw(graphics, row.Name, link == hoverLink ? Hovered(font) : font, x, bounds, width, Palette.ChipText);
        chips.Add((index, row.NameLink, false, link));
        Tip(index, link, row.Tooltip(RowPart.Name));
    }

    /// <summary>
    /// The same font underlined, which is how a link says it is one before it is clicked.
    /// </summary>
    Font Hovered(Font font)
    {
        if (font == bold)
        {
            return boldUnderline;
        }

        return underline;
    }

    /// <summary>
    /// The second cell run by run: plain text dimmed and links in the link colour, cut short with an
    /// ellipsis where the cell ends, and a run's icon before its text. Each run starts at the
    /// measured width of all the text before it, plus the icons drawn so far, rather than the sum
    /// of each run's own width, which would round short a pixel a run, and each link's hit rectangle
    /// takes in its icon and is clipped to what showed of its text.
    /// </summary>
    void DrawDetail(Graphics graphics, BuildRow row, int index, int x, Rectangle bounds, int width)
    {
        var right = x + width;
        var before = "";
        var marks = 0;
        foreach (var span in row.Detail)
        {
            var left = x + DetailOffset(before, marks);
            if (left >= right)
            {
                return;
            }

            if (span.Icon.Length > 0)
            {
                // The link starts at the picture, not at the room left before it.
                left += LogicalToDeviceUnits(spanIconLead);
                // Only where the whole of it fits: a picture is not cut short with an ellipsis the
                // way text is, so one running on past the cell would draw over the bar beside it.
                var side = LogicalToDeviceUnits(iconSize);
                if (left + side > right)
                {
                    return;
                }

                Icons.Draw(graphics, span.Icon, new(left, bounds.Top + (bounds.Height - side) / 2, side, side));
                marks++;
            }

            var textLeft = x + DetailOffset(before, marks);
            before += span.Text;
            var cell = new Rectangle(textLeft, bounds.Top, Math.Max(0, right - textLeft), bounds.Height);
            if (span.Link == ChipKind.None)
            {
                TextRenderer.DrawText(graphics, span.Text, Font, cell, Palette.Dim, runFlags);
                continue;
            }

            var link = LinkBounds(left, Math.Min(x + DetailOffset(before, marks), right) - left, bounds);
            TextRenderer.DrawText(graphics, span.Text, link == hoverLink ? underline : Font, cell, Palette.ChipText, runFlags);
            chips.Add((index, span.Link, false, link));
            Tip(index, link, row.Tooltip(span.Link == ChipKind.Branch ? RowPart.Branch : RowPart.Pipeline));
        }
    }

    /// <summary>
    /// How far into its cell a detail has got once <paramref name="text"/> is drawn behind
    /// <paramref name="marks"/> of its runs' icons. <see cref="ColumnWidths"/> sizes the column
    /// from where this puts the end of each detail and <see cref="DrawDetail"/> starts each run at
    /// it, so the column is as wide as what is drawn in it. Measured with the flags that decide a
    /// run's width as it is drawn: the column was sized with the padding the runs leave out, and
    /// the runs placed by a measure that read an ampersand as a mnemonic, so the branch of a
    /// pipeline named "Build &amp; Test" was drawn over the end of it.
    /// </summary>
    int DetailOffset(string text, int marks)
    {
        var offset = marks * SpanIconWidth();
        if (text.Length == 0)
        {
            return offset;
        }

        return offset + TextWidth(text, Font, runWidthFlags);
    }

    /// <summary>
    /// How far a run's icon pushes its text along: the room before it, the icon at a chip icon's
    /// size, and the gap a chip leaves between its icon and its text.
    /// </summary>
    int SpanIconWidth() =>
        LogicalToDeviceUnits(spanIconLead) + LogicalToDeviceUnits(iconSize) + LogicalToDeviceUnits(chipIconGap);

    /// <summary>
    /// A line of text centred in its row: what a link in the text is hit tested against.
    /// </summary>
    Rectangle LinkBounds(int x, int width, Rectangle row) =>
        new(x, row.Top + (row.Height - FontHeight) / 2, width, FontHeight);

    /// <summary>
    /// The chips that fit, from the left, then an overflow chip in place of the rest. A chip is
    /// drawn only with room after it for the overflow chip, unless it is the last, so the overflow
    /// chip always fits where the first chip that did not would have gone.
    /// </summary>
    void DrawChips(Graphics graphics, BuildRow row, int index, int x, int right, int centreY)
    {
        var chipGap = LogicalToDeviceUnits(chipSpacing);
        var overflowWidth = ChipWidth("", overflowLabel);
        for (var position = 0; position < row.Chips.Count; position++)
        {
            var chip = row.Chips[position];
            var reserve = position == row.Chips.Count - 1 ? 0 : chipGap + overflowWidth;
            if (x + ChipWidth(chip) + reserve > right)
            {
                // Which chips it stands in for depends on the width this row was given, so the one
                // thing it can say is that there are more, as the … itself does.
                Chip(graphics, "", overflowLabel, x, centreY, Palette.Chip, Palette.Text, index, chip.Kind, overflow: true, "More actions");
                return;
            }

            var (background, foreground) = Colours(chip.Kind);
            x = Chip(graphics, chip.Icon, chip.Text, x, centreY, background, foreground, index, chip.Kind, overflow: false, chip.Tooltip) + chipGap;
        }
    }

    static (Color Background, Color Foreground) Colours(ChipKind kind) =>
        kind switch
        {
            ChipKind.Retry => (Palette.RetryChip, Palette.Text),
            ChipKind.Cancel => (Palette.CancelChip, Palette.Text),
            ChipKind.CopyLog => (Palette.Chip, Palette.Text),
            ChipKind.Triage => (Palette.Chip, Palette.Text),
            _ => (Palette.Chip, Palette.ChipText)
        };

    /// <summary>
    /// An arc turning once a second, driven by the clock rather than a timer: while the page is
    /// loading, the screen is rebuilt, and the canvas repainted, four times a second.
    /// </summary>
    static void DrawSpinner(Graphics graphics, Rectangle bounds)
    {
        var angle = Environment.TickCount64 % 1000 * 360f / 1000;
        using var pen = new Pen(Palette.Dim, 2.5f);
        graphics.DrawArc(pen, bounds, angle, 270);
    }

    /// <summary>
    /// One pill: its icon, then its text, either of which may be empty. The icon stands where the
    /// text would start, so a row of chips keeps one rhythm whichever of the two each one carries.
    /// </summary>
    int Chip(Graphics graphics, string icon, string text, int x, int centreY, Color background, Color foreground, int row, ChipKind kind, bool overflow, string tooltip)
    {
        var bounds = new Rectangle(x, centreY - ChipHeight / 2, ChipWidth(icon, text), ChipHeight);
        using (var brush = new SolidBrush(background))
        using (var path = RoundedRectangle(bounds, LogicalToDeviceUnits(6)))
        {
            graphics.FillPath(brush, path);
        }

        var left = bounds.Left + LogicalToDeviceUnits(chipPadding);
        if (icon.Length > 0)
        {
            // A chip whose glyph is missing is still drawn and still clickable: an empty pill is
            // odd, but one that vanished because IconBuilder never ran would be worse.
            var side = LogicalToDeviceUnits(iconSize);
            Icons.Draw(graphics, icon, new(left, bounds.Top + (bounds.Height - side) / 2, side, side));
            left += side;
            if (text.Length > 0)
            {
                left += LogicalToDeviceUnits(chipIconGap);
            }
        }

        if (text.Length > 0)
        {
            const TextFormatFlags textFormatFlags = TextFormatFlags.Left |
                                                    TextFormatFlags.VerticalCenter |
                                                    TextFormatFlags.NoPadding;
            TextRenderer.DrawText(graphics, text, Font, new Rectangle(left, bounds.Top, bounds.Right - left, bounds.Height), foreground, textFormatFlags);
        }

        chips.Add((row, kind, overflow, bounds));
        Tip(row, bounds, tooltip);
        return bounds.Right;
    }

    int ChipWidth(string icon, string text)
    {
        var width = 2 * LogicalToDeviceUnits(chipPadding);
        if (icon.Length > 0)
        {
            width += LogicalToDeviceUnits(iconSize);
        }

        if (text.Length > 0)
        {
            width += Measure(text);
        }

        if (icon.Length > 0 &&
            text.Length > 0)
        {
            width += LogicalToDeviceUnits(chipIconGap);
        }

        return width;
    }

    int ChipWidth(RowChip chip) =>
        ChipWidth(chip.Icon, chip.Text);

    /// <summary>
    /// The whole chips column at its widest: every chip the widest row can carry, with a gap
    /// between each.
    /// </summary>
    int WidestChips()
    {
        var widest = Pane == Pane.PullRequests ? widestPullRequestChips : widestBuildChips;
        return widest.Sum(_ => ChipWidth(_.Icon, _.Text)) +
               (widest.Length - 1) * LogicalToDeviceUnits(chipSpacing);
    }

    static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = radius * 2;
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    int Measure(string text)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        return TextWidth(text, Font, TextFormatFlags.NoPadding);
    }

    int TextWidth(string text, Font font, TextFormatFlags flags)
    {
        var key = (text, font.Style, flags);
        if (widths.TryGetValue(key, out var width))
        {
            return width;
        }

        width = TextRenderer.MeasureText(text, font, Size.Empty, flags).Width;
        widths[key] = width;
        return width;
    }

    static void Draw(Graphics graphics, string text, Font font, int x, Rectangle bounds, int width, Color colour) =>
        TextRenderer.DrawText(graphics, text, font, new Rectangle(x, bounds.Top, width, bounds.Height), colour, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

    int RowAt(int y)
    {
        if (page is null)
        {
            return -1;
        }

        var row = y / RowHeight;
        if (row >= 0 && row < page.Rows.Count)
        {
            return row;
        }

        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs args)
    {
        var row = RowAt(args.Y);
        var hit = chips.FirstOrDefault(_ => _.Bounds.Contains(args.Location));
        Cursor = hit.Bounds == Rectangle.Empty ? Cursors.Default : Cursors.Hand;
        Hovering(hit);
        var link = IsTextLink(hit) ? hit.Bounds : Rectangle.Empty;
        ShowTip(args.Location);
        if (row != hoverRow ||
            link != hoverLink)
        {
            // The row the pointer left and the one it is on, which hold the link it left and the
            // one it is on: every row was drawn again for each row the pointer crossed.
            InvalidateRow(hoverRow);
            hoverRow = row;
            hoverLink = link;
            InvalidateRow(hoverRow);
        }

        base.OnMouseMove(args);
    }

    /// <summary>
    /// What the pointer is on, for the hold that keeps the rows still while it is on its way to a
    /// button. The overflow chip counts: it opens a drop down where that row is, and a poll landing
    /// between the press and the release would put another row's chips in it.
    /// </summary>
    void Hovering((int Row, ChipKind Chip, bool Overflow, Rectangle Bounds) hit)
    {
        if (hit.Bounds == Rectangle.Empty)
        {
            hoverChipRow = -1;
            hoverChip = ChipKind.None;
            return;
        }

        hoverChipRow = hit.Row;
        hoverChip = hit.Chip;
    }

    /// <summary>
    /// Whether what the pointer is over is a link in the text, which underlines. The status square
    /// and the provider icon report a kind like a link but are pictures: the hand is all the
    /// feedback they get, and a line under either would read as part of the drawing.
    /// </summary>
    bool IsTextLink((int Row, ChipKind Chip, bool Overflow, Rectangle Bounds) hit)
    {
        if (hit.Overflow ||
            hit.Chip is not (ChipKind.Build or ChipKind.Branch or ChipKind.Repo or ChipKind.PullRequest))
        {
            return false;
        }

        return hit.Bounds.Height <= FontHeight;
    }

    /// <summary>
    /// Records a hover text, dropping the empty ones so a cell with nothing of its own to say
    /// leaves the row's own text showing rather than blanking it.
    /// </summary>
    void Tip(int row, Rectangle bounds, string text)
    {
        if (text.Length > 0)
        {
            tips.Add((row, bounds, text));
        }
    }

    void ShowTip(Point at)
    {
        var text = TipAt(at);
        // Still over the same thing, so the wait, or what is already up, carries on. Without this
        // every pixel of movement inside one cell would start the delay again and nothing would
        // ever be shown.
        if (text == tipPending)
        {
            return;
        }

        tipPending = text;
        tipTimer.Stop();
        HideTip();
        if (text.Length == 0)
        {
            return;
        }

        tipAt = at;
        tipTimer.Start();
    }

    void ShowPendingTip()
    {
        tipTimer.Stop();
        if (tipPending.Length == 0)
        {
            return;
        }

        toolTip.Show(tipPending, this, tipAt.X + tipOffset, tipAt.Y + tipOffset, tipDuration);
        tipVisible = true;
    }

    void HideTip()
    {
        if (tipVisible)
        {
            toolTip.Hide(this);
            tipVisible = false;
        }
    }

    /// <summary>
    /// The hover text under the pointer: the last one recorded that covers it, so a cell's own text
    /// wins over the one for the whole row it was drawn on.
    /// </summary>
    string TipAt(Point at)
    {
        for (var index = tips.Count - 1; index >= 0; index--)
        {
            if (tips[index].Bounds.Contains(at))
            {
                return tips[index].Text;
            }
        }

        return "";
    }

    /// <summary>
    /// A form page hides the canvas with the pointer still over it, and nothing else would report
    /// the hover ending, so the rows behind the form would stay held until the hold timed out.
    /// </summary>
    protected override void OnVisibleChanged(EventArgs args)
    {
        if (!Visible)
        {
            Hovering(default);
        }

        base.OnVisibleChanged(args);
    }

    protected override void OnMouseLeave(EventArgs args)
    {
        InvalidateRow(hoverRow);
        hoverRow = -1;
        hoverLink = Rectangle.Empty;
        Hovering(default);
        ShowTip(new(-1, -1));
        base.OnMouseLeave(args);
    }

    protected override void OnMouseDown(MouseEventArgs args)
    {
        // Whatever the click does, a tooltip left over the row it was aimed at is in the way of it.
        tipTimer.Stop();
        HideTip();
        Focus();
        var row = RowAt(args.Y);
        if (args.Button == MouseButtons.Right)
        {
            rightClickedRow = row;
        }
        else if (args.Button == MouseButtons.Left)
        {
            // Read as the button goes down rather than when the frame drains it, by which time the
            // key may be up again. The session decides what a chip clicked with one means.
            clickToggles = (ModifierKeys & Keys.Control) != 0;
            clickExtends = (ModifierKeys & Keys.Shift) != 0;
            var chip = chips.FirstOrDefault(_ => _.Bounds.Contains(args.Location));
            if (chip.Bounds != Rectangle.Empty)
            {
                if (chip.Overflow)
                {
                    clickedOverflowRow = chip.Row;
                    overflowFrom = chip.Chip;
                }
                else
                {
                    clickedChipRow = chip.Row;
                    clickedChip = chip.Chip;
                }
            }
            else if (args.Clicks < 2 ||
                     !IsGroup(row))
            {
                // The second press of a double click on a group is dropped: the first already
                // toggled it, and a second toggle would close what was just opened.
                clickedRow = row;
            }
        }

        base.OnMouseDown(args);
    }

    bool IsGroup(int row) =>
        row >= 0 &&
        page is not null &&
        page.Rows[row].Kind == RowKind.Group;

    protected override void OnMouseDoubleClick(MouseEventArgs args)
    {
        var row = RowAt(args.Y);
        // Not with Control or Shift, whose two presses each pick out or put back the row: opening
        // every row picked as well would be a third thing the double click did.
        if (args.Button == MouseButtons.Left &&
            (ModifierKeys & (Keys.Control | Keys.Shift)) == 0 &&
            row >= 0 &&
            !IsGroup(row) &&
            !chips.Any(_ => _.Bounds.Contains(args.Location)))
        {
            Key = CommandKind.OpenBuild;
        }

        base.OnMouseDoubleClick(args);
    }

    protected override void OnMouseWheel(MouseEventArgs args)
    {
        // The rows are about to move out from under it.
        HideTip();
        wheel += args.Delta;
        var rows = wheel / wheelPerRow;
        wheel -= rows * wheelPerRow;
        scrollDelta -= rows;
        base.OnMouseWheel(args);
    }

    protected override bool IsInputKey(Keys keyData) =>
        keyData is
            Keys.Up or
            Keys.Down or
            (Keys.Up | Keys.Shift) or
            (Keys.Down | Keys.Shift) or
            Keys.Home or
            Keys.End or
            Keys.PageUp or
            Keys.PageDown or
            Keys.Enter ||
        base.IsInputKey(keyData);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            contextMenu.Dispose();
            tipTimer.Dispose();
            toolTip.Dispose();
            bold.Dispose();
            underline.Dispose();
            boldUnderline.Dispose();
        }

        base.Dispose(disposing);
    }
}
