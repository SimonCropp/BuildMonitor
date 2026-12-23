/// <summary>
/// The builds page's body: the builds alone, one of the two lists behind the header's tabs, or both
/// side by side with a line between them, as <see cref="Screen.Panes"/> says. A hidden list is laid
/// out at the size the shown one has, so the rows the session is told fit are the rows either list
/// has, and a switch of tabs never shows a list sized for a window it was not in.
/// </summary>
sealed class PanesPanel : Panel
{
    /// <summary>
    /// The line between the lists, in logical pixels: the palette's border, as thin as the lines
    /// the rest of the window draws.
    /// </summary>
    const int dividerWidth = 1;

    ListPane builds = new(Pane.Builds);
    ListPane pullRequests = new(Pane.PullRequests);
    Panel divider;
    PaneArrangement arrangement = PaneArrangement.Single;
    Pane active = Pane.Builds;

    public PanesPanel()
    {
        BackColor = Palette.Background;
        divider = new()
        {
            BackColor = Palette.Border,
            Visible = false
        };
        pullRequests.Visible = false;
        Controls.Add(builds);
        Controls.Add(pullRequests);
        Controls.Add(divider);
        // Subscribed only now, as the header's is: the base constructor resizes the panel before
        // the lists exist.
        Resize += (_, _) => Arrange();
        Arrange();
    }

    public RowsCanvas BuildsCanvas => builds.Canvas;

    public RowsCanvas PullRequestsCanvas => pullRequests.Canvas;

    /// <summary>
    /// The rows that fit, which both lists share: side by side or behind tabs, each is as tall as
    /// the panel.
    /// </summary>
    public int VisibleRows => builds.Canvas.VisibleRows;

    /// <summary>
    /// Where the pull requests start across a split window <paramref name="width"/> wide, which is
    /// where the header puts their tab. Worked out by each from the one rule in
    /// <see cref="Panes.BuildsWidth"/>, as the two are as wide as the window, so the tab cannot
    /// stand over the wrong list.
    /// </summary>
    public static int SplitAt(Control control, int width)
    {
        var line = control.LogicalToDeviceUnits(dividerWidth);
        return Panes.BuildsWidth(width, line) + line;
    }

    public void Apply(Screen screen, BuildsPage page)
    {
        var layout = screen.Panes;
        var nextArrangement = layout?.Arrangement ?? PaneArrangement.Single;
        var nextActive = layout?.Active ?? Pane.Builds;
        if (nextArrangement != arrangement ||
            nextActive != active)
        {
            // Hiding a list that has the focus hands it to the next control in the tab order, the
            // filter box or a footer button that Enter then pressed, so a list that had the focus
            // passes it to the one taking over. The filter box keeps it: a switch made while typing
            // goes on filtering.
            var focused = ContainsFocus;
            arrangement = nextArrangement;
            active = nextActive;
            Arrange();
            if (focused)
            {
                Shown.Canvas.Focus();
            }
        }

        builds.Apply(page, screen.Menu is {Pane: Pane.Builds} ? screen.Menu : null);
        if (screen.PullRequests is { } list)
        {
            pullRequests.Apply(list, screen.Menu is {Pane: Pane.PullRequests} ? screen.Menu : null);
        }
        else
        {
            pullRequests.Canvas.CloseMenu();
        }
    }

    ListPane Shown
    {
        get
        {
            if (active == Pane.PullRequests &&
                arrangement != PaneArrangement.Single)
            {
                return pullRequests;
            }

            return builds;
        }
    }

    /// <summary>
    /// The input of a list that has some, the builds' first, or where the pointer rests where
    /// neither has. One list a frame, as <see cref="MonitorInput.Pane"/> names one, so a click in
    /// the other in the same frame waits for the next rather than being counted in the wrong rows.
    /// </summary>
    public MonitorInput Drain()
    {
        if (builds.Canvas.Pending)
        {
            return builds.Canvas.Drain();
        }

        if (pullRequests.Canvas.Pending ||
            pullRequests.Canvas.HoveringChip)
        {
            return pullRequests.Canvas.Drain();
        }

        return builds.Canvas.Drain();
    }

    public void Retheme()
    {
        BackColor = Palette.Background;
        divider.BackColor = Palette.Border;
        builds.Retheme();
        pullRequests.Retheme();
    }

    void Arrange()
    {
        var size = ClientSize;
        if (arrangement == PaneArrangement.Split)
        {
            var line = LogicalToDeviceUnits(dividerWidth);
            var split = SplitAt(this, size.Width);
            builds.SetBounds(0, 0, split - line, size.Height);
            divider.SetBounds(split - line, 0, line, size.Height);
            pullRequests.SetBounds(split, 0, Math.Max(0, size.Width - split), size.Height);
            builds.Visible = true;
            divider.Visible = true;
            pullRequests.Visible = true;
            return;
        }

        builds.SetBounds(0, 0, size.Width, size.Height);
        pullRequests.SetBounds(0, 0, size.Width, size.Height);
        divider.Visible = false;
        builds.Visible = Shown == builds;
        pullRequests.Visible = Shown == pullRequests;
    }
}
