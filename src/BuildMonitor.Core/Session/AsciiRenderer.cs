/// <summary>
/// Renders a <see cref="Screen"/> as a fixed width character grid. Pure ASCII so the verified
/// files review as ordinary text diffs, and deterministic on every platform, which is what lets
/// the screen tests run everywhere rather than only where a desktop exists.
/// </summary>
static class AsciiRenderer
{
    const int barWidth = 10;
    // As wide as the longest timing text, so a countdown that passes an hour or a wait that passes
    // a day is not cut short here while the pixel heads, sized from the same texts, draw it whole.
    static int timingWidth = Progress.Widest.Max(_ => _.Length);
    const int providerWidth = 8;
    const int minimumName = 8;
    const int minimumDetail = 12;
    // Past this a long pipeline or branch is cut short rather than pushing every row's chips into
    // the drop down.
    const int maximumDetail = 40;
    // Past this a long name is cut short.
    const int maximumAuthor = 20;
    const string overflow = "[...]";
    // The chips cell is this wide while there is room, so the columns before it do not move as
    // builds gain and lose chips.
    const string widestChips = "PR 9999 [Retry] [Log] [Open dir] [Triage]";
    // Inside the filter box's brackets.
    const int searchWidth = 16;
    // The cross that empties the filter box, drawn only while there is something to empty.
    const string clearSearch = "[x]";
    // A member's first cell, indented by the width of the arrow its group is drawn behind, so the
    // rows under a group read as under it.
    const int indent = 4;
    // Beside a Directory field's box, where every head draws the button that asks for a folder.
    const string browse = " [ Browse ]";
    // Between the two lists of a split window, and the border's mark where it crosses one.
    const string divider = " | ";
    // A pull request's row has no bar, an age for its timing, and at most two chips, its prompt and
    // its checkout, so its columns are sized for those rather than for a build's.
    const string widestPullRequestChips = "[Review] [Open dir]";

    public static string Render(Screen screen)
    {
        var columns = Math.Max(40, screen.Columns);
        var inner = columns - 4;
        var builder = new StringBuilder();
        var border = $"+{new string('-', columns - 2)}+";
        var split = screen is {Panes.Arrangement: PaneArrangement.Split, PullRequests: not null};
        // The builds' share of a split window, and the pull requests' after the divider.
        var left = split ? Panes.BuildsWidth(inner, divider.Length) : inner;
        var right = inner - divider.Length - left;
        // Each border inside the window crosses the divider, so the two lists read as two boxes.
        var crossed = split ? Crossed(border, left) : border;
        builder.Append(border).Append('\n');
        builder.Append(HeaderLine(screen, columns, inner, left, right)).Append('\n');
        builder.Append(crossed).Append('\n');

        var body = Math.Max(1, screen.Rows - ScreenBuilder.Chrome);
        if (split)
        {
            var builds = BuildsLines(screen.Builds!, left, BuildsShape());
            var pullRequests = BuildsLines(screen.PullRequests!, right, PullRequestShape());
            for (var index = 0; index < body; index++)
            {
                var buildsLine = index < builds.Count ? builds[index] : "";
                var pullRequestLine = index < pullRequests.Count ? pullRequests[index] : "";
                builder.Append($"| {Fit(buildsLine, left)}{divider}{Fit(pullRequestLine, right)} |").Append('\n');
            }
        }
        else
        {
            var lines = Shown(screen) switch
            {
                (Pane.PullRequests, { } page) => BuildsLines(page, inner, PullRequestShape()),
                (_, { } page) => BuildsLines(page, inner, BuildsShape()),
                _ => FormLines(screen.Form!, inner)
            };
            for (var index = 0; index < body; index++)
            {
                builder.Append(Full(index < lines.Count ? lines[index] : "", columns)).Append('\n');
            }
        }

        builder.Append(crossed).Append('\n');
        builder.Append(Full(Justify(Buttons(screen), screen.Status, inner), columns)).Append('\n');
        builder.Append(border);
        var text = Overlay(builder.ToString(), screen, split ? left : -1);
        // The kind before the words, as the tray line puts its icon before its tooltip: which icon a
        // balloon pops with is as much of what the user sees as what it says.
        var notification = screen.Notification is null
            ? ""
            : $"\nnotify: {screen.Notification.Kind} \"{screen.Notification.Title}\" \"{screen.Notification.Message}\"";
        return $"{text}\n{Tray(screen.Tray)}{notification}";
    }

    /// <summary>
    /// The list a window with one list's width draws, and its page: the pull requests where their
    /// tab is the one shown, the builds otherwise, and no page on a form.
    /// </summary>
    static (Pane Pane, BuildsPage? Page) Shown(Screen screen)
    {
        if (screen is {Panes.Active: Pane.PullRequests, PullRequests: { } pullRequests})
        {
            return (Pane.PullRequests, pullRequests);
        }

        return (Pane.Builds, screen.Builds);
    }

    /// <summary>
    /// The line under the top border. With the builds alone, the title and then what
    /// <see cref="Subtitle"/> says. Behind tabs, the tab strip takes the title's place, and the
    /// counts move into the tabs. Side by side, each list's tab sits over it, the filter box over
    /// the pull requests at the right, where it sits in every other arrangement.
    /// </summary>
    static string HeaderLine(Screen screen, int columns, int inner, int left, int right)
    {
        if (screen is not {Panes: { } panes, Builds: { } builds})
        {
            return Full(Justify(screen.Title, Subtitle(screen), inner), columns);
        }

        var filter = Filter(builds);
        if (panes.Arrangement == PaneArrangement.Split)
        {
            var pullRequestTab = Tab(panes, Pane.PullRequests);
            return $"| {Fit(Tab(panes, Pane.Builds), left)}{divider}{Justify(pullRequestTab, filter, right)} |";
        }

        var strip = string.Join(' ', panes.Tabs.Select(_ => Tab(panes, _.Pane)));
        return Full(Justify(strip, filter, inner), columns);
    }

    /// <summary>
    /// A list's tab, its name and its counts: starred where it is the one shown or the one with the
    /// keyboard, which the pixel heads draw as the raised tab.
    /// </summary>
    static string Tab(PaneLayout panes, Pane pane)
    {
        var tab = panes.Tabs.First(_ => _.Pane == pane);
        var marker = panes.Active == pane ? "*" : "";
        return $"[{marker}{tab.Label}: {tab.Count}{marker}]";
    }

    /// <summary>
    /// The border, with the divider's mark where it crosses it.
    /// </summary>
    static string Crossed(string border, int left)
    {
        var chars = border.ToCharArray();
        chars[2 + left + 1] = '+';
        return new(chars);
    }

    /// <summary>
    /// What the title line says after the title: a form's title, or the builds page's counts then
    /// its filter box, at the right, where the pixel heads put the box in their header.
    /// </summary>
    static string Subtitle(Screen screen)
    {
        if (screen.Builds is { } builds)
        {
            return $"{builds.Header}  {Filter(builds)}";
        }

        return screen.Form?.Title ?? "";
    }

    /// <summary>
    /// The filter box. The cross only where there is text to clear, as every head draws it: a box
    /// that is already empty offers nothing to press.
    /// </summary>
    static string Filter(BuildsPage page)
    {
        var clear = page.Search.Length > 0 ? clearSearch : "";
        return $"Filter: [{Fit(page.Search, searchWidth)}]{clear}";
    }

    // Builds page

    /// <summary>
    /// What a list's rows need room for beyond their names and details: whether the bar is drawn,
    /// how wide the timing is, and how wide the chips may get.
    /// </summary>
    static (bool Bar, int Timing, int Chips) BuildsShape() =>
        (true, timingWidth, widestChips.Length);

    static (bool Bar, int Timing, int Chips) PullRequestShape() =>
        (false, Progress.WidestAge.Length, widestPullRequestChips.Length);

    static List<string> BuildsLines(BuildsPage page, int inner, (bool Bar, int Timing, int Chips) shape)
    {
        if (page.Rows.Count == 0)
        {
            // The dots stand in for the spinner the pixel heads turn beside the words.
            return [page.Loading ? $"{page.Empty}..." : page.Empty];
        }

        // "[-] " leads a group's name, and a member is indented by as much. Each name as the kind
        // of row that shows it: indenting every name wherever the page had a group made the column
        // wider than anything written in it. A member's blank cell needs no room.
        var nameLengths = page.Names
            .Select(_ => _.Length)
            .Concat(page.GroupNames.Select(_ => _.Length + indent));
        if (page.MemberNames is { } memberNames)
        {
            nameLengths = nameLengths.Concat(memberNames.Where(_ => _.Length > 0).Select(_ => _.Length + indent));
        }

        var longestName = nameLengths
            .DefaultIfEmpty()
            .Max();
        // The details are text alone, so the mark's width is added to those that carry one, as the
        // pixel heads add the width of its picture.
        var detailLengths = page.Details
            .Select(_ => _.Length);
        if (page.MarkedDetails is { } markedDetails)
        {
            detailLengths = detailLengths.Concat(markedDetails.Select(_ => _.Length + DetailSpan.BranchIconText.Length));
        }

        var longestDetail = detailLengths
            .DefaultIfEmpty()
            .Max();
        var author = 0;
        if (page.Authors is { } authors)
        {
            author = Math.Min(authors.Select(_ => _.Length).DefaultIfEmpty().Max(), maximumAuthor);
        }

        var layout = Layout(inner, page.Providers, longestName, longestDetail, author, shape);
        return page.Rows.Select(_ => RowLine(_, layout)).ToList();
    }

    /// <summary>
    /// The first cell's text: a group behind its arrow, and a member indented by the width of one,
    /// so the rows a group holds read as being under it rather than beside it.
    /// </summary>
    static string DisplayName(BuildRow row)
    {
        if (row.Kind == RowKind.Group)
        {
            return $"{(row.Expanded ? "[-]" : "[+]")} {row.Name}";
        }

        if (row.Kind == RowKind.Member)
        {
            return $"{new string(' ', indent)}{row.Name}";
        }

        return row.Name;
    }

    /// <summary>
    /// The widths every row shares, so the columns line up. The name column is as wide as the
    /// longest name and the detail column as the longest detail, up to a readable maximum, and the
    /// chips give way first: a row without room for all of them puts the last behind an overflow
    /// chip rather than cutting the names short. Only once no chip but that one fits does the bar
    /// go, and then the names shrink.
    /// </summary>
    static (int Name, int Detail, bool Provider, bool Bar, int Timing, int Author, int Chips) Layout(int inner, bool provider, int longestName, int longestDetail, int author, (bool Bar, int Timing, int Chips) shape)
    {
        var name = Math.Max(minimumName, longestName);
        var detail = Math.Min(longestDetail, maximumDetail);
        var bar = shape.Bar;
        var timing = shape.Timing;
        var widest = shape.Chips;
        while (true)
        {
            // Marker, glyph and timing, the provider, the bar and the author when shown, and a space
            // before every cell but the first.
            var cells = 2 + timing + (provider ? providerWidth + 1 : 0) + (bar ? barWidth + 1 : 0) + (author > 0 ? author + 1 : 0) + 5;
            // What the name, detail and chips share.
            var available = inner - cells;
            var spare = available - name - detail;
            if (spare >= widest)
            {
                return (name, available - name - widest, provider, bar, timing, author, widest);
            }

            if (spare >= overflow.Length)
            {
                return (name, detail, provider, bar, timing, author, spare);
            }

            if (bar)
            {
                bar = false;
                continue;
            }

            var names = available - overflow.Length;
            var shrunk = Math.Clamp(name, minimumName, Math.Max(minimumName, names - Math.Min(minimumDetail, detail)));
            return (shrunk, Math.Max(1, names - shrunk), provider, false, timing, author, overflow.Length);
        }
    }

    static string RowLine(BuildRow row, (int Name, int Detail, bool Provider, bool Bar, int Timing, int Author, int Chips) layout)
    {
        var marker = row.Selected ? '>' : ' ';
        List<string> cells =
        [
            marker.ToString(),
            Glyph(row.Status).ToString(),
            Fit(DisplayName(row), layout.Name)
        ];
        // Beside the pipeline it ran, so a group's members, whose first cell is empty, still say
        // which service each came from.
        if (layout.Provider)
        {
            cells.Add(Fit(row.Provider, providerWidth));
        }

        cells.Add(Fit(DetailText(row), layout.Detail));
        if (layout.Bar)
        {
            cells.Add(Bar(row.Progress));
        }

        cells.Add(Fit(row.Timing, layout.Timing));
        if (layout.Author > 0)
        {
            cells.Add(Fit(row.Author, layout.Author));
        }

        cells.Add(Fit(Chips(row.Chips, layout.Chips), layout.Chips));
        return string.Join(' ', cells);
    }

    /// <summary>
    /// The second cell run by run, a run's icon as the character standing in for it.
    /// </summary>
    static string DetailText(BuildRow row) =>
        string.Concat(row.Detail.Select(_ => Mark(_.Icon) + _.Text));

    static string Mark(string icon)
    {
        if (icon == DetailSpan.BranchIcon)
        {
            return DetailSpan.BranchIconText;
        }

        return "";
    }

    static string Bar(double progress)
    {
        if (progress < 0)
        {
            return new(' ', barWidth);
        }

        var filled = (int) Math.Round(progress * (barWidth - 2));
        return $"[{new string('#', filled)}{new string('-', barWidth - 2 - filled)}]";
    }

    /// <summary>
    /// The chips that fit, from the left, then an overflow chip in place of the rest. A chip is
    /// drawn only with room left after it for the overflow chip, unless it is the last, so the
    /// overflow chip always fits where the first chip that did not would have gone.
    /// </summary>
    static string Chips(IReadOnlyList<RowChip> chips, int width)
    {
        var builder = new StringBuilder();
        for (var index = 0; index < chips.Count; index++)
        {
            var text = ChipText(chips[index]);
            var start = builder.Length == 0 ? 0 : builder.Length + 1;
            var reserve = index == chips.Count - 1 ? 0 : 1 + overflow.Length;
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            if (start + text.Length + reserve > width)
            {
                builder.Append(overflow);
                break;
            }

            builder.Append(text);
        }

        return builder.ToString();
    }

    /// <summary>
    /// Links bare and actions bracketed, as the pixel heads colour the two apart. The links are
    /// named rather than the actions, because that is the closed set: a chip that opens a page is
    /// one of these five, where a chip that does something is whatever has been added since.
    /// </summary>
    static string ChipText(RowChip chip)
    {
        if (chip.Kind is ChipKind.Build or ChipKind.Branch or ChipKind.PullRequest or ChipKind.Pipeline or ChipKind.Repo)
        {
            return chip.Label;
        }

        return $"[{chip.Label}]";
    }

    static char Glyph(BuildStatus status) =>
        status switch
        {
            BuildStatus.Queued => '?',
            BuildStatus.Running => '>',
            BuildStatus.Succeeded => '+',
            BuildStatus.Failed => 'x',
            BuildStatus.Cancelled => '-',
            _ => ' '
        };

    // Form pages

    static List<string> FormLines(FormPage form, int inner) =>
        form.Fields.Select(_ => FieldLine(_, inner)).ToList();

    /// <summary>
    /// What sits after a field's box: its note always, and its placeholder only while the box is
    /// empty, which is the whole of the difference between the two.
    /// </summary>
    static string Aside(Field field)
    {
        var builder = new StringBuilder();
        if (field.Value.Length == 0 &&
            field.Hint is not null)
        {
            builder.Append($" ({field.Hint})");
        }

        if (field.Note is not null)
        {
            builder.Append($" ({field.Note})");
        }

        return builder.ToString();
    }

    static string FieldLine(Field field, int inner)
    {
        var label = field.Label.Length == 0 ? "" : $"{field.Label}: ";
        switch (field.Kind)
        {
            case FieldKind.Label:
                // A label alone is a heading, as every head draws it: no colon pointing at nothing.
                if (field.Value.Length == 0)
                {
                    return field.Label;
                }

                return $"{label}{field.Value}";
            case FieldKind.Checkbox:
                return $"[{(field.Value == "true" ? 'x' : ' ')}] {field.Label}";
            case FieldKind.Text:
            case FieldKind.Password:
            case FieldKind.Number:
            {
                var width = field.Kind == FieldKind.Number ? 6 : Math.Min(40, Math.Max(10, inner - label.Length - 4));
                var value = field.Kind == FieldKind.Password ? new('*', field.Value.Length) : field.Value;
                var box = $"[{Fit(value, width)}]";
                return $"{label}{box}{Aside(field)}{(field.Enabled ? "" : " (disabled)")}";
            }
            case FieldKind.Directory:
            {
                // The button sits beside the box, as every head draws it, so the width it takes is
                // out of the box's rather than off the end of the line.
                var width = Math.Min(40, Math.Max(10, inner - label.Length - 4 - browse.Length));
                return $"{label}[{Fit(field.Value, width)}]{browse}{Aside(field)}";
            }
            case FieldKind.Select:
                return $"{label}<{field.Value}>{(field.Enabled ? "" : " (disabled)")}";
            case FieldKind.Button:
                if (field.Enabled)
                {
                    return $"[ {field.Label} ]";
                }

                return $"( {field.Label} )";
            case FieldKind.Link:
                if (field.Label == field.Value)
                {
                    return field.Value;
                }

                return $"{field.Label} -> {field.Value}";
            case FieldKind.ListRow:
                return $"- {label}{field.Value} [x]";
            case FieldKind.EditRow:
                return $"- [ {label}{field.Value} ]";
            default:
                return $"{label}{field.Value}";
        }
    }

    // Chrome

    static string Buttons(Screen screen)
    {
        var builder = new StringBuilder();
        foreach (var button in screen.Buttons)
        {
            if (builder.Length > 0)
            {
                builder.Append(' ');
            }

            // Disabled buttons keep their slot so the footer does not reflow.
            builder.Append(button.Enabled ? '[' : '(');
            builder.Append(button.Label);
            builder.Append(button.Enabled ? ']' : ')');
        }

        return builder.ToString();
    }

    /// <summary>
    /// The open context menu, drawn over the finished grid the way the pixel heads float theirs
    /// over the frame. Anchored one line under its row, inset from the left, or for the drop down
    /// of a row's overflow chip, under that chip.
    /// </summary>
    /// <param name="split">The builds' width in a split window, or -1, so a menu hangs from the
    /// left edge of the list it was opened on, and a drop down looks for its chip in that list's half
    /// of the line alone.</param>
    static string Overlay(string text, Screen screen, int split)
    {
        if (screen.Menu is not { } menu ||
            menu.Items.Count == 0)
        {
            return text;
        }

        var lines = text.Split('\n').Select(_ => _.ToCharArray()).ToList();
        var width = menu.Items.Max(_ => _.Label.Length) + 2;
        // Border, title, separator: three lines sit above the first body row.
        var top = 3 + menu.Row + 1;
        // The list's first column, and where its half of the line ends.
        var start = 2;
        var end = lines[top - 1].Length;
        if (split >= 0)
        {
            if (menu.Pane == Pane.PullRequests)
            {
                start = 2 + split + divider.Length;
            }
            else
            {
                end = 2 + split;
            }
        }

        var left = start + 2;
        if (menu.Overflow)
        {
            var anchor = lines[top - 1];
            var chip = new string(anchor, 0, end).LastIndexOf(overflow, StringComparison.Ordinal);
            if (chip >= 0)
            {
                // Kept inside the grid when the chip sits near its right edge.
                left = Math.Max(left, Math.Min(chip, anchor.Length - width - 3));
            }
        }

        void Write(int line, string content)
        {
            if (line < 0 ||
                line >= lines.Count)
            {
                return;
            }

            var row = lines[line];
            for (var index = 0; index < content.Length && left + index < row.Length - 1; index++)
            {
                row[left + index] = content[index];
            }
        }

        var border = $"+{new string('-', width)}+";
        var cursor = top;
        Write(cursor++, border);
        foreach (var item in menu.Items)
        {
            if (item.SeparatorAbove)
            {
                Write(cursor++, $"|{new string('-', width)}|");
            }

            Write(cursor++, $"| {item.Label.PadRight(width - 2)} |");
        }

        Write(cursor, border);
        return string.Join('\n', lines.Select(_ => new string(_)));
    }

    /// <summary>
    /// The tray state, under the window, so a snapshot describes the whole app.
    /// </summary>
    static string Tray(TrayModel tray)
    {
        var builder = new StringBuilder();
        builder.Append($"tray: {tray.Icon} \"{tray.Tooltip}\"");
        foreach (var item in tray.Items)
        {
            builder.Append('\n');
            if (item.Separator)
            {
                builder.Append("  ---");
                continue;
            }

            builder.Append("  ");
            builder.Append(item.Enabled ? item.Label : $"({item.Label})");
        }

        return builder.ToString();
    }

    static string Full(string content, int columns) =>
        $"| {Fit(content, columns - 4)} |";

    static string Justify(string left, string right, int width)
    {
        if (right.Length == 0)
        {
            return Fit(left, width);
        }

        var gap = width - right.Length - left.Length;
        if (gap < 1)
        {
            return Fit($"{left} {right}", width);
        }

        return $"{left}{new string(' ', gap)}{right}";
    }

    static string Fit(string text, int width)
    {
        var flat = text.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');
        if (flat.Length == width)
        {
            return flat;
        }

        if (flat.Length < width)
        {
            return flat.PadRight(width);
        }

        if (width <= 1)
        {
            return ">";
        }

        return $"{flat.AsSpan(0, width - 1)}>";
    }
}
