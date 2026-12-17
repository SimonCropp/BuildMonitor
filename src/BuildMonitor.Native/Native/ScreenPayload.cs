/// <summary>
/// Flattens a <see cref="Screen"/> into the blittable frame bm.h describes. The buffers are
/// reused across frames and pinned only for the duration of the call.
/// </summary>
sealed unsafe class ScreenPayload
{
    static byte[] emptyStrings = [0];
    List<byte> strings = [];
    List<BmRow> rows = [];
    List<BmString> names = [];
    List<BmString> details = [];
    List<BmString> authors = [];
    List<BmChip> chips = [];
    List<BmSpan> spans = [];
    List<BmTooltip> tooltips = [];
    List<BmField> fields = [];
    List<BmString> options = [];
    List<BmButton> buttons = [];
    List<BmMenuItem> menu = [];
    BmScreen screen;
    // Where the pull requests' rows, names, details and authors start in the lists the builds'
    // start them in, which both share: one pin a kind rather than one a kind a list.
    (int Rows, int Names, int Details, int Authors) pullRequestsStart;
    // Counts the builds, so the native side can tell a new screen from the one it drew last and
    // draws nothing while it is handed the same one.
    int generation;

    /// <summary>
    /// The ids behind the indexes a head reports: the fields of the last frame.
    /// </summary>
    public List<string> FieldIds { get; } = [];

    public Page LastPage { get; private set; }

    /// <summary>
    /// For the tests: the generation the last build handed over.
    /// </summary>
    public int Generation => screen.Generation;

    public void Build(Screen source)
    {
        strings.Clear();
        rows.Clear();
        names.Clear();
        details.Clear();
        authors.Clear();
        chips.Clear();
        spans.Clear();
        tooltips.Clear();
        fields.Clear();
        options.Clear();
        buttons.Clear();
        menu.Clear();
        FieldIds.Clear();
        LastPage = source.Page;

        screen = new()
        {
            Page = source.Builds is null ? 1 : 0,
            Title = Add(source.Title),
            Status = Add(source.Status),
            StatusTooltip = Add(source.StatusTooltip),
            Layout = (int) (source.Panes?.Arrangement ?? PaneArrangement.Single),
            ActiveList = (int) (source.Panes?.Active ?? Pane.Builds),
            Builds = EmptyList(),
            PullRequests = EmptyList(),
            MenuRow = -1,
            Theme = (int) source.Theme,
            Generation = ++generation
        };

        if (source.Builds is { } builds)
        {
            screen.Search = Add(builds.Search);
            screen.Builds = AddList(builds);
        }

        pullRequestsStart = (rows.Count, names.Count, details.Count, authors.Count);
        if (source.PullRequests is { } pullRequests)
        {
            screen.PullRequests = AddList(pullRequests);
        }

        if (source.Panes is { } panes)
        {
            foreach (var tab in panes.Tabs)
            {
                var added = new BmTab
                {
                    Label = Add(tab.Label),
                    Count = Add(tab.Count),
                    Tooltip = Add(tab.Tooltip),
                    Attention = tab.Attention ? 1 : 0
                };
                if (tab.Pane == Pane.PullRequests)
                {
                    screen.PullRequestsTab = added;
                }
                else
                {
                    screen.BuildsTab = added;
                }
            }
        }

        if (source.Form is { } form)
        {
            screen.FormTitle = Add(form.Title);
            foreach (var field in form.Fields)
            {
                var optionOffset = options.Count;
                if (field.Options is not null)
                {
                    foreach (var option in field.Options)
                    {
                        options.Add(Add(option));
                    }
                }

                FieldIds.Add(field.Id);
                fields.Add(
                    new()
                    {
                        Kind = (int) field.Kind,
                        Flags = field.Enabled ? BmFlags.FieldEnabled : 0,
                        Id = Add(field.Id),
                        Label = Add(field.Label),
                        Value = Add(field.Value),
                        Hint = Add(field.Hint ?? ""),
                        Note = Add(field.Note ?? ""),
                        OptionOffset = optionOffset,
                        OptionCount = field.Options?.Count ?? 0
                    });
            }
        }

        foreach (var button in source.Buttons)
        {
            buttons.Add(
                new()
                {
                    Label = Add(button.Label),
                    Tooltip = Add(button.Tooltip),
                    Flags = button.Enabled ? BmFlags.ButtonEnabled : 0
                });
        }

        if (source.Menu is { } overlay)
        {
            screen.MenuRow = overlay.Row;
            screen.MenuOverflow = overlay.Overflow ? 1 : 0;
            screen.MenuList = (int) overlay.Pane;
            foreach (var item in overlay.Items)
            {
                menu.Add(
                    new()
                    {
                        Label = Add(item.Label),
                        Flags = item.SeparatorAbove ? BmFlags.MenuSeparatorAbove : 0
                    });
            }
        }
    }

    static BmList EmptyList() =>
        new()
        {
            SelectedRow = -1
        };

    /// <summary>
    /// One list's rows and the texts its columns are sized from, appended to the lists every list
    /// shares. Its pointers are set as those are pinned, from where the list starts in them.
    /// </summary>
    BmList AddList(BuildsPage page)
    {
        var list = new BmList
        {
            Header = Add(page.Header),
            RowCount = page.Rows.Count,
            ScrollTop = page.ScrollTop,
            TotalRows = page.TotalRows,
            SelectedRow = page.SelectedRow,
            Loading = page.Loading ? 1 : 0,
            SearchTooltip = Add(page.SearchTooltip),
            Empty = Add(page.Empty),
            NameMarks = page.NameMarks ? 1 : 0,
            DetailMarks = page.DetailMarks ? 1 : 0,
            NameCount = page.Names.Count,
            GroupNameCount = page.GroupNames.Count
        };
        foreach (var name in page.Names.Concat(page.GroupNames))
        {
            names.Add(Add(name));
        }

        if (page.MemberNames is { } memberNames)
        {
            list.MemberNameCount = memberNames.Count;
            foreach (var name in memberNames)
            {
                names.Add(Add(name));
            }
        }

        if (page.MarkedGroupNames is { } markedGroupNames)
        {
            list.MarkedGroupNameCount = markedGroupNames.Count;
            foreach (var name in markedGroupNames)
            {
                names.Add(Add(name));
            }
        }

        // The marked ones after the rest, as the member and marked group names follow the names.
        list.DetailCount = page.Details.Count;
        foreach (var detail in page.Details)
        {
            details.Add(Add(detail));
        }

        if (page.MarkedDetails is { } markedDetails)
        {
            list.MarkedDetailCount = markedDetails.Count;
            foreach (var detail in markedDetails)
            {
                details.Add(Add(detail));
            }
        }

        if (page.Authors is { } authorNames)
        {
            list.AuthorCount = authorNames.Count;
            foreach (var author in authorNames)
            {
                authors.Add(Add(author));
            }
        }

        foreach (var row in page.Rows)
        {
            AddRow(row);
        }

        return list;
    }

    void AddRow(BuildRow row)
    {
        var chipOffset = chips.Count;
        foreach (var chip in row.Chips)
        {
            chips.Add(
                new()
                {
                    Label = Add(chip.Label),
                    Tooltip = Add(chip.Tooltip),
                    Icon = Add(chip.Icon),
                    Text = Add(chip.Text),
                    Kind = (int) chip.Kind
                });
        }

        var spanOffset = spans.Count;
        foreach (var span in row.Detail)
        {
            spans.Add(
                new()
                {
                    Text = Add(span.Text),
                    Icon = Add(span.Icon),
                    Link = (int) span.Link
                });
        }

        var tooltipOffset = tooltips.Count;
        foreach (var tooltip in row.Tooltips)
        {
            tooltips.Add(
                new()
                {
                    Text = Add(tooltip.Text),
                    Part = (int) tooltip.Part
                });
        }

        rows.Add(
            new()
            {
                Status = (int) row.Status,
                Flags = (row.Selected ? BmFlags.RowSelected : 0) |
                        (row.Kind == RowKind.Group ? BmFlags.RowGroup : 0) |
                        (row.Expanded ? BmFlags.RowExpanded : 0) |
                        (row.Kind == RowKind.Member ? BmFlags.RowMember : 0),
                Name = Add(row.Name),
                Detail = Add(row.DetailText),
                NameIcon = Add(row.NameIcon),
                DetailIcon = Add(row.DetailIcon),
                Timing = Add(row.Timing),
                ChipOffset = chipOffset,
                ChipCount = row.Chips.Count,
                Progress = (float) row.Progress,
                NameLink = (int) row.NameLink,
                DetailIconLink = (int) row.DetailIconLink,
                StatusLink = (int) row.StatusLink,
                SpanOffset = spanOffset,
                SpanCount = row.Detail.Count,
                Author = Add(row.Author),
                TooltipOffset = tooltipOffset,
                TooltipCount = row.Tooltips.Count
            });
    }

    BmString Add(string text)
    {
        var offset = strings.Count;
        // Encoded where it goes rather than into an array of its own to copy from: a frame of a
        // large account holds several hundred strings, and the screen is flattened every second.
        var length = Encoding.UTF8.GetByteCount(text);
        CollectionsMarshal.SetCount(strings, offset + length);
        Encoding.UTF8.GetBytes(text, CollectionsMarshal.AsSpan(strings)[offset..]);
        return new()
        {
            Offset = offset,
            Length = length
        };
    }

    public int Present() =>
        WithPinned(Bm.Present);

    public int Capture(int width, int height, string pngPath) =>
        WithPinned(_ => Bm.Capture(_, width, height, pngPath));

    delegate int Call(BmScreen* screen);

    int WithPinned(Call call)
    {
        var stringBytes = strings.Count == 0 ? emptyStrings.AsSpan() : CollectionsMarshal.AsSpan(strings);
        fixed (byte* stringPointer = stringBytes)
        fixed (BmRow* rowPointer = CollectionsMarshal.AsSpan(rows))
        fixed (BmString* namePointer = CollectionsMarshal.AsSpan(names))
        fixed (BmString* detailPointer = CollectionsMarshal.AsSpan(details))
        fixed (BmString* authorPointer = CollectionsMarshal.AsSpan(authors))
        fixed (BmChip* chipPointer = CollectionsMarshal.AsSpan(chips))
        fixed (BmSpan* spanPointer = CollectionsMarshal.AsSpan(spans))
        fixed (BmTooltip* tooltipPointer = CollectionsMarshal.AsSpan(tooltips))
        fixed (BmField* fieldPointer = CollectionsMarshal.AsSpan(fields))
        fixed (BmString* optionPointer = CollectionsMarshal.AsSpan(options))
        fixed (BmButton* buttonPointer = CollectionsMarshal.AsSpan(buttons))
        fixed (BmMenuItem* menuPointer = CollectionsMarshal.AsSpan(menu))
        {
            var frame = screen;
            frame.Strings = stringPointer;
            frame.StringsLength = strings.Count;
            frame.Builds.Rows = At(rowPointer, 0, frame.Builds.RowCount);
            frame.Builds.Names = namePointer;
            frame.Builds.Details = detailPointer;
            frame.Builds.Authors = authorPointer;
            frame.PullRequests.Rows = At(rowPointer, pullRequestsStart.Rows, frame.PullRequests.RowCount);
            frame.PullRequests.Names = At(namePointer, pullRequestsStart.Names, names.Count - pullRequestsStart.Names);
            frame.PullRequests.Details = At(detailPointer, pullRequestsStart.Details, details.Count - pullRequestsStart.Details);
            frame.PullRequests.Authors = At(authorPointer, pullRequestsStart.Authors, frame.PullRequests.AuthorCount);
            frame.Chips = chipPointer;
            frame.ChipCount = chips.Count;
            frame.Spans = spanPointer;
            frame.SpanCount = spans.Count;
            frame.Tooltips = tooltipPointer;
            frame.TooltipCount = tooltips.Count;
            frame.Fields = fieldPointer;
            frame.FieldCount = fields.Count;
            frame.Options = optionPointer;
            frame.OptionCount = options.Count;
            frame.Buttons = buttonPointer;
            frame.ButtonCount = buttons.Count;
            frame.Menu = menuPointer;
            frame.MenuCount = menu.Count;
            return call(&frame);
        }
    }

    /// <summary>
    /// Where a list's run starts in a pinned list it shares with the other, or null for an empty
    /// one, rather than a pointer past the end of the list.
    /// </summary>
    static T* At<T>(T* start, int offset, int count)
        where T : unmanaged =>
        count == 0 ? null : start + offset;

    /// <summary>
    /// For the tests: the strings blob and what was flattened, as text. A screen of the builds alone
    /// is described as it was before there were two lists.
    /// </summary>
    public string Describe()
    {
        var builder = new StringBuilder();
        builder.AppendLine($"page: {screen.Page} rows: {rows.Count} details: {screen.Builds.DetailCount} chips: {chips.Count} spans: {spans.Count} fields: {fields.Count} options: {options.Count} buttons: {buttons.Count} menu: {menu.Count} strings: {strings.Count} bytes");
        var blob = strings.ToArray();
        string Text(BmString value) => Encoding.UTF8.GetString(blob, value.Offset, value.Length);
        builder.AppendLine($"search='{Text(screen.Search)}' tip='{Text(screen.Builds.SearchTooltip)}' empty='{Text(screen.Builds.Empty)}'");
        builder.AppendLine($"status='{Text(screen.Status)}' tip='{Text(screen.StatusTooltip).Replace('\n', '/')}'");
        var single = screen.Layout == (int) PaneArrangement.Single;
        if (!single)
        {
            builder.AppendLine($"layout: {(PaneArrangement) screen.Layout} active: {(Pane) screen.ActiveList} menu: {(Pane) screen.MenuList}:{screen.MenuRow}");
            foreach (var tab in (ReadOnlySpan<BmTab>) [screen.BuildsTab, screen.PullRequestsTab])
            {
                builder.AppendLine($"tab '{Text(tab.Label)}' '{Text(tab.Count)}' attention={tab.Attention} tip='{Text(tab.Tooltip).Replace('\n', '/')}'");
            }
        }

        DescribeList(builder, Text, screen.Builds, 0, single ? null : Pane.Builds);
        if (!single)
        {
            DescribeList(builder, Text, screen.PullRequests, pullRequestsStart.Rows, Pane.PullRequests);
        }

        foreach (var field in fields)
        {
            builder.AppendLine($"field kind={field.Kind} flags={field.Flags} '{Text(field.Id)}' '{Text(field.Label)}' '{Text(field.Value)}' options={field.OptionOffset}+{field.OptionCount}");
        }

        foreach (var button in buttons)
        {
            builder.AppendLine($"button flags={button.Flags} '{Text(button.Label)}' tip='{Text(button.Tooltip)}'");
        }

        foreach (var item in menu)
        {
            builder.AppendLine($"menu flags={item.Flags} '{Text(item.Label)}'");
        }

        return builder.ToString();
    }

    void DescribeList(StringBuilder builder, Func<BmString, string> text, BmList list, int start, Pane? pane)
    {
        if (pane is { } kind)
        {
            builder.AppendLine($"list {kind}: '{text(list.Header)}' top={list.ScrollTop} total={list.TotalRows} selected={list.SelectedRow} loading={list.Loading} names={list.NameCount}+{list.GroupNameCount}+{list.MemberNameCount}+{list.MarkedGroupNameCount} details={list.DetailCount}+{list.MarkedDetailCount} authors={list.AuthorCount} marks={list.NameMarks}{list.DetailMarks} tip='{text(list.SearchTooltip)}' empty='{text(list.Empty)}'");
        }

        foreach (var row in rows.Skip(start).Take(list.RowCount))
        {
            var rowChips = chips.Skip(row.ChipOffset).Take(row.ChipCount).Select(_ => $"{(ChipKind) _.Kind}:{text(_.Label)}[{text(_.Icon)}|{text(_.Text)}]");
            var rowSpans = spans.Skip(row.SpanOffset).Take(row.SpanCount).Select(_ => $"{(ChipKind) _.Link}:[{text(_.Icon)}]'{text(_.Text)}'");
            builder.AppendLine($"row status={row.Status} flags={row.Flags} progress={row.Progress:0.00} '{text(row.Name)}' link={(ChipKind) row.NameLink} status={(ChipKind) row.StatusLink} '{text(row.Detail)}' spans={string.Join(',', rowSpans)} icon='{text(row.NameIcon)}' detail={(ChipKind) row.DetailIconLink}:'{text(row.DetailIcon)}' '{text(row.Timing)}' author='{text(row.Author)}' chips={string.Join(',', rowChips)}");
            // A line each, and on their own lines: a tooltip runs to a sentence, and several of
            // them joined onto the row would put what a link opens past the width of the snapshot.
            foreach (var tooltip in tooltips.Skip(row.TooltipOffset).Take(row.TooltipCount))
            {
                builder.AppendLine($"  tip {(RowPart) tooltip.Part}: {text(tooltip.Text).Replace('\n', '/')}");
            }

            foreach (var chip in chips.Skip(row.ChipOffset).Take(row.ChipCount))
            {
                builder.AppendLine($"  tip {(ChipKind) chip.Kind} chip: {text(chip.Tooltip)}");
            }
        }
    }
}
