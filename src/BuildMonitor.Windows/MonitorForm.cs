/// <summary>
/// The one window. Header, a body that is either the owner drawn lists or the form controls,
/// a footer of real buttons and a status label. Closing hides, as <see cref="HeadForm"/> has it:
/// only <see cref="HeadForm.CloseForReal"/> lets it go, which the exit path calls.
/// </summary>
sealed class MonitorForm : HeadForm
{
    /// <summary>
    /// Every letter once, which is what an average character's width is taken over, as Windows
    /// takes a dialog's. One character alone would count the window in that character, wide or
    /// narrow, where the rows hold text of every width.
    /// </summary>
    const string averageSample = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

    readonly HeaderPanel header;
    readonly PanesPanel panes;
    readonly FormPanel formPanel;
    readonly FooterPanel footer;
    Screen? last;
    // A key pressed since the last drain, for the list that has the keyboard.
    CommandKind key;
    double characterWidth;

    public MonitorForm(string title, int width, int height, WindowPlacement? placement = null) :
        base(title, new(width, height), placement)
    {
        Icon = Icons.Window;
        BackColor = Palette.Background;
        ForeColor = Palette.Text;
        MinimumSize = LogicalToDeviceUnits(new Size(560, 320));

        DoubleBuffered = true;
        KeyPreview = true;
        Font = new("Segoe UI", 11f);

        header = new()
        {
            Dock = DockStyle.Top
        };
        footer = new()
        {
            Dock = DockStyle.Bottom
        };
        panes = new()
        {
            Dock = DockStyle.Fill
        };
        formPanel = new()
        {
            Dock = DockStyle.Fill,
            Visible = false
        };

        Controls.Add(panes);
        Controls.Add(formPanel);
        Controls.Add(footer);
        Controls.Add(header);
        KeyDown += OnKeyDown;
    }

    void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (formPanel.Visible &&
            ActiveControl is TextBox or SelectControl &&
            e.KeyCode != Keys.Escape)
        {
            return;
        }

        if (!formPanel.Visible &&
            e is { Control: true, KeyCode: Keys.F })
        {
            header.FocusSearch();
            Handled(e);
            return;
        }

        // The filter box keeps what editing needs: letters, Home, End and the clipboard. The keys
        // that move through the rows still reach them, so a filter can be typed and its match opened
        // without leaving the box, and Escape empties a box with text in it before it hides.
        if (header.SearchFocused)
        {
            if (e.KeyCode == Keys.Escape &&
                header.ClearSearch())
            {
                Handled(e);
                return;
            }

            // The list keys too, which a text box has no use for, so a filter typed into the box
            // can be read in either list without leaving it.
            if (e.KeyCode is not (Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Enter or Keys.Escape or Keys.F5) &&
                e is not { Control: true, KeyCode: Keys.Q or Keys.D1 or Keys.D2 })
            {
                return;
            }
        }

        var command = Command(e.KeyCode, e.Control, e.Shift, formPanel.Visible);
        if (command == CommandKind.None)
        {
            return;
        }

        key = command;
        Handled(e);
    }

    /// <summary>
    /// Control and Tab, which every tabbed window switches its tabs with. Tab is a dialog key, so
    /// user32 takes it to move the focus before any KeyDown hears it, and it is caught here first.
    /// </summary>
    protected override bool ProcessCmdKey(ref System.Windows.Forms.Message msg, Keys keyData)
    {
        if ((keyData & Keys.KeyCode) == Keys.Tab)
        {
            var command = Command(Keys.Tab, (keyData & Keys.Control) != 0, (keyData & Keys.Shift) != 0, formPanel.Visible);
            if (command != CommandKind.None)
            {
                key = command;
                return true;
            }
        }

        return base.ProcessCmdKey(ref msg, keyData);
    }

    /// <summary>
    /// The command a key asks for, on a form page or the builds page, or None. Apart from the
    /// handler, which also has the focus to weigh, so the keymap can be tested without a window.
    /// </summary>
    public static CommandKind Command(Keys key, bool control, bool shift, bool form) =>
        key switch
        {
            // Shift and an arrow picks out rows as it goes, as it does in Explorer's lists.
            Keys.Up when shift && !form => CommandKind.ExtendUp,
            Keys.Down when shift && !form => CommandKind.ExtendDown,
            Keys.Up => CommandKind.PreviousRow,
            Keys.Down => CommandKind.NextRow,
            Keys.PageUp => CommandKind.PageUp,
            Keys.PageDown => CommandKind.PageDown,
            Keys.Home => CommandKind.ScrollHome,
            Keys.End => CommandKind.ScrollEnd,
            Keys.Enter when !form => CommandKind.OpenBuild,
            // With Control, as every key that changes a service's builds is: R alone, typed into
            // the rows by someone who took the filter box to have the keyboard, reran the build.
            Keys.R when control && !form => CommandKind.Retry,
            Keys.OemPeriod when control && !form => CommandKind.Cancel,
            Keys.L when control && !form => CommandKind.CopyLog,
            Keys.T when control && !form => CommandKind.Triage,
            Keys.F10 when shift && !form => CommandKind.OpenMenu,
            Keys.Apps when !form => CommandKind.OpenMenu,
            Keys.C when control && !form => CommandKind.CopyBuildUrl,
            // Never reached from the filter box, which keeps Control and A to select its text.
            Keys.A when control && !form => CommandKind.SelectAll,
            // Both ways round to the other list, as there are only two.
            Keys.Tab when control && !form => CommandKind.NextPane,
            Keys.D1 when control && !form => CommandKind.ShowBuildsPane,
            Keys.D2 when control && !form => CommandKind.ShowPullRequestsPane,
            Keys.F5 => CommandKind.Refresh,
            Keys.Escape when form => CommandKind.CancelForm,
            Keys.Escape => CommandKind.Hide,
            Keys.Q when control => CommandKind.Quit,
            _ => CommandKind.None
        };

    static void Handled(KeyEventArgs e)
    {
        e.Handled = true;
        e.SuppressKeyPress = true;
    }

    /// <summary>
    /// One frame of the loop, for <see cref="HeadForm.ModalFrame"/> to run while user32 holds the
    /// thread in a modal loop of its own. See <see cref="ILoopHooks.Frame"/>.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<Screen>? Frame
    {
        get;
        set
        {
            field = value;
            ModalFrame = value is null ? null : ModalStep;
        }
    }

    void ModalStep()
    {
        if (Frame is { } frame)
        {
            Apply(frame());
        }
    }

    public void Apply(Screen screen)
    {
        if (ReferenceEquals(last, screen) ||
            (last is not null && last == screen))
        {
            return;
        }

        last = screen;
        if (Palette.Use(screen.Theme))
        {
            Retheme();
        }

        header.Apply(screen.Builds?.Header ?? screen.Form?.Title ?? "", screen.Builds?.Search, screen.Builds is null ? null : screen.Panes);
        if (screen.Builds is { } builds)
        {
            formPanel.Visible = false;
            panes.Visible = true;
            panes.Apply(screen, builds);
        }
        else if (screen.Form is { } form)
        {
            panes.Visible = false;
            formPanel.Visible = true;
            formPanel.Apply(form);
        }

        footer.Apply(screen.Buttons, screen.Status);
    }

    /// <summary>
    /// Pushes the palette into every control that copied a colour when it was made. Without this
    /// a theme change on save would leave the header, footer and form controls in the old theme
    /// until a restart.
    /// </summary>
    void Retheme()
    {
        BackColor = Palette.Background;
        ForeColor = Palette.Text;
        header.Retheme();
        panes.Retheme();
        footer.Retheme();
        formPanel.Retheme();
        Invalidate(true);
    }

    /// <summary>
    /// The window's width in average characters of the rows' font, which is what the session
    /// decides between tabs and the two lists side by side by. Measured again once the font
    /// changes, as it does on a move to a display of another scale, where a width kept from before
    /// counted the same window in characters of the wrong size.
    /// </summary>
    public int Columns
    {
        get
        {
            if (characterWidth <= 0)
            {
                var sample = TextRenderer.MeasureText(averageSample, Font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                characterWidth = Math.Max(1d, sample.Width / (double) averageSample.Length);
            }

            return Math.Max(1, (int) (ClientSize.Width / characterWidth));
        }
    }

    protected override void OnFontChanged(EventArgs e)
    {
        characterWidth = 0;
        base.OnFontChanged(e);
    }

    public MonitorInput Drain()
    {
        var drained = panes.Drain();
        var tab = header.DrainTab();
        var pressed = key;
        key = CommandKind.None;
        if (pressed == CommandKind.None)
        {
            pressed = tab;
        }

        if (pressed == CommandKind.None)
        {
            pressed = drained.Key;
        }

        var minimized = WindowState == FormWindowState.Minimized;
        var input = drained with
        {
            Key = footer.DrainStatusClicked() ? CommandKind.CopyStatus : pressed,
            ClickedButton = footer.DrainClickedButton(),
            FieldChanges = formPanel.DrainChanges(),
            ClickedField = formPanel.DrainClickedField(),
            Search = header.DrainSearch(),
            CloseRequested = TakeCloseRequest(),
            Placement = TakeSettled(),
            Minimized = minimized,
            // None while minimized, which the session takes as no size to resize to. A minimized
            // window's client area is empty, so it counted as one column: a window wide enough for
            // the two lists side by side went to tabs, and came back from the taskbar showing them.
            Columns = minimized ? 0 : Columns,
            Rows = Math.Max(1, panes.VisibleRows) + ScreenBuilder.Chrome
        };
        return input;
    }
}
