/// <summary>
/// The header: what the page is about on the left and, on the builds page, the filter box on the
/// right. The box is pushed the session's text only while it does not have the focus, so a frame
/// never fights the typist, and it reports what was typed but not what was pushed, or every frame
/// would echo the text back as an edit.
/// <para>
/// The box is a bordered panel holding a borderless text box and the cross that empties it, rather
/// than a bordered text box: a native text box has no room of its own to put anything in, and a
/// cross drawn over one would sit on top of the text it is there to clear.
/// </para>
/// <para>
/// With two lists the counts are their tabs' rather than one line's: side by side, or the pull
/// requests' beside the builds' where the window is too narrow, each tab standing over its list.
/// </para>
/// </summary>
sealed class HeaderPanel : Panel
{
    const int gap = 10;
    const int boxWidth = 240;

    /// <summary>
    /// Between two tabs that stand together, narrower than the gap the header keeps at its edges,
    /// so the two read as one strip.
    /// </summary>
    const int tabSpacing = 2;

    /// <summary>
    /// The cross's cell, wide enough to aim at without taking the room the text needs.
    /// </summary>
    const int clearWidth = 20;

    const int boxPadding = 4;
    LiveLabel text;
    Panel box;
    TextBox search;
    FormsButton clear;
    bool searchShown = true;
    bool applying;
    bool searchChanged;
    TabButton buildsTab;
    TabButton pullRequestsTab;
    ToolTip tabTips = new();
    PaneArrangement arrangement = PaneArrangement.Single;
    Pane? clickedTab;

    public HeaderPanel()
    {
        Height = LogicalToDeviceUnits(40);
        BackColor = Palette.Surface;
        text = new()
        {
            Padding = DpiScale.Spacing(this, gap, 0, gap, 0),
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = Palette.Dim,
            BackColor = Palette.Surface,
            AutoEllipsis = true,
            UseMnemonic = false
        };
        box = new()
        {
            Width = LogicalToDeviceUnits(boxWidth),
            BackColor = Palette.Background,
            BorderStyle = BorderStyle.FixedSingle
        };
        search = new()
        {
            BackColor = Palette.Background,
            ForeColor = Palette.Text,
            BorderStyle = BorderStyle.None,
            PlaceholderText = "Filter"
        };
        clear = new()
        {
            // The multiplication sign rather than a heavier cross: it is in every face a head can
            // be running, where the crosses drawn for this are not.
            Text = "×",
            TextAlign = ContentAlignment.MiddleCenter,
            ForeColor = Palette.Dim,
            BackColor = Palette.Background,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            UseMnemonic = false,
            // Out of the tab order and never the focus it is given by being pressed: the box it
            // empties is where whoever pressed it is typing.
            TabStop = false,
            Visible = false
        };
        // As the filters page draws the cross that removes a filter: flat, no border of its own,
        // and no highlight behind it, so it reads as a mark inside the box rather than a button
        // beside the text.
        clear.FlatAppearance.BorderSize = 0;
        clear.FlatAppearance.MouseOverBackColor = Palette.Background;
        clear.FlatAppearance.MouseDownBackColor = Palette.Background;
        // Emptying the box is an edit like any other, so the session hears it through the same
        // drain that typing goes through.
        clear.Click += (_, _) =>
        {
            search.Clear();
            search.Focus();
        };
        clear.MouseEnter += (_, _) => clear.ForeColor = Palette.Text;
        clear.MouseLeave += (_, _) => clear.ForeColor = Palette.Dim;
        search.TextChanged += (_, _) =>
        {
            clear.Visible = search.Text.Length > 0;
            if (!applying)
            {
                searchChanged = true;
            }
        };
        box.Controls.Add(search);
        box.Controls.Add(clear);
        buildsTab = Tab();
        pullRequestsTab = Tab();
        Controls.Add(text);
        Controls.Add(box);
        Controls.Add(buildsTab);
        Controls.Add(pullRequestsTab);
        // Subscribed only now: the base constructor and the height set above resize the panel before
        // the box exists. The box's own size changes too, since a single line box takes the height of
        // its font, which it only learns once parented.
        Resize += (_, _) => Arrange();
        search.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    TabButton Tab()
    {
        var tab = new TabButton
        {
            Visible = false
        };
        tab.Click += (_, _) => clickedTab = tab.Tab.Pane;
        return tab;
    }

    public bool SearchFocused => search.Focused;

    /// <param name="summary">The builds page's counts, or a form's title.</param>
    /// <param name="filter">The filter box's text, or null for a page without the box.</param>
    /// <param name="panes">The tabs over two lists, or null where there is one.</param>
    public void Apply(string summary, string? filter, PaneLayout? panes = null)
    {
        text.Text = summary;
        var arrange = false;
        var shown = filter is not null;
        if (shown != searchShown)
        {
            searchShown = shown;
            box.Visible = shown;
            arrange = true;
        }

        var next = panes?.Arrangement ?? PaneArrangement.Single;
        if (next != arrangement)
        {
            arrangement = next;
            text.Visible = next == PaneArrangement.Single;
            buildsTab.Visible = next != PaneArrangement.Single;
            pullRequestsTab.Visible = next != PaneArrangement.Single;
            arrange = true;
            // The line along the bottom comes and goes with the tabs.
            Invalidate();
        }

        if (panes is not null)
        {
            arrange |= ApplyTab(buildsTab, panes, 0);
            arrange |= ApplyTab(pullRequestsTab, panes, 1);
        }

        if (arrange)
        {
            Arrange();
        }

        if (filter is not null &&
            !search.Focused &&
            search.Text != filter)
        {
            applying = true;
            search.Text = filter;
            applying = false;
        }
    }

    bool ApplyTab(TabButton button, PaneLayout panes, int index)
    {
        if (index >= panes.Tabs.Count)
        {
            return false;
        }

        var tab = panes.Tabs[index];
        var shown = tab.Pane == panes.Active;
        if (!button.Apply(tab, shown, shown || panes.Arrangement == PaneArrangement.Split))
        {
            return false;
        }

        tabTips.SetToolTip(button, tab.Tooltip);
        return true;
    }

    /// <summary>
    /// The list whose tab was clicked since the last drain, as the command that shows it, or None.
    /// </summary>
    public CommandKind DrainTab()
    {
        var pane = clickedTab;
        clickedTab = null;
        return pane switch
        {
            Pane.Builds => CommandKind.ShowBuildsPane,
            Pane.PullRequests => CommandKind.ShowPullRequestsPane,
            _ => CommandKind.None
        };
    }

    public void FocusSearch()
    {
        if (!searchShown)
        {
            return;
        }

        search.Focus();
        search.SelectAll();
    }

    /// <summary>
    /// Empties the box, reporting it as an edit. False when it was already empty, so Escape falls
    /// through to hiding the window only once there is no filter left to clear.
    /// </summary>
    public bool ClearSearch()
    {
        if (search.Text.Length == 0)
        {
            return false;
        }

        search.Clear();
        return true;
    }

    public string? DrainSearch()
    {
        if (!searchChanged)
        {
            return null;
        }

        searchChanged = false;
        return search.Text;
    }

    public void Retheme()
    {
        BackColor = Palette.Surface;
        text.ForeColor = Palette.Dim;
        text.BackColor = Palette.Surface;
        box.BackColor = Palette.Background;
        search.BackColor = Palette.Background;
        search.ForeColor = Palette.Text;
        clear.BackColor = Palette.Background;
        clear.ForeColor = Palette.Dim;
        buildsTab.Invalidate();
        pullRequestsTab.Invalidate();
    }

    /// <summary>
    /// Placed by hand rather than docked: a docked single line box keeps the height of its font and
    /// sits at the top of the header rather than centred in it.
    /// </summary>
    void Arrange()
    {
        var right = Width;
        if (searchShown)
        {
            var padding = LogicalToDeviceUnits(boxPadding);
            box.Height = search.Height + 2 * padding;
            box.Location = new(Width - box.Width - LogicalToDeviceUnits(gap), (Height - box.Height) / 2);
            var cross = LogicalToDeviceUnits(clearWidth);
            search.Bounds = new(padding, padding, Math.Max(0, box.ClientSize.Width - padding - cross), search.Height);
            clear.Bounds = new(box.ClientSize.Width - cross, 0, cross, box.ClientSize.Height);
            right = box.Left;
        }

        text.Bounds = new(0, 0, Math.Max(0, right), Height);
        if (arrangement == PaneArrangement.Single)
        {
            return;
        }

        var edge = LogicalToDeviceUnits(gap);
        if (arrangement == PaneArrangement.Split)
        {
            // Each over its own list, the builds' from the window's edge and the pull requests'
            // from the line between the two.
            var split = PanesPanel.SplitAt(this, Width);
            buildsTab.Bounds = new(edge, 0, Math.Clamp(buildsTab.Wanted, 0, Math.Max(0, split - 2 * edge)), Height);
            var start = split + edge;
            pullRequestsTab.Bounds = new(start, 0, Math.Clamp(pullRequestsTab.Wanted, 0, Math.Max(0, right - edge - start)), Height);
            return;
        }

        // Side by side from the left. Where both do not fit, the second gives way first, but
        // never below half, so the pull requests' tab is always there to click.
        var spacing = LogicalToDeviceUnits(tabSpacing);
        var available = Math.Max(0, right - 2 * edge - spacing);
        var first = Math.Min(buildsTab.Wanted, Math.Max(available / 2, available - pullRequestsTab.Wanted));
        var second = Math.Min(pullRequestsTab.Wanted, available - first);
        buildsTab.Bounds = new(edge, 0, first, Height);
        pullRequestsTab.Bounds = new(edge + first + spacing, 0, second, Height);
    }

    /// <summary>
    /// With tabs, a line along the bottom of the header, which a tab joined to its list breaks and
    /// any other carries on, as the line under a window's tabs does. Without them the header meets
    /// the rows as it always has.
    /// </summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (arrangement == PaneArrangement.Single)
        {
            return;
        }

        using var line = new SolidBrush(Palette.Border);
        e.Graphics.FillRectangle(line, 0, Height - 1, Width, 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tabTips.Dispose();
        }

        base.Dispose(disposing);
    }
}
