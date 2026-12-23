/// <summary>
/// One tab over the builds page's lists: a dot while the list wants attention, its name, and what
/// it counts. Drawn by hand rather than as a button, so the name and its count can differ in colour.
/// <para>
/// Drawn as Windows' own tabs are, Explorer's and the Terminal's: the tab of a list on screen is a
/// card with rounded top corners in the list's own colour, outlined and open at the bottom, so it
/// joins the rows under it, while the line along the bottom of the header runs under any other.
/// Filled with no edge, the shown tab read as a label a shade lighter than the one beside it, since
/// the light theme's list and header are all but one grey.
/// </para>
/// <para>
/// Never the focus: a click hands the keyboard to the list through the session, and a tab that
/// kept the focus itself left the arrows moving nothing.
/// </para>
/// </summary>
sealed class TabButton : Control
{
    const int padding = 12;
    const int dotSize = 8;
    const int dotGap = 8;
    const int countGap = 8;

    /// <summary>
    /// The header showing above the tab, so a joined tab stands up out of the strip.
    /// </summary>
    const int lift = 6;

    const int corner = 6;

    const TextFormatFlags textFlags = TextFormatFlags.Left |
                                      TextFormatFlags.VerticalCenter |
                                      TextFormatFlags.SingleLine |
                                      TextFormatFlags.NoPrefix |
                                      TextFormatFlags.NoPadding;

    PaneTab tab = new(Pane.Builds, "", "", false, "");
    bool active;
    bool joined;
    bool hovered;

    public TabButton()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        // The arrow, as over Explorer's or a browser's tabs: the hand is kept for text that opens a
        // page, and on a tab it read as a link.
        TabStop = false;
    }

    public PaneTab Tab => tab;

    public bool Active => active;

    /// <summary>
    /// True when the tab changed, so the header lays the tabs out again only then.
    /// </summary>
    /// <param name="shown">The list has the keyboard, which brightens its name.</param>
    /// <param name="onScreen">The list is on screen, which joins the tab to it: the shown list
    /// behind tabs, and both side by side.</param>
    public bool Apply(PaneTab next, bool shown, bool onScreen)
    {
        if (next == tab &&
            shown == active &&
            onScreen == joined)
        {
            return false;
        }

        tab = next;
        active = shown;
        joined = onScreen;
        Invalidate();
        return true;
    }

    /// <summary>
    /// The width that shows all of the name and the count. Given less, the count is cut short, as
    /// the name says which list the tab is for.
    /// </summary>
    public int Wanted
    {
        get
        {
            var width = 2 * LogicalToDeviceUnits(padding) + Measure(tab.Label);
            if (tab.Attention)
            {
                width += LogicalToDeviceUnits(dotSize) + LogicalToDeviceUnits(dotGap);
            }

            if (tab.Count.Length > 0)
            {
                width += LogicalToDeviceUnits(countGap) + Measure(tab.Count);
            }

            return width;
        }
    }

    int Measure(string text) =>
        TextRenderer.MeasureText(text, Font, Size.Empty, textFlags).Width;

    protected override void OnPaint(PaintEventArgs e)
    {
        var graphics = e.Graphics;
        graphics.Clear(Palette.Surface);
        var top = LogicalToDeviceUnits(lift);
        var radius = LogicalToDeviceUnits(corner);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (joined)
        {
            // Half a pixel in, so the one pixel edge lands on whole pixels rather than across two.
            using var card = Card(0.5f, top + 0.5f, Width - 0.5f, Height, radius, true);
            using var fill = new SolidBrush(Palette.Background);
            graphics.FillPath(fill, card);
            using var outline = Card(0.5f, top + 0.5f, Width - 0.5f, Height, radius, false);
            using var pen = new Pen(Palette.Border);
            graphics.DrawPath(pen, outline);
        }
        else
        {
            if (hovered)
            {
                using var shape = Card(0.5f, top + 0.5f, Width - 0.5f, Height - top / 2f, radius, true);
                using var fill = new SolidBrush(Palette.Chip);
                graphics.FillPath(fill, shape);
            }

            // The header's line along its bottom, which carries on under a tab that is not joined.
            using var line = new SolidBrush(Palette.Border);
            graphics.SmoothingMode = SmoothingMode.None;
            graphics.FillRectangle(line, 0, Height - 1, Width, 1);
        }

        var body = new Rectangle(0, top, Width, Height - top);
        var left = LogicalToDeviceUnits(padding);
        var right = Width - left;
        if (tab.Attention)
        {
            var dot = LogicalToDeviceUnits(dotSize);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var brush = new SolidBrush(Attention(tab.Pane));
            graphics.FillEllipse(brush, left, body.Top + (body.Height - dot) / 2, dot, dot);
            left += dot + LogicalToDeviceUnits(dotGap);
        }

        var label = Math.Min(Measure(tab.Label), Math.Max(0, right - left));
        var name = active || hovered ? Palette.Text : Palette.Dim;
        TextRenderer.DrawText(graphics, tab.Label, Font, new Rectangle(left, body.Top, label, body.Height), name, textFlags | TextFormatFlags.EndEllipsis);
        left += label + LogicalToDeviceUnits(countGap);
        if (left < right)
        {
            TextRenderer.DrawText(graphics, tab.Count, Font, new Rectangle(left, body.Top, right - left, body.Height), Palette.Dim, textFlags | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>
    /// A tab's outline with rounded top corners, closed for a fill, or open along the bottom for the
    /// edge, which a joined tab must not draw where it meets its list.
    /// </summary>
    static GraphicsPath Card(float left, float top, float right, float bottom, float radius, bool closed)
    {
        var diameter = 2 * radius;
        var path = new GraphicsPath();
        path.AddLine(left, bottom, left, top + radius);
        path.AddArc(left, top, diameter, diameter, 180, 90);
        path.AddLine(left + radius, top, right - radius, top);
        path.AddArc(right - diameter, top, diameter, diameter, 270, 90);
        path.AddLine(right, top + radius, right, bottom);
        if (closed)
        {
            path.CloseFigure();
        }

        return path;
    }

    /// <summary>
    /// A failing build's red on the builds' tab, which is what marks it. The link colour on the pull
    /// requests', whose mark means a review is waiting: nothing there has broken, and red said it had.
    /// </summary>
    static Color Attention(Pane pane)
    {
        if (pane == Pane.Builds)
        {
            return Palette.Status(BuildStatus.Failed);
        }

        return Palette.ChipText;
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        hovered = false;
        Invalidate();
        base.OnMouseLeave(e);
    }
}
