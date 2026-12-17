/// <summary>
/// One list of the builds page, the builds or the pull requests: its rows and the scroll bar beside
/// them. Each list has its own, so two side by side scroll apart and a click is counted in the rows
/// of the list it landed in. With one bar for the window, dragging it beside the pull requests
/// scrolled the builds.
/// </summary>
sealed class ListPane : Panel
{
    PaletteScrollBar scrollBar;

    public ListPane(Pane pane)
    {
        BackColor = Palette.Background;
        Canvas = new()
        {
            Dock = DockStyle.Fill,
            Pane = pane
        };
        scrollBar = new(Palette.ScrollBar)
        {
            Dock = DockStyle.Right,
            Visible = false
        };
        scrollBar.Scrolled += _ => Canvas.ScrollTo = _.Value;
        Controls.Add(Canvas);
        Controls.Add(scrollBar);
    }

    public RowsCanvas Canvas { get; }

    public Pane Pane => Canvas.Pane;

    public void Apply(BuildsPage page, MenuOverlay? menu)
    {
        Canvas.Apply(page, menu);
        var visible = Math.Max(1, Canvas.VisibleRows);
        scrollBar.Visible = page.TotalRows > visible;
        if (scrollBar.Visible)
        {
            scrollBar.Apply(page.TotalRows, visible, page.ScrollTop);
        }
    }

    public void Retheme()
    {
        BackColor = Palette.Background;
        Canvas.Retheme();
    }
}
