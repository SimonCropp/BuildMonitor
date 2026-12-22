/// <summary>
/// A form page as real controls, one per <see cref="Field"/>, in the order of the fields. Rebuilt
/// only when the sequence of ids changes; otherwise values are pushed into controls that do not
/// have the focus, so a frame never fights the typist.
/// <para>
/// Matched to their fields by position rather than by id, as the other heads match theirs: an id
/// is not unique on a page, and the update page gives one to every line about the MCP servers.
/// Keyed by id, each of those lines but the last was left empty and still held its row.
/// </para>
/// <para>
/// It scrolls itself, by moving <see cref="content"/> under its own <see cref="PaletteScrollBar"/>:
/// the bar AutoScroll gives a panel is part of the panel's frame, so cannot be drawn by hand.
/// </para>
/// </summary>
sealed class FormPanel : Panel
{
    Panel content;
    TableLayoutPanel table;
    PaletteScrollBar scrollBar;

    /// <summary>
    /// The controls above exist. The base class lays the panel out before this constructor has made
    /// them, and asking each whether it was null read as always false, since none is annotated
    /// nullable: true of the panel once built, but not of the base class's layout.
    /// </summary>
    bool made;

    string? title;
    bool arranging;
    List<Control> controls = [];
    // Each control's field as its id and kind, which is what the focus is found again by.
    List<string> keys = [];
    List<FieldChange> changes = [];
    string? clickedField;
    string signature = "";
    bool applying;

    public FormPanel()
    {
        BackColor = Palette.Background;
        scrollBar = new(Palette.ScrollBar)
        {
            Visible = false
        };
        scrollBar.Scrolled += Scrolled;
        content = new()
        {
            BackColor = Palette.Background
        };
        table = new()
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 2,
            BackColor = Palette.Background
        };
        // Before anything below can lay the panel out, as the three being there always allowed.
        made = true;
        table.ColumnStyles.Add(new(SizeType.AutoSize));
        table.ColumnStyles.Add(new(SizeType.Percent, 100));
        table.SizeChanged += (_, _) => Arrange();
        content.Controls.Add(table);
        Controls.Add(content);
        Controls.Add(scrollBar);
    }

    int Inset => LogicalToDeviceUnits(12);

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Arrange();
    }

    /// <summary>
    /// The fields over the whole width, or beside the bar where they are taller than the panel. Not
    /// while a page is being applied: its labels have yet to be given their text, and the height
    /// they add up to until then would pull the page back towards its top.
    /// </summary>
    void Arrange()
    {
        if (!made ||
            arranging ||
            applying)
        {
            return;
        }

        arranging = true;
        try
        {
            var inset = Inset;
            var room = Math.Max(0, Width - 2 * inset);
            SizeContent(room);
            var overflows = table.Height + 2 * inset > Height;
            if (overflows)
            {
                // Narrower, its labels may wrap and make it taller still
                SizeContent(Math.Max(0, room - scrollBar.Width));
            }

            scrollBar.SmallChange = LogicalToDeviceUnits(40);
            scrollBar.Apply(table.Height + 2 * inset, Height, scrollBar.Value);
            scrollBar.SetBounds(Width - scrollBar.Width, 0, scrollBar.Width, Height);
            scrollBar.Visible = overflows;
            content.Location = new(inset, inset - scrollBar.Value);
        }
        finally
        {
            arranging = false;
        }
    }

    /// <summary>
    /// A line or a page as a field or a run of whole fields, through <see cref="FormScroll"/>, rather
    /// than the bar's own pixels, which cut a field in half at the edge.
    /// </summary>
    void Scrolled(ScrollMove move)
    {
        if (move.Kind != ScrollKind.Position)
        {
            var inset = Inset;
            var target = FormScroll.Target(move, inset - content.Top, table.GetRowHeights(), Height - 2 * inset);
            scrollBar.Apply(table.Height + 2 * inset, Height, target);
        }

        ScrollContent();
    }

    /// <summary>
    /// Moves the fields to where the bar is, and nothing else. A move lays the panel out, which would
    /// size every field again for each step of the wheel, when none of them has changed.
    /// </summary>
    void ScrollContent()
    {
        arranging = true;
        try
        {
            content.Location = new(Inset, Inset - scrollBar.Value);
        }
        finally
        {
            arranging = false;
        }
    }

    void SizeContent(int width)
    {
        content.Width = width;
        content.PerformLayout();
        content.Height = table.Height;
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        // From any field: one with no use for the wheel passes it to what it sits on.
        if (scrollBar.Visible)
        {
            scrollBar.Wheel(e.Delta);
            if (e is HandledMouseEventArgs handled)
            {
                handled.Handled = true;
            }
        }

        base.OnMouseWheel(e);
    }

    /// <summary>
    /// Scrolls to a field the focus moves to, so tabbing never leaves it on one that is out of
    /// sight.
    /// </summary>
    void Reveal(Control control)
    {
        if (applying ||
            !scrollBar.Visible)
        {
            return;
        }

        var top = 0;
        for (var current = control; current is not null && current != this; current = current.Parent)
        {
            top += current.Top;
        }

        var bottom = top + control.Height;
        var value = scrollBar.Value;
        if (top < 0)
        {
            value += top - Inset;
        }
        else if (bottom > Height)
        {
            value += bottom - Height + Inset;
        }
        else
        {
            return;
        }

        scrollBar.Apply(table.Height + 2 * Inset, Height, value);
        ScrollContent();
    }

    void RevealOnEnter(Control control)
    {
        if (control.Controls.Count == 0)
        {
            control.Enter += (_, _) => Reveal(control);
        }

        foreach (Control child in control.Controls)
        {
            RevealOnEnter(child);
        }
    }

    public void Apply(FormPage form)
    {
        var next = string.Join('|', form.Fields.Select(Key));
        FormFocus? focus = null;
        applying = true;
        try
        {
            if (next != signature)
            {
                signature = next;
                // Only on the same page: another page's field with the same id is not the one the
                // typist was in.
                if (title == form.Title)
                {
                    focus = FocusedField();
                }

                Rebuild(form);
            }

            foreach (var (control, field) in controls.Zip(form.Fields))
            {
                Update(control, field);
            }
        }
        finally
        {
            applying = false;
        }

        // Another page starts at its top, where one that only gained or lost a field stays put
        if (title != form.Title)
        {
            title = form.Title;
            scrollBar.Apply(0, 1, 0);
        }

        Arrange();
        // After the values are in, since a box with the focus is never written to, and after the
        // page is arranged, so the field is scrolled to where it now is.
        if (focus is not null)
        {
            Refocus(focus);
        }
    }

    static string Key(Field field) =>
        $"{field.Id}:{field.Kind}";

    /// <summary>
    /// The field with the focus, if one has it. Taken before a rebuild, which disposes the control
    /// that has it: user32 then hands the focus on down the tab order, past the page to the first
    /// footer button. The keystroke that cleared a field's error rebuilt the page, as the error's
    /// line goes, so the rest of what was typed was lost and Enter pressed Save with half a value.
    /// </summary>
    FormFocus? FocusedField()
    {
        var index = controls.FindIndex(_ => _.ContainsFocus);
        if (index < 0)
        {
            return null;
        }

        var leaves = Leaves(controls[index]).ToList();
        var leaf = leaves.FindIndex(_ => _.Focused);
        if (leaf < 0)
        {
            return null;
        }

        var key = keys[index];
        var occurrence = keys.Take(index).Count(_ => _ == key);
        if (leaves[leaf] is TextBox box)
        {
            return new(key, occurrence, leaf, box.SelectionStart, box.SelectionLength);
        }

        return new(key, occurrence, leaf, 0, 0);
    }

    /// <summary>
    /// Gives the focus back to the field that had it before the rebuild, with its caret where it was.
    /// </summary>
    void Refocus(FormFocus focus)
    {
        var index = -1;
        var seen = 0;
        for (var position = 0; position < keys.Count; position++)
        {
            if (keys[position] != focus.Key)
            {
                continue;
            }

            if (seen == focus.Occurrence)
            {
                index = position;
                break;
            }

            seen++;
        }

        if (index < 0)
        {
            return;
        }

        var leaf = Leaves(controls[index]).ElementAtOrDefault(focus.Leaf);
        if (leaf is null ||
            !leaf.Focus())
        {
            return;
        }

        if (leaf is TextBox box)
        {
            var start = Math.Min(focus.SelectionStart, box.TextLength);
            box.Select(start, Math.Min(focus.SelectionLength, box.TextLength - start));
        }
    }

    /// <summary>
    /// The controls of a field that can hold the focus: the control itself, or for a box with a
    /// note or a button beside it, each of those.
    /// </summary>
    static IEnumerable<Control> Leaves(Control control)
    {
        if (control.Controls.Count == 0)
        {
            yield return control;
            yield break;
        }

        foreach (Control child in control.Controls)
        {
            foreach (var leaf in Leaves(child))
            {
                yield return leaf;
            }
        }
    }

    /// <summary>
    /// Every field control holds its colours, so the next <see cref="Apply"/> rebuilds them all.
    /// </summary>
    public void Retheme()
    {
        BackColor = Palette.Background;
        content.BackColor = Palette.Background;
        table.BackColor = Palette.Background;
        signature = "";
    }

    void Rebuild(FormPage form)
    {
        table.SuspendLayout();
        // A snapshot: disposing a control removes it from table.Controls.
        foreach (var control in table.Controls.Cast<Control>().ToList())
        {
            control.Dispose();
        }

        table.Controls.Clear();
        table.RowStyles.Clear();
        table.RowCount = 0;
        controls.Clear();
        keys.Clear();
        var row = 0;
        foreach (var field in form.Fields)
        {
            keys.Add(Key(field));
            var (label, control) = Create(field);
            table.RowStyles.Add(new(SizeType.AutoSize));
            if (label is null)
            {
                table.Controls.Add(control, 0, row);
                table.SetColumnSpan(control, 2);
            }
            else
            {
                table.Controls.Add(label, 0, row);
                table.Controls.Add(control, 1, row);
            }

            RevealOnEnter(control);
            controls.Add(control);
            row++;
        }

        table.RowCount = row;
        table.ResumeLayout();
    }

    (Control? Label, Control Control) Create(Field field)
    {
        switch (field.Kind)
        {
            case FieldKind.Checkbox:
            {
                var box = new CheckBox
                {
                    Text = field.Label,
                    AutoSize = true,
                    ForeColor = Palette.Text,
                    Margin = DpiScale.Spacing(this, 3, 6, 3, 6)
                };
                box.CheckedChanged += (_, _) => Changed(field.Id, box.Checked ? "true" : "false");
                return (null, box);
            }
            case FieldKind.Text:
            case FieldKind.Password:
            case FieldKind.Number:
            {
                var text = new TextBox
                {
                    Width = LogicalToDeviceUnits(field.Kind == FieldKind.Number ? 90 : 420),
                    BackColor = Palette.Surface,
                    ForeColor = Palette.Text,
                    BorderStyle = BorderStyle.FixedSingle,
                    UseSystemPasswordChar = field.Kind == FieldKind.Password,
                    PlaceholderText = field.Hint ?? "",
                    Margin = DpiScale.Spacing(this, 3, 4, 3, 4)
                };
                text.TextChanged += (_, _) => Changed(field.Id, text.Text);
                if (field.Note is null)
                {
                    return (Label(field.Label), text);
                }

                // The box first, so Update reaches it through the same case the directory's panel
                // goes through.
                return (Label(field.Label), Beside(text, field.Note));
            }
            case FieldKind.Select:
            {
                var select = new SelectControl
                {
                    Margin = DpiScale.Spacing(this, 3, 4, 3, 4)
                };
                if (field.Options is { } options)
                {
                    select.Options = options;
                }

                select.ValueChanged += (_, _) => Changed(field.Id, select.Value);
                return (Label(field.Label), select);
            }
            case FieldKind.Button:
            {
                var button = new ThemedButton
                {
                    Text = field.Label,
                    Margin = DpiScale.Spacing(this, 3, 8, 3, 8)
                };
                button.Click += (_, _) => clickedField = field.Id;
                return (null, button);
            }
            case FieldKind.Link:
            {
                var link = new LinkLabel
                {
                    Text = field.Label,
                    AutoSize = true,
                    LinkColor = Palette.ChipText,
                    ActiveLinkColor = Palette.Text,
                    Margin = DpiScale.Spacing(this, 3, 6, 3, 6)
                };
                link.LinkClicked += (_, _) => clickedField = field.Id;
                return (null, link);
            }
            case FieldKind.EditRow:
            {
                var row = new EditRowLink
                {
                    Margin = DpiScale.Spacing(this, 3, 6, 3, 6)
                };
                row.LinkClicked += (_, _) => clickedField = field.Id;
                return (null, row);
            }
            case FieldKind.Directory:
            {
                var panel = new FlowLayoutPanel
                {
                    AutoSize = true,
                    WrapContents = false,
                    Margin = DpiScale.Spacing(this, 3, 2, 3, 2),
                    BackColor = Palette.Background
                };
                var path = new TextBox
                {
                    Width = LogicalToDeviceUnits(420),
                    BackColor = Palette.Surface,
                    ForeColor = Palette.Text,
                    BorderStyle = BorderStyle.FixedSingle,
                    PlaceholderText = field.Hint ?? "",
                    Margin = DpiScale.Spacing(this, 0, 4, 8, 4)
                };
                path.TextChanged += (_, _) => Changed(field.Id, path.Text);
                var browse = new ThemedButton
                {
                    Text = "Browse",
                    Margin = DpiScale.Spacing(this, 0, 2, 0, 2)
                };
                // The whole field is the click target: a Directory reports edits from its box and
                // a click from its button, so the applier needs no id of its own for the button.
                browse.Click += (_, _) => clickedField = field.Id;
                panel.Controls.Add(path);
                panel.Controls.Add(browse);
                if (field.Note is not null)
                {
                    browse.Margin = DpiScale.Spacing(this, 0, 2, 8, 2);
                    panel.Controls.Add(Note(field.Note));
                }

                return (Label(field.Label), panel);
            }
            case FieldKind.ListRow:
            {
                var panel = new FlowLayoutPanel
                {
                    AutoSize = true,
                    WrapContents = false,
                    Margin = DpiScale.Spacing(this, 3, 2, 3, 2),
                    BackColor = Palette.Background
                };
                var text = new FormsLabel
                {
                    AutoSize = true,
                    ForeColor = Palette.Text,
                    Margin = DpiScale.Spacing(this, 0, 6, 8, 0)
                };
                var remove = new FormsButton
                {
                    Text = "✕",
                    AutoSize = false,
                    Size = LogicalToDeviceUnits(new Size(28, 26)),
                    Margin = DpiScale.Spacing(this, 0, 2, 0, 0),
                    FlatStyle = FlatStyle.Flat,
                    ForeColor = Palette.Dim,
                    BackColor = Palette.Background
                };
                remove.FlatAppearance.BorderSize = 0;
                remove.Click += (_, _) => clickedField = field.Id;
                panel.Controls.Add(text);
                panel.Controls.Add(remove);
                return (null, panel);
            }
            default:
            {
                var label = new FormsLabel
                {
                    AutoSize = true,
                    MaximumSize = new(LogicalToDeviceUnits(900), 0),
                    ForeColor = field.Id == "error" ? Palette.Error : Palette.Text,
                    Margin = DpiScale.Spacing(this, 3, 6, 3, 6)
                };
                if (IsHeading(field))
                {
                    // Bold, and apart from the field above: in the colour of a checkbox's text, a
                    // heading read as one more checkbox that had lost its box.
                    var bold = new Font(Font, FontStyle.Bold);
                    label.Font = bold;
                    label.Disposed += (_, _) => bold.Dispose();
                    label.Margin = DpiScale.Spacing(this, 3, 14, 3, 4);
                }

                return (null, label);
            }
        }
    }

    /// <summary>
    /// A label alone, over the fields below it.
    /// </summary>
    static bool IsHeading(Field field) =>
        field is { Kind: FieldKind.Label, Label.Length: > 0, Value.Length: 0 };

    FormsLabel Label(string text) =>
        new()
        {
            Text = text,
            AutoSize = true,
            ForeColor = Palette.Dim,
            Margin = DpiScale.Spacing(this, 3, 8, 12, 3),
            Anchor = AnchorStyles.Left
        };

    /// <summary>
    /// A box with its note to the right of it. Beside rather than under, so the sentence reads as
    /// belonging to that field rather than to the one below it.
    /// </summary>
    FlowLayoutPanel Beside(Control box, string note)
    {
        var panel = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            Margin = DpiScale.Spacing(this, 3, 2, 3, 2),
            BackColor = Palette.Background
        };
        box.Margin = DpiScale.Spacing(this, 0, 2, 8, 2);
        panel.Controls.Add(box);
        panel.Controls.Add(Note(note));
        return panel;
    }

    /// <summary>
    /// The note itself, wrapped rather than cut short: it is read whatever the box holds.
    /// </summary>
    FormsLabel Note(string note) =>
        new()
        {
            Text = note,
            AutoSize = true,
            MaximumSize = new(LogicalToDeviceUnits(420), 0),
            ForeColor = Palette.Dim,
            Margin = DpiScale.Spacing(this, 0, 6, 0, 2)
        };

    static void Update(Control control, Field field)
    {
        control.Enabled = field.Enabled || control is FormsLabel or LinkLabel;
        switch (control)
        {
            case CheckBox box:
                if (!box.Focused)
                {
                    box.Checked = field.Value == "true";
                }

                break;
            case TextBox text:
                if (!text.Focused &&
                    text.Text != field.Value)
                {
                    text.Text = field.Value;
                }

                break;
            case SelectControl select:
                // The choices can change while the page stands: the apps a triage prompt can go to
                // are found after the options page opens, and were missing from it on every visit.
                if (field.Options is { } options &&
                    !select.Options.SequenceEqual(options))
                {
                    select.Options = options;
                }

                select.Value = field.Value;
                break;
            case EditRowLink row:
                row.Text = field.Label.Length == 0 ? field.Value : $"{field.Label}: {field.Value}";
                break;
            case FlowLayoutPanel panel when panel.Controls[0] is TextBox path:
                if (!path.Focused &&
                    path.Text != field.Value)
                {
                    path.Text = field.Value;
                }

                break;
            case FlowLayoutPanel panel when panel.Controls[0] is FormsLabel text:
                text.Text = field.Label.Length == 0 ? field.Value : $"{field.Label}: {field.Value}";
                break;
            case LinkLabel link:
                link.Text = field.Label;
                break;
            case FormsLabel label:
                // A heading without the colon, which made it read as a field missing its value.
                label.Text = field switch
                {
                    { Label.Length: 0 } => field.Value,
                    _ when IsHeading(field) => field.Label,
                    _ => $"{field.Label}: {field.Value}"
                };
                break;
        }
    }

    void Changed(string id, string value)
    {
        if (!applying)
        {
            changes.Add(new(id, value));
        }
    }

    public IReadOnlyList<FieldChange>? DrainChanges()
    {
        if (changes.Count == 0)
        {
            return null;
        }

        var drained = changes;
        changes = [];
        return drained;
    }

    public string? DrainClickedField()
    {
        var field = clickedField;
        clickedField = null;
        return field;
    }
}
