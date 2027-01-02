using RowIdentity = (string? ConnectionId, string? PipelineId, string? Branch, string? Group);

/// <summary>
/// Every transition, as a pure function from one <see cref="SessionState"/> to the next. No IO:
/// the applier decides what to do in the world and calls back in with the result.
/// </summary>
static class MonitorSession
{
    public static SessionState Resize(SessionState state, int columns, int rows)
    {
        var resized = Clamp(state with
        {
            Columns = Math.Max(40, columns),
            Rows = Math.Max(10, rows)
        });
        return MovePullRequests(resized, resized.PullRequestPosition);
    }

    public static int BodyRows(SessionState state) =>
        Math.Max(1, state.Rows - ScreenBuilder.Chrome);

    // Scrolling. Each acts on the active list unless told which: a key goes to the list that has the
    // keyboard, and the wheel to the one under the pointer.

    public static SessionState Scroll(SessionState state, int delta) =>
        Scroll(state, state.ActivePane, delta);

    public static SessionState Scroll(SessionState state, Pane pane, int delta)
    {
        if (pane == Pane.PullRequests)
        {
            var position = state.PullRequestPosition;
            return MovePullRequests(state, position with
            {
                ScrollTop = position.ScrollTop + delta
            });
        }

        return ScrollBuildsTo(state, state.ScrollTop + delta);
    }

    public static SessionState ScrollTo(SessionState state, int top) =>
        ScrollTo(state, state.ActivePane, top);

    public static SessionState ScrollTo(SessionState state, Pane pane, int top)
    {
        if (pane == Pane.PullRequests)
        {
            return MovePullRequests(state, state.PullRequestPosition with
            {
                ScrollTop = top
            });
        }

        return ScrollBuildsTo(state, top);
    }

    static SessionState ScrollBuildsTo(SessionState state, int top) =>
        Clamp(
            state with
            {
                ScrollTop = top
            });

    public static SessionState PageUp(SessionState state) =>
        Scroll(state, -BodyRows(state));

    public static SessionState PageDown(SessionState state) =>
        Scroll(state, BodyRows(state));

    public static SessionState ScrollHome(SessionState state) =>
        ScrollTo(state, 0);

    public static SessionState ScrollEnd(SessionState state) =>
        ScrollTo(state, int.MaxValue / 2);

    // Selection

    /// <summary>
    /// Selects a row of the builds, whichever list is active: every caller that names a build's row
    /// means the builds. <see cref="SelectPullRequestRow"/> is the other list's. Lets go of any rows
    /// picked out with it, as a plain click or an arrow does in any list: left picked, they would
    /// still be what Retry acted on after the user had moved on to one row.
    /// </summary>
    public static SessionState SelectRow(SessionState state, int row) =>
        Focus(Unmark(state, Pane.Builds), row);

    /// <summary>
    /// Moves the selection without letting go of the rows picked out with it, for a transition that
    /// keeps them: a Control click, a range, and a menu opened on one of them.
    /// </summary>
    static SessionState Focus(SessionState state, int row) =>
        EnsureVisible(Clamp(state with
        {
            SelectedRow = row
        }));

    // Several rows

    /// <summary>
    /// The builds of the rows picked out together that are still shown, in the order they are
    /// shown, each once. Empty where fewer than two are: one alone is just the selection, and a
    /// command acts on it as it always did. Read from the rows rather than the keys, so a build a
    /// filter or a poll took off the page since is never acted on unseen.
    /// </summary>
    public static ImmutableArray<Build> Marked(SessionState state)
    {
        if (state.Marked.Count < 2)
        {
            return [];
        }

        var rows = RowProjection.Rows(state);
        return [.. RowPicks.Shown(Keys(rows), state.Marked).Select(_ => rows[_].Build!)];
    }

    /// <summary>
    /// The pull requests of the rows picked out together that are still shown, as
    /// <see cref="Marked"/> reads the builds'.
    /// </summary>
    public static ImmutableArray<PullRequest> MarkedPullRequests(SessionState state)
    {
        if (state.MarkedPullRequests.Count < 2)
        {
            return [];
        }

        var rows = PullRequestProjection.Rows(state);
        return [.. RowPicks.Shown(Keys(rows), state.MarkedPullRequests).Select(_ => rows[_].PullRequest!)];
    }

    /// <summary>
    /// How many rows of the list are picked out together, while several are.
    /// </summary>
    public static int MarkedCount(SessionState state, Pane pane)
    {
        if (pane == Pane.PullRequests)
        {
            return MarkedPullRequests(state).Length;
        }

        return Marked(state).Length;
    }

    /// <summary>
    /// Whether the row is a build's or a pull request's, which is all that can be picked out: a
    /// group's or a section's row stands for rows no command acts on together, and its click opens
    /// or closes it.
    /// </summary>
    public static bool Markable(SessionState state, Pane pane, int row)
    {
        var keys = Keys(state, pane);
        return row >= 0 &&
               row < keys.Length &&
               keys[row] is not null;
    }

    /// <summary>
    /// A row clicked with Control: see <see cref="RowPicks.Toggle"/>. A row that cannot be picked
    /// out is selected, as a plain click selects it.
    /// </summary>
    public static SessionState ToggleMark(SessionState state, Pane pane, int row)
    {
        if (!Markable(state, pane, row))
        {
            return Select(state, pane, row);
        }

        return Picked(state, pane, RowPicks.Toggle(Keys(state, pane), PickOf(state, pane), row));
    }

    /// <summary>
    /// A row clicked with Shift, or the selection moved with Shift and an arrow: see
    /// <see cref="RowPicks.Range"/>.
    /// </summary>
    public static SessionState MarkRange(SessionState state, Pane pane, int row, bool add)
    {
        var keys = Keys(state, pane);
        if (row < 0 ||
            row >= keys.Length)
        {
            return state;
        }

        return Picked(state, pane, RowPicks.Range(keys, PickOf(state, pane), row, add));
    }

    /// <summary>
    /// Shift and an arrow, in the list with the keyboard.
    /// </summary>
    public static SessionState ExtendSelection(SessionState state, int delta)
    {
        var pane = state.ActivePane;
        var total = Keys(state, pane).Length;
        if (total == 0)
        {
            return state;
        }

        return MarkRange(state, pane, Math.Clamp(PickOf(state, pane).Selected + delta, 0, total - 1), add: false);
    }

    /// <summary>
    /// Control and A: every row of the list with the keyboard picked out, see
    /// <see cref="RowPicks.All"/>.
    /// </summary>
    public static SessionState MarkAll(SessionState state)
    {
        var pane = state.ActivePane;
        return Picked(state, pane, RowPicks.All(Keys(state, pane), PickOf(state, pane)));
    }

    /// <summary>
    /// Lets go of the rows picked out together in the list, leaving its selection where it is. The
    /// other list's stay picked, as its selection stays.
    /// </summary>
    public static SessionState Unmark(SessionState state, Pane pane)
    {
        if (pane == Pane.PullRequests)
        {
            if (state.MarkedPullRequests.Count == 0 &&
                state.PullRequestAnchor is null)
            {
                return state;
            }

            return state with
            {
                MarkedPullRequests = state.MarkedPullRequests.Clear(),
                PullRequestAnchor = null
            };
        }

        if (state.Marked.Count == 0 &&
            state.Anchor is null)
        {
            return state;
        }

        return state with
        {
            Marked = state.Marked.Clear(),
            Anchor = null
        };
    }

    /// <summary>
    /// What <see cref="RowPicks"/> reads of a row: the key it is picked by, or null for a group's
    /// or a section's row, which cannot be.
    /// </summary>
    static ImmutableArray<string?> Keys(SessionState state, Pane pane)
    {
        if (pane == Pane.PullRequests)
        {
            return Keys(PullRequestProjection.Rows(state));
        }

        return Keys(RowProjection.Rows(state));
    }

    static ImmutableArray<string?> Keys(ImmutableArray<Row> rows) =>
        [.. rows.Select(_ => _.Build?.Key)];

    static ImmutableArray<string?> Keys(ImmutableArray<PullRequestRow> rows) =>
        [.. rows.Select(_ => _.PullRequest?.Url)];

    static Pick PickOf(SessionState state, Pane pane)
    {
        if (pane == Pane.PullRequests)
        {
            return new(state.MarkedPullRequests, state.PullRequestAnchor, state.PullRequestPosition.SelectedRow);
        }

        return new(state.Marked, state.Anchor, state.SelectedRow);
    }

    /// <summary>
    /// Puts what <see cref="RowPicks"/> made of a click or a key back in its list: the rows picked,
    /// the anchor, and the selection, scrolled into view.
    /// </summary>
    static SessionState Picked(SessionState state, Pane pane, Pick pick)
    {
        if (pane == Pane.PullRequests)
        {
            return FocusPullRequest(
                state with
                {
                    MarkedPullRequests = pick.Marked,
                    PullRequestAnchor = pick.Anchor
                },
                pick.Selected);
        }

        return Focus(
            state with
            {
                Marked = pick.Marked,
                Anchor = pick.Anchor
            },
            pick.Selected);
    }

    static SessionState Select(SessionState state, Pane pane, int row)
    {
        if (pane == Pane.PullRequests)
        {
            return SelectPullRequestRow(state, row);
        }

        return SelectRow(state, row);
    }

    public static SessionState NextRow(SessionState state)
    {
        if (state.ActivePane == Pane.PullRequests)
        {
            return SelectPullRequestRow(state, state.PullRequestPosition.SelectedRow + 1);
        }

        return SelectRow(state, state.SelectedRow + 1);
    }

    public static SessionState PreviousRow(SessionState state)
    {
        if (state.ActivePane == Pane.PullRequests)
        {
            return SelectPullRequestRow(state, state.PullRequestPosition.SelectedRow - 1);
        }

        return SelectRow(state, state.SelectedRow - 1);
    }

    /// <summary>
    /// Selects the row of the build with that key, and scrolls it into view. Unchanged where the
    /// build has no row: it can have finished, been filtered out, or been retried into a run of
    /// its own between the notification popping and the click on it, and moving the selection
    /// somewhere arbitrary reads worse than leaving it where the user left it.
    /// </summary>
    public static SessionState SelectBuild(SessionState state, string key)
    {
        var rows = RowProjection.Rows(state);
        for (var index = 0; index < rows.Length; index++)
        {
            if (rows[index].Build?.HasKey(key) == true)
            {
                return SelectRow(state, index);
            }
        }

        return state;
    }

    /// <summary>
    /// Scrolls the least amount that brings the selection into the body.
    /// </summary>
    static SessionState EnsureVisible(SessionState state)
    {
        var body = BodyRows(state);
        if (state.SelectedRow < state.ScrollTop)
        {
            return ScrollBuildsTo(state, state.SelectedRow);
        }

        if (state.SelectedRow >= state.ScrollTop + body)
        {
            return ScrollBuildsTo(state, state.SelectedRow - body + 1);
        }

        return state;
    }

    /// <summary>
    /// Keeps the scroll top and the selection inside the rows that exist. Enough when only the
    /// window, the scroll or the index changed; a transition that changes the rows goes through
    /// <see cref="Follow"/>, or the selection lands on whichever row took its place.
    /// </summary>
    static SessionState Clamp(SessionState state) =>
        Clamp(state, RowProjection.Rows(state).Length);

    /// <summary>
    /// For a caller that has projected the rows already. <see cref="Follow"/> projected them a
    /// third time here, and a poll applies inside the lock the frame loop takes every frame.
    /// </summary>
    static SessionState Clamp(SessionState state, int total)
    {
        var body = BodyRows(state);
        var maxTop = Math.Max(0, total - body);
        var top = Math.Clamp(state.ScrollTop, 0, maxTop);
        var selected = Math.Clamp(state.SelectedRow, 0, Math.Max(0, total - 1));
        if (top == state.ScrollTop &&
            selected == state.SelectedRow)
        {
            return state;
        }

        return state with
        {
            ScrollTop = top,
            SelectedRow = selected
        };
    }

    /// <summary>
    /// Re-applies the selection to rows that changed. A poll re-sorts the list, running first, and
    /// a closed group, a filter or a removed connection takes rows out, so the row at the selected
    /// index is often a different one afterwards. The selection keeps its row: the same pipeline on
    /// the same branch, else the row that now holds that run, as when a build passes and joins its
    /// project's closed group or a group splits, else the same pipeline when its latest run is on
    /// another branch now, else the nearest row above it that is still shown.
    /// <para>
    /// The menu does not follow. Moved, it would put a different item under the pointer; left in
    /// place, it would sit beside another build. Unless its row is still where it was drawn, it
    /// closes. Polling holds off while a menu is open, so this is the rare change that is not a
    /// poll's, or a menu left open past <see cref="ConnectionPoller.HoldLimit"/>.
    /// </para>
    /// <para>
    /// The rows picked out together keep their builds, being held by key, and lose those no longer
    /// shown, so a build that passed and left the page does not come back picked when it next fails.
    /// </para>
    /// </summary>
    /// <param name="polled">When the change is a poll's, which also records the positions it moved,
    /// from the rows projected here rather than projecting them twice more.</param>
    static SessionState Follow(SessionState before, SessionState after, DateTimeOffset? polled = null)
    {
        var previous = RowProjection.Rows(before);
        var rows = RowProjection.Rows(after);
        var indexes = new Dictionary<RowIdentity, int>();
        for (var index = 0; index < rows.Length; index++)
        {
            indexes.TryAdd(Identity(rows[index]), index);
        }

        var followed = Clamp(after with
        {
            SelectedRow = Locate(previous, rows, indexes, before.SelectedRow),
            Marked = RowPicks.StillShown(after.Marked, rows.Select(_ => _.Build?.Key))
        }, rows.Length);
        if (followed.Menu is {Pane: Pane.Builds} menu &&
            (followed.ScrollTop != before.ScrollTop ||
             menu.Row >= previous.Length ||
             !indexes.TryGetValue(Identity(previous[menu.Row]), out var row) ||
             row != menu.Row))
        {
            followed = followed with
            {
                Menu = null
            };
        }

        if (polled is { } now)
        {
            return Moved(before, previous, followed, rows, now);
        }

        return followed;
    }

    static int Locate(ImmutableArray<Row> previous, ImmutableArray<Row> rows, Dictionary<RowIdentity, int> indexes, int selected)
    {
        if (selected < 0 ||
            selected >= previous.Length)
        {
            return selected;
        }

        if (indexes.TryGetValue(Identity(previous[selected]), out var index))
        {
            return index;
        }

        var builds = previous[selected].Builds;
        // A row showing the run itself beats an open group's row, which stands for it too.
        foreach (var build in builds)
        {
            for (var candidate = 0; candidate < rows.Length; candidate++)
            {
                if (rows[candidate].Build is { } shown &&
                    shown.SameKey(build))
                {
                    return candidate;
                }
            }
        }

        foreach (var build in builds)
        {
            for (var candidate = 0; candidate < rows.Length; candidate++)
            {
                if (rows[candidate].Builds.Any(_ => _.SameKey(build)))
                {
                    return candidate;
                }
            }
        }

        foreach (var build in builds)
        {
            for (var candidate = 0; candidate < rows.Length; candidate++)
            {
                if (rows[candidate].Builds.Any(_ => _.SamePipeline(build)))
                {
                    return candidate;
                }
            }
        }

        for (var above = selected - 1; above >= 0; above--)
        {
            if (indexes.TryGetValue(Identity(previous[above]), out index))
            {
                return index;
            }
        }

        return 0;
    }

    /// <summary>
    /// A build is the same row whether it stands alone or under its open group, so a build joining
    /// a group, or a group opening around the selection, keeps the selection on that build. The
    /// key's parts rather than the key, which cost every build's row two strings each time the rows
    /// moved. A group keeps its <see cref="GroupKey.Id"/>, which is what ignores the project's case.
    /// </summary>
    static RowIdentity Identity(Row row)
    {
        if (row.Build is { } build)
        {
            return (build.ConnectionId, build.PipelineId, build.Branch ?? "", null);
        }

        return (null, null, null, row.Group!.Id);
    }

    /// <summary>
    /// The selected build's row, or null while the pull requests have the keyboard: every command
    /// that reads this acts on a build, and with the builds out of sight, Retry from the keyboard
    /// retried whichever one was last selected there.
    /// </summary>
    public static Row? SelectedRow(SessionState state)
    {
        if (state.ActivePane != Pane.Builds)
        {
            return null;
        }

        var rows = RowProjection.Rows(state);
        if (state.SelectedRow < 0 ||
            state.SelectedRow >= rows.Length)
        {
            return null;
        }

        return rows[state.SelectedRow];
    }

    public static Build? SelectedBuild(SessionState state) =>
        SelectedRow(state)?.Build;

    public static Build? SelectedBlocker(SessionState state) =>
        SelectedRow(state)?.Blocker;

    // Filter box

    /// <summary>
    /// Narrows the rows to the builds matching what was typed. The selection keeps its build while
    /// that still shows, and is scrolled into view: every letter moves the rows under it, and a
    /// selection left above or below the body reads as lost. A change to what is matched opens
    /// every pull request header closed under the filter before it, as the first letter did.
    /// </summary>
    public static SessionState Search(SessionState state, string text)
    {
        if (state.Search == text)
        {
            return state;
        }

        var closed = state.ClosedWhileFiltering;
        if (!closed.IsEmpty &&
            !string.Equals(state.Search.Trim(), text.Trim(), StringComparison.Ordinal))
        {
            closed = closed.Clear();
        }

        var searched = EnsureVisible(Follow(state, state with
        {
            Search = text,
            ClosedWhileFiltering = closed
        }));
        return FollowPullRequests(state, searched);
    }

    // Groups

    /// <summary>
    /// Opens a group or closes it. The selection moves to the group's own row, since the rows
    /// under the cursor change either way and a member row would vanish on closing.
    /// <para>
    /// A run set's id is one push's, so it means nothing once that push has finished. Those of
    /// sets no longer shown go at every toggle, or each push someone opened would stay in the
    /// settings file for good. Shown as the rows stand before the filter box narrows them: a set
    /// the filter hides, or leaves one run of, which makes no group, is still a push in progress,
    /// and closing it there had it shut again once the filter was cleared.
    /// </para>
    /// </summary>
    public static SessionState ToggleGroup(SessionState state, GroupKey key)
    {
        var open = state.Settings.OpenGroups;
        var removed = open.Remove(key.Id);
        var toggled = ReferenceEquals(removed, open)
            ? open.Add(key.Id)
            : removed;
        if (toggled.Any(_ => _.StartsWith(GroupKey.RunSetPrefix, StringComparison.Ordinal)))
        {
            var unfiltered = state with
            {
                Search = ""
            };
            var shown = RowProjection.Rows(unfiltered)
                .Where(_ => _.Group is {IsRunSet: true})
                .Select(_ => _.Group!.Id)
                .Append(key.Id)
                .ToHashSet();
            toggled = toggled.Except(toggled.Where(_ => _.StartsWith(GroupKey.RunSetPrefix, StringComparison.Ordinal) && !shown.Contains(_)).ToList());
        }
        var next = state with
        {
            Settings = state.Settings with
            {
                OpenGroups = toggled
            }
        };
        var rows = RowProjection.Rows(next);
        for (var index = 0; index < rows.Length; index++)
        {
            if (rows[index] is {Kind: RowKind.Group, Group: { } group} &&
                group.Id == key.Id)
            {
                return SelectRow(next, index);
            }
        }

        return Clamp(next);
    }

    // Window

    /// <summary>
    /// Where the head says its window settled, kept in the settings for the next start. Nothing
    /// here moves the window: the head read the placement once, to open it there, and the desktop
    /// has had it since.
    /// </summary>
    public static SessionState PlaceWindow(SessionState state, WindowPlacement placement) =>
        state with
        {
            Settings = state.Settings with
            {
                Window = placement
            }
        };

    /// <summary>
    /// The head says its window was minimized or restored. The same value again is the same
    /// state, since a head reports this on every poll and a new state would rebuild the screen.
    /// </summary>
    public static SessionState Minimize(SessionState state, bool minimized)
    {
        if (state.Minimized == minimized)
        {
            return state;
        }

        return state with
        {
            Minimized = minimized
        };
    }

    // Context menu

    public static SessionState OpenMenu(SessionState state, int row)
    {
        var rows = RowProjection.Rows(state);
        if (row < 0 ||
            row >= rows.Length)
        {
            return state;
        }

        var target = rows[row];
        // On one of several rows picked out together, the menu is theirs, and they stay picked.
        // On any other row it is that row's alone, and the rest are let go, as in any list.
        if (target.Build is { } picked &&
            Marked(state) is {IsEmpty: false} marked &&
            marked.Any(_ => _.SameKey(picked)))
        {
            return Focus(state, row) with
            {
                Menu = new(row, MarkedItems(state, marked))
            };
        }

        var items = ImmutableArray.CreateBuilder<MenuItem>();
        if (target.Kind == RowKind.Group)
        {
            items.Add(new(target.Expanded ? "Collapse" : "Expand", CommandKind.ToggleGroup));
            if (LocalRepos.Shared(state.LocalRepos, target.Members) is not null)
            {
                items.Add(new("Open directory", CommandKind.OpenRepoDirectory));
            }

            items.Add(new("Refresh", CommandKind.Refresh));
            // A run set is no grouping someone chose, so nothing here widens or undoes one; what
            // its members share instead is the branch and the pull request.
            if (target.Group!.IsRunSet)
            {
                var first = target.Members[0];
                if (first.BranchUrl is not null)
                {
                    items.Add(new("Open branch", CommandKind.OpenBranch));
                }

                if (first.PullRequestUrl is not null)
                {
                    items.Add(new("Open pull request", CommandKind.OpenPullRequest));
                }

                AddExcludes(items, state, target.Builds);
                return SelectRow(state, row) with
                {
                    Menu = new(row, Divided(items.ToImmutable()))
                };
            }

            // A group is as good a place to widen the grouping from as a row is: a repository
            // group of one project's workflows is exactly what someone looking at
            // "TheProject.Messages" wants folded into "TheProject".
            AddGrouping(items, state, target.Group!.Project);
            // Where the group is one someone asked for, the row it is on is where they would
            // undo it: the options page holds the list, but nothing there says which row it made.
            if (Prefix(state, target.Group.Project) is { } named)
            {
                items.Add(new($"Stop grouping: {named}", CommandKind.RemoveGroupPrefix, named));
            }

            AddOrgGrouping(items, state, target.Builds);
        }
        else if (target.Build is { } build)
        {
            items.Add(new("Open build", CommandKind.OpenBuild));
            if (target.Blocker is { } opened)
            {
                items.Add(new($"Open running build: {opened.RunNumberLabel()}".TrimEnd(':', ' '), CommandKind.OpenBlocker));
            }

            if (build.BranchUrl is not null)
            {
                items.Add(new("Open branch", CommandKind.OpenBranch));
            }

            if (build.PullRequestUrl is not null)
            {
                items.Add(new("Open pull request", CommandKind.OpenPullRequest));
            }

            items.Add(new("Copy build URL", CommandKind.CopyBuildUrl));
            if (build.LogCopyable())
            {
                items.Add(new("Copy log", CommandKind.CopyLog));
            }

            // Named as the chip is while it collects, so the menu does not offer a second download
            // of what the row already shows is on its way. The fix collects the same files, so it
            // goes for as long as either is collecting. It is offered here alone, never as a chip:
            // a build's row has room for one AI button, and that one's prompt asks for no change.
            if (build.LogCopyable() &&
                LocalRepos.Find(state.LocalRepos, build) is not null)
            {
                if (IsTriaging(state, build))
                {
                    items.Add(new("Triaging", CommandKind.Triage));
                }
                else
                {
                    items.Add(new("Triage", CommandKind.Triage));
                    items.Add(new("Fix", CommandKind.Fix));
                }
            }

            if (build.Retryable())
            {
                items.Add(new("Retry", CommandKind.Retry));
            }

            if (build.CanCancel)
            {
                items.Add(new("Cancel build", CommandKind.Cancel));
            }

            if (target.Blocker is {CanCancel: true} blocker)
            {
                items.Add(new($"Cancel running build: {blocker.RunNumberLabel()}".TrimEnd(':', ' '), CommandKind.CancelBlocker));
            }

            if (build.CanRunNext(ProviderDescriptors.Get(target.Connection!.ProviderId)))
            {
                items.Add(new("Run next", CommandKind.RunNext));
            }

            if (LocalRepos.Find(state.LocalRepos, build) is not null)
            {
                items.Add(new("Open directory", CommandKind.OpenRepoDirectory));
            }

            if (GitHubDesktop.CloneLink(state, build) is not null)
            {
                items.Add(new("Clone in GitHub Desktop", CommandKind.CloneRepo));
            }

            if (target is {Kind: RowKind.Member, Group: { } group})
            {
                items.Add(new($"Collapse {group.Project}", CommandKind.ToggleGroup));
            }

            items.Add(new("Refresh", CommandKind.Refresh));
            AddGrouping(items, state, build.ShortRepoName());
            AddOrgGrouping(items, state, target.Builds);
            if (build.Status == BuildStatus.Failed)
            {
                foreach (var days in Deferrals.Days)
                {
                    items.Add(new(Deferrals.Label(days), CommandKind.Defer, days.ToString(CultureInfo.InvariantCulture)));
                }
            }
        }

        AddExcludes(items, state, target.Builds);
        return SelectRow(state, row) with
        {
            Menu = new(row, Divided(items.ToImmutable()))
        };
    }

    /// <summary>
    /// The menu of several builds picked out together. Only what applies to at least one of them is
    /// offered, and each item acts on those it applies to and says how many, so Retry beside a
    /// build still running names the failed ones it will run again rather than promising all of
    /// them. What makes sense of one build alone is left out: its log, its triage, its branch, the
    /// run blocking it and its place in a queue, the last because the order several would be moved
    /// to the front in is the order of their requests, which nobody chose. The excludes are those
    /// the builds all share, as a group's are, since one filter has to drop every one of them.
    /// </summary>
    static ImmutableArray<MenuItem> MarkedItems(SessionState state, ImmutableArray<Build> builds)
    {
        var items = ImmutableArray.CreateBuilder<MenuItem>();
        items.Add(new($"Open {ScreenBuilder.Plural(builds.Length, "build")}", CommandKind.OpenBuild));
        items.Add(new($"Copy {ScreenBuilder.Plural(builds.Length, "build URL")}", CommandKind.CopyBuildUrl));
        var retryable = builds.Count(_ => _.Retryable());
        if (retryable > 0)
        {
            items.Add(new($"Retry {ScreenBuilder.Plural(retryable, "build")}", CommandKind.Retry));
        }

        var cancellable = builds.Count(_ => _.CanCancel);
        if (cancellable > 0)
        {
            items.Add(new($"Cancel {ScreenBuilder.Plural(cancellable, "build")}", CommandKind.Cancel));
        }

        if (LocalRepos.Shared(state.LocalRepos, builds) is not null)
        {
            items.Add(new("Open directory", CommandKind.OpenRepoDirectory));
        }

        items.Add(new("Refresh", CommandKind.Refresh));
        AddOrgGrouping(items, state, builds);
        var failed = builds.Count(_ => _.Status == BuildStatus.Failed);
        if (failed > 0)
        {
            foreach (var days in Deferrals.Days)
            {
                items.Add(new($"Defer {ScreenBuilder.Plural(failed, "failure")} for {Deferrals.Span(days)}", CommandKind.Defer, days.ToString(CultureInfo.InvariantCulture)));
            }
        }

        AddExcludes(items, state, builds);
        return Divided(items.ToImmutable());
    }

    /// <summary>
    /// An exclude for each thing every build of the row shares. A build shares all of its own; a
    /// group offers what its members agree on, such as the one repository whose workflows it
    /// folds together. What they differ on is left out rather than taken from the first member,
    /// which would hide that one and leave the rest of the group standing.
    /// </summary>
    static void AddExcludes(ImmutableArray<MenuItem>.Builder items, SessionState state, ImmutableArray<Build> builds)
    {
        // What is excluded, then which one of them: a name that runs long, as a repository's does,
        // pushes the word that says what it is off the end of a narrow menu.
        var pipeline = SharedPipeline(state, builds);
        if (pipeline is { } shown)
        {
            items.Add(new($"Exclude {shown.Noun}: {shown.Name}", CommandKind.ExcludePipeline));
        }

        if (SharedBranch(builds) is { } branch)
        {
            items.Add(new($"Exclude branch: {branch}", CommandKind.ExcludeBranch));
        }

        // Where the provider has nothing above the pipeline, such as Bitbucket and Travis, the
        // repo is the pipeline, and a second item would exclude what the first one does.
        if (SharedRepo(builds) is { } repo &&
            repo != pipeline?.Name)
        {
            items.Add(new($"Exclude repo: {repo}", CommandKind.ExcludeRepo));
        }

        // Offered even where the repo item is not: a service whose pipeline is the repository,
        // such as Bitbucket, still has a workspace above it worth dropping whole.
        if (SharedOrg(state, builds) is { } org)
        {
            items.Add(new($"Exclude {org.Noun}: {org.Name}", CommandKind.ExcludeOrg));
        }
    }

    /// <summary>
    /// A line above each item that does a different kind of thing from the one before it, by
    /// <see cref="Section"/>. Run together, Retry and Cancel build sat between Copy log and Refresh,
    /// and the excludes followed Refresh straight on, one slip from either.
    /// </summary>
    static ImmutableArray<MenuItem> Divided(ImmutableArray<MenuItem> items)
    {
        var divided = items.ToBuilder();
        for (var index = 1; index < divided.Count; index++)
        {
            if (Section(divided[index].Command) != Section(divided[index - 1].Command))
            {
                divided[index] = divided[index] with
                {
                    SeparatorAbove = true
                };
            }
        }

        return divided.ToImmutable();
    }

    /// <summary>
    /// The kind of thing a menu item does, in the order the menu offers them: what to look at or
    /// copy, what changes a service's builds, what changes this machine or this window, what hides
    /// a failure for a while, and what hides rows for good. A group's menu has only the third and
    /// the last, so one line.
    /// </summary>
    static int Section(CommandKind command) =>
        command switch
        {
            CommandKind.Retry or
                CommandKind.Cancel or
                CommandKind.CancelBlocker or
                CommandKind.RunNext => 1,
            CommandKind.OpenRepoDirectory or
                CommandKind.CloneRepo or
                CommandKind.ToggleGroup or
                CommandKind.Refresh or
                CommandKind.GroupByPrefix or
                CommandKind.RemoveGroupPrefix or
                CommandKind.ToggleGroupByOrg => 2,
            CommandKind.Defer => 3,
            CommandKind.ExcludePipeline or
                CommandKind.ExcludeBranch or
                CommandKind.ExcludeRepo or
                CommandKind.ExcludeOrg => 4,
            _ => 0
        };

    /// <summary>
    /// The drop down of the chips a narrow row had no room for: every chip of the build from
    /// <paramref name="from"/> on. Taken from the build as it is now, and by kind rather than by
    /// position, so it never offers a chip the build lost since the row was drawn, such as Cancel
    /// on a build that has finished.
    /// </summary>
    public static SessionState OpenOverflow(SessionState state, int row, ChipKind from)
    {
        var rows = RowProjection.Rows(state);
        if (row < 0 ||
            row >= rows.Length ||
            rows[row].Build is not { } build)
        {
            return state;
        }

        var items = RowChips.From(RowChips.Of(build, ProviderDescriptors.Get(rows[row].Connection!.ProviderId), state.LocalRepos, IsTriaging(state, build), cloneable: GitHubDesktop.CloneLink(state, build) is not null), from)
            .Select(_ => new MenuItem(_.Label, RowChips.Command(_.Kind)))
            .ToImmutableArray();
        if (items.Length == 0)
        {
            return state;
        }

        return SelectRow(state, row) with
        {
            Menu = new(row, items, Overflow: true)
        };
    }

    public static SessionState CloseMenu(SessionState state)
    {
        if (state.Menu is null)
        {
            return state;
        }

        return state with
        {
            Menu = null
        };
    }

    /// <summary>
    /// The chosen item's command and its <see cref="MenuItem.Target"/>, which is the only thing
    /// left of the menu once it closes: a Group by prefix item is one of several whose command is
    /// the same, and the row they were opened on does not say which was clicked.
    /// </summary>
    public static (SessionState State, CommandKind Command, string? Target) ChooseMenuItem(SessionState state, int index)
    {
        if (state.Menu is null ||
            index < 0 ||
            index >= state.Menu.Items.Length)
        {
            return (CloseMenu(state), CommandKind.None, null);
        }

        var item = state.Menu.Items[index];
        return (CloseMenu(Aimed(state, state.Menu)), item.Command, item.Target);
    }

    /// <summary>
    /// The selection put back on the row the menu was opened on. An item acts on the selection,
    /// and an arrow pressed while the menu was up moved it without closing the menu, which a head
    /// that draws the menu itself still passes on: Retry chosen from one build's menu then retried
    /// the build the selection had moved to. The rows picked out with it stay picked, as they do
    /// when the menu opens on one of them.
    /// </summary>
    static SessionState Aimed(SessionState state, MenuState menu)
    {
        if (menu.Pane == Pane.PullRequests)
        {
            if (state.PullRequestPosition.SelectedRow == menu.Row)
            {
                return state;
            }

            return FocusPullRequest(state, menu.Row);
        }

        if (state.SelectedRow == menu.Row)
        {
            return state;
        }

        return Focus(state, menu.Row);
    }

    // Hover

    /// <summary>
    /// The button of a row the pointer is on, or <paramref name="row"/> below zero for none. Held
    /// as state rather than left to the head because it is the poller that has to know: the rows
    /// stay still while a pointer is on its way to a chip. See <see cref="SessionState.HoldsRows"/>.
    /// <para>
    /// The same state comes back while the pointer stays on the same button, as it does for most of
    /// the frames a hover lasts. A new one every frame would rebuild the screen, and on Windows
    /// repaint every row, sixty times a second. See <see cref="ScreenCache"/>.
    /// </para>
    /// </summary>
    public static SessionState Hover(SessionState state, int row, ChipKind chip) =>
        Hover(state, Pane.Builds, row, chip);

    /// <param name="pane">The list <paramref name="row"/> counts in.</param>
    public static SessionState Hover(SessionState state, Pane pane, int row, ChipKind chip)
    {
        if (row < 0 ||
            chip == ChipKind.None)
        {
            if (state.Hover is null)
            {
                return state;
            }

            return state with
            {
                Hover = null
            };
        }

        if (state.Hover is { } hover &&
            hover.Row == row &&
            hover.Chip == chip &&
            hover.Pane == pane)
        {
            return state;
        }

        return state with
        {
            Hover = new(row, chip, Pane: pane)
        };
    }

    /// <summary>
    /// The click the hover was holding the rows still for has happened, so they are let go. See
    /// <see cref="HoverState.Clicked"/>.
    /// </summary>
    public static SessionState HoverClicked(SessionState state)
    {
        if (state.Hover is not {Clicked: false} hover)
        {
            return state;
        }

        return state with
        {
            Hover = hover with
            {
                Clicked = true
            }
        };
    }

    // Panes

    /// <summary>
    /// Shows a list behind the tabs, or gives it the keyboard side by side. Nothing where the page
    /// holds the builds alone, so a stale tab click cannot leave the keyboard on a list no one can
    /// see. A menu or a hover belongs to the list it was on, and goes with the switch.
    /// </summary>
    public static SessionState ShowPane(SessionState state, Pane pane)
    {
        if (state.Pane == pane ||
            Panes.Arrangement(state) == PaneArrangement.Single)
        {
            return state;
        }

        return state with
        {
            Pane = pane,
            Menu = null,
            Hover = null
        };
    }

    public static SessionState NextPane(SessionState state)
    {
        if (state.ActivePane == Pane.Builds)
        {
            return ShowPane(state, Pane.PullRequests);
        }

        return ShowPane(state, Pane.Builds);
    }

    // Pull request list

    /// <summary>
    /// Selects a row of the pull requests, letting go of any picked out with it, as
    /// <see cref="SelectRow"/> does the builds'.
    /// </summary>
    public static SessionState SelectPullRequestRow(SessionState state, int row) =>
        FocusPullRequest(Unmark(state, Pane.PullRequests), row);

    /// <summary>
    /// Moves the pull requests' selection without letting go of the rows picked out with it, as
    /// <see cref="Focus"/> does the builds'.
    /// </summary>
    static SessionState FocusPullRequest(SessionState state, int row) =>
        MovePullRequests(state, state.PullRequestPosition with
        {
            SelectedRow = row
        }, ensureVisible: true);

    public static PullRequestRow? SelectedPullRequestRow(SessionState state)
    {
        var rows = PullRequestProjection.Rows(state);
        var selected = state.PullRequestPosition.SelectedRow;
        if (selected < 0 ||
            selected >= rows.Length)
        {
            return null;
        }

        return rows[selected];
    }

    public static PullRequest? SelectedPullRequest(SessionState state) =>
        SelectedPullRequestRow(state)?.PullRequest;

    /// <summary>
    /// Keeps the pull request list's position inside its rows, and with
    /// <paramref name="ensureVisible"/> scrolls the least amount that brings the selection into the
    /// body. The same state where nothing moved, since the clock rebuilds the screen for a new one.
    /// </summary>
    static SessionState MovePullRequests(SessionState state, ListPosition position, bool ensureVisible = false)
    {
        var total = PullRequestProjection.Rows(state).Length;
        var body = BodyRows(state);
        var selected = Math.Clamp(position.SelectedRow, 0, Math.Max(0, total - 1));
        var top = position.ScrollTop;
        if (ensureVisible)
        {
            if (selected < top)
            {
                top = selected;
            }
            else if (selected >= top + body)
            {
                top = selected - body + 1;
            }
        }

        var clamped = new ListPosition(selected, Math.Clamp(top, 0, Math.Max(0, total - body)));
        if (clamped == state.PullRequestPosition)
        {
            return state;
        }

        return state with
        {
            PullRequestPosition = clamped
        };
    }

    /// <summary>
    /// Re-applies the pull request list's selection to rows that changed, as <see cref="Follow"/>
    /// does the builds': a poll re-sorts the list, and a filter or an exclude takes rows out, so the
    /// row at the selected index is often another one afterwards. The selection keeps its pull
    /// request, or its section's header, else stays at its index. A menu on the list closes unless
    /// its row is still where it was drawn, since moved, it would put another item under the
    /// pointer. The rows picked out together lose those no longer shown, as the builds' do.
    /// </summary>
    static SessionState FollowPullRequests(SessionState before, SessionState after)
    {
        var previous = PullRequestProjection.Rows(before);
        var rows = PullRequestProjection.Rows(after);
        if (previous == rows)
        {
            return after;
        }

        var selected = before.PullRequestPosition.SelectedRow;
        var index = IndexOf(rows, previous, selected);
        var followed = MovePullRequests(after with
        {
            MarkedPullRequests = RowPicks.StillShown(after.MarkedPullRequests, Keys(rows))
        }, after.PullRequestPosition with
        {
            SelectedRow = index < 0 ? selected : index
        }, ensureVisible: index >= 0);
        if (followed.Menu is {Pane: Pane.PullRequests} menu &&
            (followed.PullRequestPosition.ScrollTop != before.PullRequestPosition.ScrollTop ||
             IndexOf(rows, previous, menu.Row) != menu.Row))
        {
            followed = CloseMenu(followed);
        }

        return followed;
    }

    /// <summary>
    /// Where the row at <paramref name="index"/> of <paramref name="previous"/> is in
    /// <paramref name="rows"/>, by its pull request or alert or its section, or -1 where it is gone.
    /// </summary>
    static int IndexOf(ImmutableArray<PullRequestRow> rows, ImmutableArray<PullRequestRow> previous, int index)
    {
        if (index < 0 ||
            index >= previous.Length)
        {
            return -1;
        }

        var row = previous[index];
        for (var candidate = 0; candidate < rows.Length; candidate++)
        {
            var other = rows[candidate];
            if (!row.IsHeader)
            {
                if (string.Equals(other.Url, row.Url, StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }

                continue;
            }

            if (other.IsHeader &&
                other.SameHeader(row))
            {
                return candidate;
            }
        }

        return -1;
    }

    /// <summary>
    /// Opens a section of the pull request list or closes it, by the one header it has.
    /// </summary>
    public static SessionState ToggleSection(SessionState state, PullRequestSection section) =>
        ToggleSection(state, new PullRequestRow(RowKind.Group, section, null, SectionName(section)));

    /// <summary>
    /// Opens a header of the pull request list or closes it, a section's or one repository's
    /// others', and selects it, since the rows under the cursor change either way and a pull
    /// request's row would vanish on closing. <paramref name="row"/> is the header or a row under
    /// it. Under a filter, which opens every header, it is closed only while the filter holds, in
    /// <see cref="SessionState.ClosedWhileFiltering"/>, so how it was left without one is kept.
    /// </summary>
    public static SessionState ToggleSection(SessionState state, PullRequestRow row)
    {
        SessionState next;
        if (PullRequestProjection.Filtering(state))
        {
            var id = row.HeaderId;
            var reopened = state.ClosedWhileFiltering.Remove(id);
            next = state with
            {
                ClosedWhileFiltering = ReferenceEquals(reopened, state.ClosedWhileFiltering)
                    ? state.ClosedWhileFiltering.Add(id)
                    : reopened
            };
        }
        else if (row is {Section: PullRequestSection.Others, Repo: { } repo})
        {
            var shut = state.OpenedOtherRepos.Remove(repo);
            next = state with
            {
                OpenedOtherRepos = ReferenceEquals(shut, state.OpenedOtherRepos)
                    ? state.OpenedOtherRepos.Add(repo)
                    : shut
            };
        }
        else
        {
            var opened = state.ClosedSections.Remove(row.Section);
            next = state with
            {
                ClosedSections = ReferenceEquals(opened, state.ClosedSections)
                    ? state.ClosedSections.Add(row.Section)
                    : opened
            };
        }

        var rows = PullRequestProjection.Rows(next);
        for (var index = 0; index < rows.Length; index++)
        {
            if (rows[index].IsHeader &&
                rows[index].SameHeader(row))
            {
                return SelectPullRequestRow(next, index);
            }
        }

        return MovePullRequests(next, next.PullRequestPosition);
    }

    /// <summary>
    /// The context menu of a row of the pull request list. A pull request's row offers what its
    /// links and chips do, its URL to copy, the deferrals a failed build's row offers, and the
    /// excludes a build's row offers for its repository, which take its builds with it: the filters
    /// are one list for both. Nothing that changes a service's builds, since a pull request's row
    /// stands for none. A header's is that of every pull request under it, as if each were picked
    /// out, so one repository's others can be opened, deferred or excluded together.
    /// </summary>
    public static SessionState OpenPullRequestMenu(SessionState state, int row)
    {
        var rows = PullRequestProjection.Rows(state);
        if (row < 0 ||
            row >= rows.Length)
        {
            return state;
        }

        var target = rows[row];
        // On one of several picked out together, the menu is theirs, as it is on the builds.
        if (target.PullRequest is { } picked &&
            MarkedPullRequests(state) is {IsEmpty: false} marked &&
            marked.Any(_ => string.Equals(_.Url, picked.Url, StringComparison.OrdinalIgnoreCase)))
        {
            return FocusPullRequest(state, row) with
            {
                Menu = new(row, MarkedPullRequestItems(state, marked), Pane: Pane.PullRequests)
            };
        }

        var items = ImmutableArray.CreateBuilder<MenuItem>();
        if (target.Alert is { } alert)
        {
            AddAlertItems(state, alert, target.Name, items);
        }
        else if (target.PullRequest is not { } pullRequest)
        {
            MenuItem toggle = new(target.Expanded ? "Collapse" : "Expand", CommandKind.ToggleGroup);
            // A header stands for its pull requests, open or closed, so its menu is theirs, as it
            // would be with every one of them picked out, beside the collapse that is its own.
            if (!target.Members.IsDefaultOrEmpty)
            {
                return SelectPullRequestRow(state, row) with
                {
                    Menu = new(row, MarkedPullRequestItems(state, target.Members, toggle), Pane: Pane.PullRequests)
                };
            }

            items.Add(toggle);
            items.Add(new("Refresh", CommandKind.Refresh));
        }
        else
        {
            items.Add(new("Open pull request", CommandKind.OpenPullRequest));
            items.Add(new("Open repo", CommandKind.OpenRepo));
            items.Add(new("Copy pull request URL", CommandKind.CopyBuildUrl));
            if (PullRequestChips.Directory(state, pullRequest) is not null)
            {
                // Named as the chip is, so the menu says which of the two prompts it opens.
                items.Add(new(PullRequestPrompt.Label(pullRequest), CommandKind.Triage));
                // Here alone rather than as a chip, as a failed build's is, and only for one of the
                // user's own with something to fix: a review is of someone else's change, or of one
                // with nothing wrong with it yet.
                if (PullRequestPrompt.Triages(pullRequest))
                {
                    items.Add(new("Fix", CommandKind.Fix));
                }

                items.Add(new("Open directory", CommandKind.OpenRepoDirectory));
            }
            else if (GitHubDesktop.CloneLink(state, pullRequest) is not null)
            {
                items.Add(new("Clone in GitHub Desktop", CommandKind.CloneRepo));
            }

            items.Add(new($"Collapse {target.Name}", CommandKind.ToggleGroup));
            items.Add(new("Refresh", CommandKind.Refresh));
            foreach (var days in Deferrals.Days)
            {
                items.Add(new(Deferrals.Label(days), CommandKind.Defer, days.ToString(CultureInfo.InvariantCulture)));
            }

            items.Add(new($"Exclude repo: {pullRequest.RepoName}", CommandKind.ExcludeRepo));
            if (PullRequestOrg(state, pullRequest) is { } org)
            {
                items.Add(new($"Exclude {org.Noun}: {org.Name}", CommandKind.ExcludeOrg));
            }
        }

        return SelectPullRequestRow(state, row) with
        {
            Menu = new(row, Divided(items.ToImmutable()), Pane: Pane.PullRequests)
        };
    }

    /// <summary>
    /// The context menu of a code scanning alert's row: what a pull request's offers, less what an
    /// alert has no answer to. It cannot be deferred, since a deferral ends when someone moves what
    /// was put off, and an alert only ever goes by being fixed or dismissed on GitHub.
    /// </summary>
    static void AddAlertItems(SessionState state, CodeAlert alert, string section, ImmutableArray<MenuItem>.Builder items)
    {
        items.Add(new("Open alert", CommandKind.OpenPullRequest));
        items.Add(new("Open repo", CommandKind.OpenRepo));
        items.Add(new("Copy alert URL", CommandKind.CopyBuildUrl));
        if (AlertChips.Directory(state, alert) is not null)
        {
            items.Add(new(AlertPrompt.Label, CommandKind.Triage));
            items.Add(new("Open directory", CommandKind.OpenRepoDirectory));
        }
        else if (GitHubDesktop.CloneLink(state, alert) is not null)
        {
            items.Add(new("Clone in GitHub Desktop", CommandKind.CloneRepo));
        }

        items.Add(new($"Collapse {section}", CommandKind.ToggleGroup));
        items.Add(new("Refresh", CommandKind.Refresh));
        items.Add(new($"Exclude repo: {alert.RepoName}", CommandKind.ExcludeRepo));
        if (RepoOrg(state, alert.ConnectionId, alert.RepoName) is { } org)
        {
            items.Add(new($"Exclude {org.Noun}: {org.Name}", CommandKind.ExcludeOrg));
        }
    }

    /// <summary>
    /// The context menu of several pull requests picked out together, as <see cref="MarkedItems"/>
    /// is of several builds: each item acts on every one of them and says how many. What makes
    /// sense of one alone is left out: its prompt, which hands one pull request to an assistant,
    /// its clone, and the collapse of its section, which several can span. The directory and the
    /// excludes are offered where they all share one, since one filter has to drop every one of
    /// them, and opening one of several checkouts would be opening one picked at random.
    /// <paramref name="toggle"/> is a header's own collapse, where the pull requests are a header's.
    /// </summary>
    static ImmutableArray<MenuItem> MarkedPullRequestItems(SessionState state, ImmutableArray<PullRequest> pullRequests, MenuItem? toggle = null)
    {
        var items = ImmutableArray.CreateBuilder<MenuItem>();
        items.Add(new($"Open {ScreenBuilder.Plural(pullRequests.Length, "pull request")}", CommandKind.OpenPullRequest));
        var repos = pullRequests.Select(_ => _.RepoUrl).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        items.Add(new(repos == 1 ? "Open repo" : $"Open {ScreenBuilder.Plural(repos, "repo")}", CommandKind.OpenRepo));
        items.Add(new($"Copy {ScreenBuilder.Plural(pullRequests.Length, "pull request URL")}", CommandKind.CopyBuildUrl));
        if (PullRequestChips.SharedDirectory(state, pullRequests) is not null)
        {
            items.Add(new("Open directory", CommandKind.OpenRepoDirectory));
        }

        if (toggle is not null)
        {
            items.Add(toggle);
        }

        items.Add(new("Refresh", CommandKind.Refresh));
        foreach (var days in Deferrals.Days)
        {
            items.Add(new($"Defer {ScreenBuilder.Plural(pullRequests.Length, "pull request")} for {Deferrals.Span(days)}", CommandKind.Defer, days.ToString(CultureInfo.InvariantCulture)));
        }

        if (Shared(pullRequests, _ => _.RepoName) is { } repo)
        {
            items.Add(new($"Exclude repo: {repo}", CommandKind.ExcludeRepo));
        }

        if (SharedPullRequestOrg(state, pullRequests) is { } org)
        {
            items.Add(new($"Exclude {org.Noun}: {org.Name}", CommandKind.ExcludeOrg));
        }

        return Divided(items.ToImmutable());
    }

    /// <summary>
    /// The drop down of the chips a narrow row of the pull request list had no room for, from the
    /// pull request or alert as it is now, as <see cref="OpenOverflow"/> is for a build's.
    /// </summary>
    public static SessionState OpenPullRequestOverflow(SessionState state, int row, ChipKind from)
    {
        var chips = PullRequestProjection.At(state, row) switch
        {
            {PullRequest: { } pullRequest} => PullRequestChips.Of(state, pullRequest),
            {Alert: { } alert} => AlertChips.Of(state, alert),
            _ => []
        };
        var items = RowChips.From(chips, from)
            .Select(_ => new MenuItem(_.Label, RowChips.Command(_.Kind)))
            .ToImmutableArray();
        if (items.Length == 0)
        {
            return state;
        }

        return SelectPullRequestRow(state, row) with
        {
            Menu = new(row, items, Overflow: true, Pane: Pane.PullRequests)
        };
    }

    /// <summary>
    /// What a section's header calls it, and its menu's Collapse. Each repository's others are
    /// named for it, by <see cref="PullRequestProjection"/>.
    /// </summary>
    public static string SectionName(PullRequestSection section) =>
        section switch
        {
            PullRequestSection.Review => "To review",
            PullRequestSection.Yours => "Yours",
            PullRequestSection.Others => "Others",
            PullRequestSection.Alerts => "Code scanning",
            _ => "Waiting on review"
        };

    /// <summary>
    /// "Exclude repo" on an alert's row. The one rule for builds, pull requests and alerts alike, so
    /// all of the repository's go with it.
    /// </summary>
    public static SessionState ExcludeAlertRepo(SessionState state, CodeAlert alert) =>
        Exclude(state, FilterTarget.Repo, alert.RepoName, $"{alert.RepoName} repo");

    public static SessionState ExcludeAlertOrg(SessionState state, CodeAlert alert) =>
        ExcludeRepoOrg(state, alert.ConnectionId, alert.RepoName);

    /// <summary>
    /// The context menu's "Exclude repo" on a pull request's row. The rule is the one a build's row
    /// adds, so the repository's builds go with it.
    /// </summary>
    public static SessionState ExcludePullRequestRepo(SessionState state, PullRequest pullRequest) =>
        Exclude(state, FilterTarget.Repo, pullRequest.RepoName, $"{pullRequest.RepoName} repo");

    /// <summary>
    /// The "Exclude repo" of several pull requests picked out together, offered only where they all
    /// share one: nothing where they do not, rather than the first one's.
    /// </summary>
    public static SessionState ExcludePullRequestRepo(SessionState state, ImmutableArray<PullRequest> pullRequests)
    {
        if (Shared(pullRequests, _ => _.RepoName) is null)
        {
            return state;
        }

        return ExcludePullRequestRepo(state, pullRequests[0]);
    }

    public static SessionState ExcludePullRequestOrg(SessionState state, ImmutableArray<PullRequest> pullRequests)
    {
        if (SharedPullRequestOrg(state, pullRequests) is null)
        {
            return state;
        }

        return ExcludePullRequestOrg(state, pullRequests[0]);
    }

    public static SessionState ExcludePullRequestOrg(SessionState state, PullRequest pullRequest) =>
        ExcludeRepoOrg(state, pullRequest.ConnectionId, pullRequest.RepoName);

    static SessionState ExcludeRepoOrg(SessionState state, string connectionId, string repoName)
    {
        if (RepoOrg(state, connectionId, repoName) is not { } org)
        {
            return state;
        }

        return Exclude(state, FilterTarget.Org, org.Name, $"{org.Name} {org.Noun}");
    }

    /// <summary>
    /// The org every one of the pull requests sits under, as <see cref="SharedOrg"/> finds the
    /// builds'.
    /// </summary>
    static (string Noun, string Name)? SharedPullRequestOrg(SessionState state, ImmutableArray<PullRequest> pullRequests)
    {
        if (Shared(pullRequests, _ => PullRequestOrg(state, _)?.Name) is not { } name ||
            PullRequestOrg(state, pullRequests[0]) is not { } first)
        {
            return null;
        }

        return (first.Noun, name);
    }

    static (string Noun, string Name)? PullRequestOrg(SessionState state, PullRequest pullRequest) =>
        RepoOrg(state, pullRequest.ConnectionId, pullRequest.RepoName);

    /// <summary>
    /// The org a pull request's or an alert's repository sits under, in its service's word, as
    /// <see cref="Org"/> finds a build's.
    /// </summary>
    static (string Noun, string Name)? RepoOrg(SessionState state, string connectionId, string repoName)
    {
        if (ProviderDescriptors.OrgNoun(state.Connection(connectionId)?.Connection.ProviderId) is not { } noun ||
            OrgName.Of(repoName) is not { } name)
        {
            return null;
        }

        return (noun, name);
    }

    // Pages

    public static SessionState OpenBuilds(SessionState state) =>
        state with
        {
            Page = Page.Builds,
            Form = null,
            SignIn = null,
            Menu = null
        };

    public static SessionState OpenConnections(SessionState state) =>
        OpenForm(state, new ConnectionsFormState
        {
            Values = []
        });

    public static SessionState OpenOptions(SessionState state)
    {
        var settings = state.Settings;
        var values = ImmutableDictionary.CreateBuilder<string, string>();
        values[FormFields.RunAtStartup] = Flag(settings.RunAtStartup);
        values[FormFields.ShowWindowAtStart] = Flag(settings.ShowWindowAtStart);
        values[FormFields.ShowOtherBranches] = Flag(settings.ShowOtherBranches);
        values[FormFields.ShowForks] = Flag(settings.ShowForksAndCollaborations);
        values[FormFields.NotifyOnFailure] = Flag(settings.NotifyOnFailure);
        values[FormFields.GroupPrefixes] = string.Join(", ", settings.GroupPrefixes);
        values[FormFields.GroupByOrg] = Flag(settings.GroupByOrg);
        values[FormFields.RecentPasses] = settings.RecentPasses.ToString();
        values[FormFields.ShowPullRequests] = Flag(settings.ShowPullRequests);
        values[FormFields.ShowOtherPullRequests] = Flag(settings.ShowOtherPullRequests);
        values[FormFields.PullRequestOrder] = settings.PullRequestOrder.ToString();
        values[FormFields.ShowCodeAlerts] = Flag(settings.ShowCodeAlerts);
        values[FormFields.Theme] = settings.Theme.ToString();
        values[FormFields.PollInterval] = settings.PollIntervalSeconds.ToString();
        values[FormFields.RunningPollInterval] = settings.RunningPollIntervalSeconds.ToString();
        values[FormFields.HistoryDays] = settings.HistoryDays.ToString();
        values[FormFields.Port] = settings.Port.ToString();
        values[FormFields.CodeDirectory] = settings.CodeDirectory;
        values[FormFields.TriageAssistant] = Assistants.Label(settings.TriageAssistant);
        return OpenForm(state, new OptionsFormState
        {
            Values = values.ToImmutable()
        });
    }

    public static SessionState OpenFilters(SessionState state)
    {
        var values = ImmutableDictionary.CreateBuilder<string, string>();
        values[FormFields.FilterKind] = nameof(FilterKind.Prefix);
        values[FormFields.FilterTarget] = nameof(FilterTarget.Pipeline);
        values[FormFields.FilterText] = "";
        return OpenForm(
            state,
            new FiltersFormState
            {
                Values = values.ToImmutable(),
                Filters = state.Settings.Filters,
                Deferrals = state.Settings.Deferrals
            });
    }

    /// <summary>
    /// The page that stands between asking for an update and getting one. The tray has to exit for
    /// the update to replace its own files, so nothing is on screen for as long as it takes; this is
    /// the one chance to say what is about to happen, and to say what else is running that the
    /// update takes down with it.
    /// </summary>
    public static SessionState OpenUpdate(SessionState state, McpServers servers) =>
        OpenForm(
            state,
            new UpdateFormState
            {
                Values = [],
                Servers = servers,
                About = state.Form as AboutFormState
            });

    /// <summary>
    /// What the check found, on the page that asked for it. One that arrives after the page has
    /// closed has nowhere to go, and is dropped rather than held for a page that may never open
    /// again: opening it checks again.
    /// </summary>
    public static SessionState UpdateChecked(SessionState state, UpdateCheck check)
    {
        if (state.Form is not UpdateFormState form)
        {
            return state;
        }

        return state with
        {
            Form = form with
            {
                Check = check
            }
        };
    }

    /// <summary>
    /// Only from the options, which it holds and goes back to: from anywhere else there would be
    /// no options for its Back to return to.
    /// </summary>
    public static SessionState OpenAbout(SessionState state)
    {
        if (state.Form is not OptionsFormState options)
        {
            return state;
        }

        return OpenForm(
            state,
            new AboutFormState
            {
                Values = [],
                Options = options
            });
    }

    /// <summary>
    /// The page and the form are set together, from the form: set apart they could disagree, and
    /// the window would draw one page while a save acted on another.
    /// </summary>
    static SessionState OpenForm(SessionState state, FormState form) =>
        state with
        {
            Page = form.Page,
            Menu = null,
            Form = form
        };

    /// <param name="draftId">The id the connection will have, assigned now so that a browser sign
    /// in can store its token before the connection is saved.</param>
    public static SessionState OpenAddConnection(SessionState state, string draftId)
    {
        var descriptor = ProviderDescriptors.All[0];
        var values = ConnectionValues(descriptor, null)
            .SetItem(FormFields.Provider, descriptor.Name);
        return OpenForm(
            state,
            new AddConnectionFormState
            {
                Values = values,
                ConnectionId = draftId,
                Connections = state.Form as ConnectionsFormState
            });
    }

    /// <summary>
    /// Nothing opens for a connection that has gone, which a poll can do between the frame being
    /// drawn and the click on its row. Opening a blank editor instead, as this once did, read as
    /// the click having opened the wrong page.
    /// </summary>
    public static SessionState OpenEditConnection(SessionState state, string connectionId)
    {
        if (state.Connection(connectionId)?.Connection is not { } existing)
        {
            return state;
        }

        return OpenForm(
            state,
            new EditConnectionFormState
            {
                Values = ConnectionValues(ProviderDescriptors.Get(existing.ProviderId), existing),
                ConnectionId = existing.Id,
                ProviderId = existing.ProviderId,
                // An existing connection already has its secret stored.
                SignedIn = true,
                Connections = state.Form as ConnectionsFormState
            });
    }

    /// <summary>
    /// Every connection that is not working: those that need the user first, a sign in or an error,
    /// then those rate limited, which the poller waits out by itself, and by name within each. One
    /// order for the footer, its tooltip, its button and the tray, so all of them name the same one
    /// first. By name alone, a rate limit sorting first hid the sign in behind "(+1 more)", beside a
    /// button that could only be about the other.
    /// </summary>
    public static IEnumerable<ConnectionState> Unhealthy(SessionState state) =>
        state.Connections
            .Where(_ => _.Health is ConnectionHealth.NeedsAuth or ConnectionHealth.Error or ConnectionHealth.RateLimited)
            .OrderBy(_ => _.Health == ConnectionHealth.RateLimited)
            .ThenBy(_ => _.Connection.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The connection the footer's button opens: the first that needs the user, or null where
    /// none does.
    /// </summary>
    public static ConnectionState? NeedingUser(SessionState state) =>
        Unhealthy(state).FirstOrDefault(_ => _.Health != ConnectionHealth.RateLimited);

    /// <summary>
    /// Every connection an organization keeps the sign in of out, by name: one order for the footer
    /// and its button, so both are about the same one.
    /// </summary>
    public static IEnumerable<ConnectionState> Blocked(SessionState state) =>
        state.Connections
            .Where(_ => _.BlockedBy.Length > 0)
            .OrderBy(_ => _.Connection.Name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The page that grants the first of <see cref="Blocked"/> access, or null where none is blocked.
    /// </summary>
    public static string? GrantUrl(SessionState state)
    {
        if (Blocked(state).FirstOrDefault() is not { } blocked)
        {
            return null;
        }

        return OAuthClients.For(blocked.Connection)?.AccessUrl;
    }

    /// <summary>
    /// Leaves a form for where it was opened from: a connection editor, or the page asking about
    /// removing its connection, for the connections page it was opened from; the about page for
    /// the options, as they were left; the update page for the about page it was opened from; every
    /// other form, and any of those opened from anywhere else, for the builds page.
    /// </summary>
    public static SessionState CloseForm(SessionState state)
    {
        FormState? back = state.Form switch
        {
            ConnectionFormState editor => editor.Connections,
            RemoveConnectionFormState removing => removing.Editor.Connections,
            AboutFormState about => about.Options,
            UpdateFormState update => update.About,
            _ => null
        };
        if (back is null)
        {
            return OpenBuilds(state);
        }

        return OpenForm(state with
        {
            SignIn = null
        }, back);
    }

    /// <summary>
    /// Asks before the editor's connection goes. Only from the edit page, and only while the
    /// connection is still there: a new connection's draft id is not one to remove, and a page
    /// asking about a connection already gone would take a yes for nothing.
    /// </summary>
    public static SessionState OpenRemoveConnection(SessionState state)
    {
        if (state.Form is not EditConnectionFormState editor ||
            state.Connection(editor.ConnectionId) is null)
        {
            return state;
        }

        return OpenForm(
            state,
            new RemoveConnectionFormState
            {
                Values = [],
                Editor = editor
            });
    }

    /// <summary>
    /// A no to removing: back to the editor it was asked from, as it was left.
    /// </summary>
    public static SessionState CancelRemoveConnection(SessionState state)
    {
        if (state.Form is not RemoveConnectionFormState removing)
        {
            return state;
        }

        return OpenForm(state, removing.Editor);
    }

    static ImmutableDictionary<string, string> ConnectionValues(ProviderDescriptor descriptor, Connection? existing)
    {
        var values = ImmutableDictionary.CreateBuilder<string, string>();
        values[FormFields.Name] = existing?.Name ?? "";
        values[FormFields.Server] = existing?.Server ?? descriptor.DefaultServer ?? "";
        values[FormFields.Auth] = (existing?.Auth ?? descriptor.AuthMethods().First()).ToString();
        values[FormFields.User] = existing?.User ?? "";
        values[FormFields.Token] = "";
        values[FormFields.ClientId] = existing?.ClientId ?? "";
        values[FormFields.CallbackPort] = existing?.CallbackPort?.ToString() ?? "";
        foreach (var scope in descriptor.Scopes)
        {
            values[FormFields.Scope(scope.Id)] = existing?.ScopeValue(scope.Id) ?? "";
        }

        return values.ToImmutable();
    }

    public static SessionState FieldChanged(SessionState state, string id, string value)
    {
        if (state.Form is null)
        {
            return state;
        }

        var form = state.Form.With(id, value);
        // Switching provider re-derives the dependent fields: server, auth method and scopes. Only
        // a new connection has a provider to switch; an existing one's is not among its values.
        if (id == FormFields.Provider &&
            state.Form is AddConnectionFormState &&
            ProviderDescriptors.ByName(value) is { } descriptor)
        {
            form = form
                .With(FormFields.Server, descriptor.DefaultServer ?? "")
                .With(FormFields.Auth, descriptor.AuthMethods().First().ToString());
            foreach (var scope in descriptor.Scopes)
            {
                if (!form.Values.ContainsKey(FormFields.Scope(scope.Id)))
                {
                    form = form.With(FormFields.Scope(scope.Id), "");
                }
            }
        }

        // Read from the form as it was, since the switch of provider above has moved the server and
        // the method on already.
        if (form is AddConnectionFormState {SignedIn: true} signedIn &&
            Reissues(state.Form, id, value))
        {
            form = signedIn with
            {
                SignedIn = false,
                Message = null
            };
        }

        return state with
        {
            Form = form with
            {
                Error = null
            }
        };
    }

    /// <summary>
    /// Whether a change to a new connection's editor is to what its sign in was for: the provider,
    /// the server or the way of signing in. The editor stayed signed in across any of them, so a
    /// connection to one service was saved with no credential but the token another had issued,
    /// which was then sent to the server typed since. An existing connection's credential is its
    /// own and stays, whatever is edited.
    /// </summary>
    static bool Reissues(FormState form, string id, string value) =>
        id switch
        {
            FormFields.Provider or FormFields.Auth => form.Value(id) != value,
            FormFields.Server => ServerAddress.Normalize(form.Value(id)) != ServerAddress.Normalize(value),
            _ => false
        };

    public static SessionState SetFormError(SessionState state, FormError error) =>
        state.Form switch
        {
            // Clears the message too, or an error leaves the last result above it.
            ConnectionFormState form => state with
            {
                Form = form with
                {
                    Error = error,
                    Message = null
                }
            },
            { } form => state with
            {
                Form = form with
                {
                    Error = error
                }
            },
            null => state
        };

    /// <summary>
    /// A test of the open editor's connection has been asked for. The editor waits on it under
    /// <paramref name="testId"/>, which a second test replaces, so the first one's answer is
    /// dropped: see <see cref="ConnectionFormState.TestId"/>.
    /// </summary>
    public static SessionState BeginTest(SessionState state, Guid testId)
    {
        if (state.Form is not ConnectionFormState form)
        {
            return state;
        }

        return state with
        {
            Form = form with
            {
                Message = "Testing...",
                Error = null,
                TestId = testId
            }
        };
    }

    /// <summary>
    /// A test's answer, taken only by the editor waiting on it. One that comes once the user has
    /// left that editor is dropped: any connection editor took it before, so a test of the
    /// connection being added reported onto the editor of another opened since, and a failure was
    /// written onto whatever form was open, the options or the filters included.
    /// <para>
    /// The editor behind the page asking about removing its connection still takes it, or a no to
    /// that page would go back to an editor saying it was testing, for good.
    /// </para>
    /// </summary>
    public static SessionState TestCompleted(SessionState state, Guid testId, bool ok, string message)
    {
        switch (state.Form)
        {
            case ConnectionFormState form when form.TestId == testId:
                return state with
                {
                    Form = Tested(form, ok, message)
                };
            case RemoveConnectionFormState removing when removing.Editor.TestId == testId:
                return state with
                {
                    Form = removing with
                    {
                        Editor = Tested(removing.Editor, ok, message)
                    }
                };
            default:
                return state;
        }
    }

    /// <summary>
    /// A pass is the editor's message and a failure its error, each clearing the other, or a
    /// failed test left "Testing..." above its error.
    /// </summary>
    static TForm Tested<TForm>(TForm form, bool ok, string message)
        where TForm : ConnectionFormState =>
        form with
        {
            TestId = null,
            Message = ok ? message : null,
            Error = ok ? null : new(message)
        };

    // Filters page

    public static SessionState AddFilter(SessionState state)
    {
        if (state.Form is not FiltersFormState form)
        {
            return state;
        }

        var text = form.Value(FormFields.FilterText).Trim();
        if (text.Length == 0)
        {
            return SetFormError(state, new("Enter the text to match.", FormFields.FilterText));
        }

        if (!Enum.TryParse<FilterKind>(form.Value(FormFields.FilterKind), out var kind) ||
            !Enum.TryParse<FilterTarget>(form.Value(FormFields.FilterTarget), out var target))
        {
            return SetFormError(state, new("Choose a kind and a target.", FormFields.FilterKind));
        }

        var filter = new Filter(kind, target, text);
        if (form.Filters.Contains(filter))
        {
            return SetFormError(state, new("That filter already exists.", FormFields.FilterText));
        }

        var added = form with
        {
            Filters = form.Filters.Add(filter),
            Error = null
        };
        return state with
        {
            Form = added.With(FormFields.FilterText, "")
        };
    }

    public static SessionState RemoveFilter(SessionState state, int index)
    {
        if (state.Form is not FiltersFormState form ||
            index < 0 ||
            index >= form.Filters.Length)
        {
            return state;
        }

        return state with
        {
            Form = form with
            {
                Filters = form.Filters.RemoveAt(index),
                Error = null
            }
        };
    }

    /// <summary>
    /// Ends a deferral on the page's draft, as a filter's removal is: the save is what makes it so.
    /// </summary>
    public static SessionState RemoveDeferral(SessionState state, int index)
    {
        if (state.Form is not FiltersFormState form ||
            index < 0 ||
            index >= form.Deferrals.Length)
        {
            return state;
        }

        return state with
        {
            Form = form with
            {
                Deferrals = form.Deferrals.RemoveAt(index),
                Error = null
            }
        };
    }

    /// <summary>
    /// What the build's service calls the thing an exclusion drops: an action, a job, a build
    /// config. Named after the pipeline in the menu and the status, so "Exclude CI" cannot read as
    /// excluding something other than the pipeline it names.
    /// </summary>
    public static string PipelineNoun(SessionState state, Build build) =>
        ProviderDescriptors.PipelineNoun(state.Connection(build.ConnectionId)?.Connection.ProviderId);

    /// <summary>
    /// The service the build ran on, or null when its connection has gone, which a poll between the
    /// frame being drawn and a click on it can do.
    /// </summary>
    public static ProviderDescriptor? Descriptor(SessionState state, Build build) =>
        ProviderDescriptors.Find(state.Connection(build.ConnectionId)?.Connection.ProviderId);

    /// <summary>
    /// The prefixes the name shares with another project, longest first, so a family is grouped
    /// from a row that named it rather than by typing it on the options page. Offered on a build's
    /// row and on a group's alike: a group of one repository's workflows is still a member of
    /// whatever family that repository belongs to.
    /// </summary>
    static void AddGrouping(ImmutableArray<MenuItem>.Builder items, SessionState state, string project)
    {
        foreach (var prefix in PrefixCandidates.Of(project, Projects(state), state.Settings.GroupPrefixes))
        {
            items.Add(new($"Group by prefix: {prefix}", CommandKind.GroupByPrefix, prefix));
        }
    }

    /// <summary>
    /// "Group by org" or, once it is on, "Stop grouping by org", named with the row's owner and in
    /// the word its service uses for one, an Azure DevOps project standing in for the owner. Only on a
    /// row whose builds share an owner: on one with none, such as a Jenkins job, the setting would change nothing that row shows, and
    /// the options page was the only place to find a setting that only shows its effect on rows.
    /// </summary>
    static void AddOrgGrouping(ImmutableArray<MenuItem>.Builder items, SessionState state, ImmutableArray<Build> builds)
    {
        if (SharedGroupingOrg(state, builds) is not { } org)
        {
            return;
        }

        if (state.Settings.GroupByOrg)
        {
            items.Add(new($"Stop grouping by {org.Noun}", CommandKind.ToggleGroupByOrg));
            return;
        }

        items.Add(new($"Group by {org.Noun}: {org.Name}", CommandKind.ToggleGroupByOrg));
    }

    /// <summary>
    /// The context menu's "Group by org" and "Stop grouping by org", which flip
    /// <see cref="Settings.GroupByOrg"/> for every owner at once, as the options page's checkbox does.
    /// </summary>
    public static SessionState ToggleGroupByOrg(SessionState state) =>
        ApplySettings(state, state.Settings with
        {
            GroupByOrg = !state.Settings.GroupByOrg
        });

    /// <summary>
    /// Every project a row names, which the menu's prefixes are drawn from. Not narrowed by the
    /// filter box: a prefix offered while a filter is typed would otherwise be one of the few
    /// projects left on screen rather than one of the family.
    /// </summary>
    static IReadOnlyCollection<string> Projects(SessionState state)
    {
        var projects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var build in RowProjection.Builds(state))
        {
            projects.Add(build.ShortRepoName());
        }

        return projects;
    }

    /// <summary>
    /// The configured prefix this group was made by, or null where the group is a repository or a
    /// group the service itself named: neither is something the menu can take back.
    /// </summary>
    static string? Prefix(SessionState state, string project)
    {
        foreach (var prefix in state.Settings.GroupPrefixes)
        {
            if (string.Equals(prefix, project, StringComparison.OrdinalIgnoreCase))
            {
                return prefix;
            }
        }

        return null;
    }

    /// <summary>
    /// The context menu's "Group by prefix": the prefix is added to the settings, so it groups
    /// every passing build that starts with it and holds across restarts.
    /// </summary>
    public static SessionState GroupByPrefix(SessionState state, string prefix)
    {
        if (state.Settings.GroupPrefixes.Contains(prefix, StringComparer.OrdinalIgnoreCase))
        {
            return state;
        }

        return ApplySettings(state, state.Settings with
        {
            GroupPrefixes = state.Settings.GroupPrefixes.Add(prefix)
        });
    }

    /// <summary>
    /// The context menu's "Stop grouping", which undoes one prefix and leaves the rest. The
    /// members go back to the rows they had, each under its own repository.
    /// </summary>
    public static SessionState RemoveGroupPrefix(SessionState state, string prefix)
    {
        var kept = state.Settings.GroupPrefixes
            .Where(_ => !string.Equals(_, prefix, StringComparison.OrdinalIgnoreCase))
            .ToImmutableArray();
        if (kept.Length == state.Settings.GroupPrefixes.Length)
        {
            return state;
        }

        return ApplySettings(state, state.Settings with
        {
            GroupPrefixes = kept
        });
    }

    /// <summary>
    /// The context menu's "Exclude": an exact filter on the pipeline name, applied at once.
    /// </summary>
    public static SessionState ExcludePipeline(SessionState state, ImmutableArray<Build> builds)
    {
        if (SharedPipeline(state, builds) is not { } pipeline)
        {
            return state;
        }

        return Exclude(state, FilterTarget.Pipeline, pipeline.Name, $"{pipeline.Name} {pipeline.Noun}");
    }

    /// <summary>
    /// The context menu's "Exclude branch", which drops that branch everywhere rather than only on
    /// the pipeline it was asked on: a branch worth hiding, such as a bot's, is worth hiding on all
    /// of them. A build with no branch, as GoCD and Octopus report, has no such item.
    /// </summary>
    public static SessionState ExcludeBranch(SessionState state, ImmutableArray<Build> builds)
    {
        if (SharedBranch(builds) is not { } branch)
        {
            return state;
        }

        return Exclude(state, FilterTarget.Branch, branch, $"{branch} branch");
    }

    /// <summary>
    /// The context menu's "Exclude repo", which takes every pipeline of the repository with it, and
    /// before they are fetched: a repo rule is checked at discovery.
    /// </summary>
    public static SessionState ExcludeRepo(SessionState state, ImmutableArray<Build> builds)
    {
        if (SharedRepo(builds) is not { } repo)
        {
            return state;
        }

        return Exclude(state, FilterTarget.Repo, repo, $"{repo} repo");
    }

    /// <summary>
    /// The context menu's "Exclude org", which takes every repository of the account with it, and
    /// before their pipelines are discovered: a provider that pays a request per repository to list
    /// them skips an excluded one outright.
    /// </summary>
    public static SessionState ExcludeOrg(SessionState state, ImmutableArray<Build> builds)
    {
        if (SharedOrg(state, builds) is not { } org)
        {
            return state;
        }

        return Exclude(state, FilterTarget.Org, org.Name, $"{org.Name} {org.Noun}");
    }

    /// <summary>
    /// The pipeline every one of the builds is a run of, in the word the first one's service uses.
    /// The menu and the command both ask this, so an item is never offered for a row the command
    /// would then do nothing on.
    /// </summary>
    static (string Noun, string Name)? SharedPipeline(SessionState state, ImmutableArray<Build> builds)
    {
        if (Shared(builds, _ => _.PipelineName) is not { } name)
        {
            return null;
        }

        return (PipelineNoun(state, builds[0]), name);
    }

    static string? SharedBranch(ImmutableArray<Build> builds) =>
        Shared(builds, _ => _.Branch);

    static string? SharedRepo(ImmutableArray<Build> builds) =>
        Shared(builds, _ => _.RepoName);

    /// <summary>
    /// The org every one of the builds sits under, or null where any of their services has no
    /// level above the repository.
    /// </summary>
    static (string Noun, string Name)? SharedOrg(SessionState state, ImmutableArray<Build> builds)
    {
        if (Shared(builds, _ => Org(state, _)?.Name) is not { } name ||
            Org(state, builds[0]) is not { } first)
        {
            return null;
        }

        return (first.Noun, name);
    }

    /// <summary>
    /// The org the build's repository sits under and what its service calls one, or null where the
    /// service has no level above the repository. Both parts or neither: a name with no noun would
    /// read as excluding the repository, and a noun with no name has nothing to exclude.
    /// </summary>
    /// <summary>
    /// What grouping by org groups the builds under, as <see cref="GroupKey"/> does: the Azure
    /// DevOps project where a build carries one, otherwise <see cref="SharedOrg"/>. Kept apart from
    /// that one because excluding an org filters on the repository's name, which an Azure DevOps
    /// project is no part of, so "Exclude project" would have dropped nothing.
    /// </summary>
    static (string Noun, string Name)? SharedGroupingOrg(SessionState state, ImmutableArray<Build> builds)
    {
        if (builds.IsEmpty ||
            builds[0].Project is null)
        {
            return SharedOrg(state, builds);
        }

        if (Shared(builds, _ => _.Project) is not { } project)
        {
            return null;
        }

        return ("project", project);
    }

    static (string Noun, string Name)? Org(SessionState state, Build build)
    {
        if (ProviderDescriptors.OrgNoun(state.Connection(build.ConnectionId)?.Connection.ProviderId) is not { } noun ||
            OrgName.Of(build.RepoName) is not { } name)
        {
            return null;
        }

        return (noun, name);
    }

    /// <summary>
    /// The value all of the builds, or the pull requests, have, or null when any has none, any has
    /// another, or there are none. Compared ignoring case, as an exact filter matches, so one
    /// filter drops them all.
    /// </summary>
    static string? Shared<T>(ImmutableArray<T> items, Func<T, string?> value)
    {
        string? shared = null;
        foreach (var item in items)
        {
            if (value(item) is not { } each)
            {
                return null;
            }

            if (shared is null)
            {
                shared = each;
                continue;
            }

            if (!string.Equals(shared, each, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return shared;
    }

    /// <param name="what">What the status line calls it, which is also what its Undo says.</param>
    static SessionState Exclude(SessionState state, FilterTarget target, string text, string what)
    {
        var filter = new Filter(FilterKind.Exact, target, text);
        if (state.Settings.Filters.Contains(filter))
        {
            return state;
        }

        var excluded = ApplySettings(state, state.Settings with
        {
            Filters = state.Settings.Filters.Add(filter)
        });
        return excluded with
        {
            Undo = new(filter, what, [])
        };
    }

    /// <summary>
    /// The context menu's "Defer": hides the failed build's pipeline on its branch until
    /// <paramref name="days"/> from <paramref name="now"/>. A second deferral of the same one
    /// replaces the first rather than standing beside it, so the later of two times cannot be
    /// shortened by the earlier one ending first.
    /// </summary>
    public static SessionState Defer(SessionState state, Build build, int days, DateTimeOffset now) =>
        Defer(state, [build], days, now);

    /// <summary>
    /// Defers each failed build of several picked out together, as <see cref="Defer(SessionState, Build, int, DateTimeOffset)"/>
    /// does one, behind the one Undo: one each, the status line's Undo would take back only the
    /// last, and the rest would be left for the filters page. Those not failing are passed over,
    /// as the menu that offered it counted only the failures.
    /// </summary>
    public static SessionState Defer(SessionState state, ImmutableArray<Build> builds, int days, DateTimeOffset now)
    {
        var failed = builds.Where(_ => _.Status == BuildStatus.Failed).ToList();
        if (failed.Count == 0 ||
            days < 1)
        {
            return state;
        }

        var deferrals = failed.Select(_ => DeferralOf(_, now.AddDays(days))).ToImmutableArray();
        var keys = deferrals.Select(_ => _.Key).ToHashSet(StringComparer.Ordinal);
        var deferred = Follow(
            state,
            state with
            {
                Settings = state.Settings with
                {
                    Deferrals = [.. state.Settings.Deferrals.Where(_ => !keys.Contains(_.Key)), .. deferrals]
                }
            });
        var what = deferrals.Length == 1 ? deferrals[0].Name : ScreenBuilder.Plural(deferrals.Length, "failure");
        return deferred with
        {
            Undo = new(null, what, deferrals)
        };
    }

    static Deferral DeferralOf(Build build, DateTimeOffset until)
    {
        // The project as well as the pipeline: most repositories name theirs "Build" or "CI", so
        // the filters page listed several "Build failure on main" with nothing to tell them apart.
        var project = build.ShortRepoName();
        var pipeline = project.Length == 0 ||
                       string.Equals(project, build.PipelineName, StringComparison.OrdinalIgnoreCase)
            ? build.PipelineName
            : $"{project} {build.PipelineName}";
        var name = build.Branch is null
            ? $"{pipeline} failure"
            : $"{pipeline} failure on {build.ShortBranchName()}";
        return new(build.Key, name, until);
    }

    /// <summary>
    /// The pull request menu's "Defer": hides the pull request until <paramref name="days"/> from
    /// <paramref name="now"/>, or until it is pushed to, commented on or reviewed after what the
    /// last poll found, and replaces a deferral of it already standing as <see cref="Defer"/> does
    /// a failed build's.
    /// </summary>
    public static SessionState DeferPullRequest(SessionState state, PullRequest pullRequest, int days, DateTimeOffset now) =>
        DeferPullRequest(state, [pullRequest], days, now);

    /// <summary>
    /// The same of several pull requests picked out together, in one change with one Undo, as
    /// <see cref="Defer(SessionState, ImmutableArray{Build}, int, DateTimeOffset)"/> defers several
    /// builds.
    /// </summary>
    public static SessionState DeferPullRequest(SessionState state, ImmutableArray<PullRequest> pullRequests, int days, DateTimeOffset now)
    {
        if (pullRequests.IsEmpty ||
            days < 1)
        {
            return state;
        }

        var deferrals = pullRequests
            .Select(_ => new Deferral(_.Url, $"{_.RepoName} pull request #{_.Number}", now.AddDays(days), _.Modified))
            .ToImmutableArray();
        var keys = deferrals.Select(_ => _.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deferred = FollowPullRequests(
            state,
            state with
            {
                Settings = state.Settings with
                {
                    Deferrals = [.. state.Settings.Deferrals.Where(_ => !keys.Contains(_.Key)), .. deferrals]
                }
            });
        var what = deferrals.Length == 1 ? deferrals[0].Name : ScreenBuilder.Plural(deferrals.Length, "pull request");
        return deferred with
        {
            Undo = new(null, what, deferrals)
        };
    }

    /// <summary>
    /// Takes back the exclude or deferral the status line reported. Only what it added comes out,
    /// so a filter the user already had, of the same rows or others, stays.
    /// </summary>
    public static SessionState UndoExclude(SessionState state)
    {
        if (state.Undo is not { } undo)
        {
            return state;
        }

        var restored = ApplySettings(state, state.Settings with
        {
            Filters = undo.Filter is null ? state.Settings.Filters : state.Settings.Filters.Remove(undo.Filter),
            Deferrals = state.Settings.Deferrals.RemoveAll(undo.Deferrals.Contains)
        });
        return restored with
        {
            Undo = null
        };
    }

    /// <summary>
    /// The Undo beside the status line goes when its message does.
    /// </summary>
    public static SessionState ForgetUndo(SessionState state)
    {
        if (state.Undo is null)
        {
            return state;
        }

        return state with
        {
            Undo = null
        };
    }

    // Settings

    /// <summary>
    /// Swaps in new settings and reconciles the runtime connections with them: a connection that
    /// is still there keeps its health, a new one starts unpolled, a removed one takes its builds
    /// with it.
    /// </summary>
    public static SessionState ApplySettings(SessionState state, Settings settings)
    {
        var connections = settings.Connections
            .Select(_ =>
            {
                var current = state.Connection(_.Id);
                if (current is null)
                {
                    return ConnectionState.Start(_);
                }

                return current with
                {
                    Connection = _
                };
            })
            .ToImmutableArray();
        var ids = settings.Connections.Select(_ => _.Id).ToHashSet();
        var applied = Follow(state, state with
        {
            Settings = settings,
            Connections = connections,
            Builds = [.. state.Builds.Where(_ => ids.Contains(_.ConnectionId))],
            // All of them while the option is off, so turning it on again starts from a poll
            // rather than from what was polled before.
            PullRequests = settings.ShowPullRequests ? [.. state.PullRequests.Where(_ => ids.Contains(_.ConnectionId))] : [],
            PullRequestPolls = settings.ShowPullRequests ? state.PullRequestPolls.RemoveRange(state.PullRequestPolls.Keys.Where(_ => !ids.Contains(_))) : state.PullRequestPolls.Clear(),
            CodeAlerts = settings.ShowCodeAlerts ? [.. state.CodeAlerts.Where(_ => ids.Contains(_.ConnectionId))] : [],
            CodeAlertPolls = settings.ShowCodeAlerts ? state.CodeAlertPolls.RemoveRange(state.CodeAlertPolls.Keys.Where(_ => !ids.Contains(_))) : state.CodeAlertPolls.Clear()
        });
        // A menu on a list that is no longer shown would hang over the other one.
        if (applied.Menu is {Pane: Pane.PullRequests} &&
            Panes.Arrangement(applied) == PaneArrangement.Single)
        {
            applied = CloseMenu(applied);
        }

        return FollowPullRequests(state, applied);
    }

    public static SessionState AddConnection(SessionState state, Connection connection) =>
        ApplySettings(state, state.Settings with
        {
            Connections = state.Settings.Connections.Add(connection)
        });

    /// <summary>
    /// In place rather than removed and added, so the connection keeps its position in the list
    /// and, through <see cref="ApplySettings"/>, its health and last poll.
    /// </summary>
    public static SessionState ReplaceConnection(SessionState state, Connection connection) =>
        ApplySettings(
            state,
            state.Settings with
            {
                Connections = [.. state.Settings.Connections.Select(_ =>
                {
                    if (_.Id == connection.Id)
                    {
                        return connection;
                    }

                    return _;
                })]
            });

    public static SessionState RemoveConnection(SessionState state, string connectionId) =>
        ApplySettings(
            state,
            state.Settings with
            {
                Connections = [.. state.Settings.Connections.Where(_ => _.Id != connectionId)]
            });

    // Sign in

    public static SessionState BeginSignIn(SessionState state, Connection connection, AuthMethod method, Guid flowId) =>
        state with
        {
            Page = Page.SignIn,
            SignIn = new(
                connection,
                method,
                flowId,
                method == AuthMethod.Device
                    ? "Requesting a device code..."
                    : "Waiting for the browser. Sign in there and this page will update.",
                null,
                null)
        };

    /// <summary>
    /// The code goes on the clipboard as well as on the page. The page is the only place it exists
    /// and it is drawn as a label, which no toolkit lets the user select, so without this the code
    /// has to be read off the screen and typed into the provider's page character by character.
    /// </summary>
    public static SessionState SignInProgress(SessionState state, Guid flowId, string userCode, string verificationUrl)
    {
        // Only while its connection's editor is open, as the result is: see LiveSignIn.
        if (LiveSignIn.Of(state) is not { } signIn ||
            signIn.FlowId != flowId)
        {
            return state;
        }

        return state with
        {
            Clipboard = new(userCode),
            SignIn = signIn with
            {
                Message = "Open the link and enter the code, which is on the clipboard.",
                UserCode = userCode,
                VerificationUrl = verificationUrl
            }
        };
    }

    /// <summary>
    /// Puts the code back on the clipboard, for the user whose clipboard was overwritten between
    /// the code arriving and the provider's page asking for it.
    /// </summary>
    public static SessionState CopyUserCode(SessionState state)
    {
        if (state.SignIn?.UserCode is { } code)
        {
            return SetStatus(state with
            {
                Clipboard = new(code)
            }, "Copied the code");
        }

        return state;
    }

    public static SessionState SignInCompleted(SessionState state, Guid flowId, string? userName)
    {
        // Only on the editor of the connection signed in. By the flow's id alone, another
        // connection's editor opened from the tray's menu was marked signed in, and saved with no
        // credential of its own: see LiveSignIn.
        if (!LiveSignIn.Is(state, flowId) ||
            state.Form is not ConnectionFormState form)
        {
            return state;
        }

        var message = userName is null ? "Signed in." : $"Signed in as {userName}.";
        return state with
        {
            Page = form.Page,
            SignIn = null,
            Form = form with
            {
                SignedIn = true,
                Message = message,
                Error = null
            }
        };
    }

    public static SessionState SignInFailed(SessionState state, Guid flowId, string error)
    {
        if (!LiveSignIn.Is(state, flowId) ||
            state.Form is not ConnectionFormState form)
        {
            return state;
        }

        return state with
        {
            Page = form.Page,
            SignIn = null,
            Form = form with
            {
                Error = new(error, FormFields.Auth)
            }
        };
    }

    public static SessionState CancelSignIn(SessionState state)
    {
        if (state.SignIn is null)
        {
            return state;
        }

        return state with
        {
            Page = state.Form?.Page ?? Page.Builds,
            SignIn = null
        };
    }

    // Polling

    public static SessionState SetHealth(SessionState state, string connectionId, ConnectionHealth health, string? error = null, DateTimeOffset? retryAfter = null) =>
        UpdateConnection(state, connectionId, _ => _ with
        {
            Health = health,
            Error = error,
            RetryAfter = retryAfter,
            Progress = null,
            Partial = false
        });

    public static SessionState SetProgress(SessionState state, string connectionId, PollProgress progress) =>
        UpdateConnection(state, connectionId, _ =>
        {
            if (_.Health == ConnectionHealth.Polling)
            {
                return _ with
                {
                    Progress = progress
                };
            }

            return _;
        });

    /// <summary>
    /// The result of one poll: that connection's builds are replaced wholesale. Everything else
    /// is untouched, so a slow connection never hides a fast one's news. Dropped when the connection
    /// has gone: a poll whose last request returned just before the connection was removed lands
    /// after the settings that took its builds away, and would put them back with no connection to
    /// answer for them, as <see cref="ApplyPullRequests"/> guards its own.
    /// </summary>
    public static SessionState ApplyPoll(SessionState state, string connectionId, ImmutableArray<Pipeline> pipelines, ImmutableArray<Build> builds, DateTimeOffset now)
    {
        if (state.Connection(connectionId) is null)
        {
            return state;
        }

        var next = UpdateConnection(
            state,
            connectionId,
            _ => _ with
            {
                Health = ConnectionHealth.Ok,
                Error = null,
                RetryAfter = null,
                LastPolled = now,
                Pipelines = pipelines,
                Progress = null,
                Partial = false
            });
        var previous = state.Builds.Where(_ => _.ConnectionId == connectionId).ToImmutableArray();
        var applied = next with
        {
            Builds =
            [
                .. next.Builds.Where(_ => _.ConnectionId != connectionId),
                .. builds
            ]
        };
        if (state.Settings.NotifyOnFailure &&
            state.Locked is null)
        {
            applied = Announce(applied, FailureDetector.NewFailures(previous, builds));
        }

        return FollowPolled(state, LiftDeferrals(applied, now), now);
    }

    /// <summary>
    /// Both lists' selections re-applied after a poll of the builds. The pull request list moves
    /// with the builds too: a build of a pull request's head commit counts in its checks, which
    /// sorts one failing above those that are not, and a poll lifts a pull request's deferral that
    /// fell due. Its selection and menu are held by index, so following only the builds' left
    /// Enter, a copy or a menu item acting on whichever pull request had moved into that row.
    /// </summary>
    static SessionState FollowPolled(SessionState before, SessionState after, DateTimeOffset now) =>
        FollowPullRequests(before, Follow(before, after, now));

    /// <summary>
    /// The result of one scheduled cycle, which fetched only the groups that were due. The fetched
    /// pipelines' builds are replaced, builds of pipelines no longer discovered go, and the rest
    /// stay. Replacing wholesale, as <see cref="ApplyPoll"/> does, would blank every row the cycle
    /// did not fetch.
    /// <para>
    /// A pipeline fetched for the first time is not news. When the request quota defers groups
    /// after a start, their first fetch would otherwise announce every red pipeline at once.
    /// </para>
    /// <para>
    /// A connection that can only watch has retry and cancel taken off every build it holds, those
    /// kept as well as those fetched, so the answer applies with the cycle that brought it rather
    /// than as each group comes due.
    /// </para>
    /// <para>
    /// Dropped when the connection has gone, as <see cref="ApplyPoll"/> is.
    /// </para>
    /// </summary>
    public static SessionState ApplyFetch(SessionState state, string connectionId, FetchOutcome outcome, DateTimeOffset now)
    {
        if (state.Connection(connectionId) is null)
        {
            return state;
        }

        var discovered = outcome.Pipelines.Select(_ => _.Id).ToHashSet();
        var previous = state.Builds.Where(_ => _.ConnectionId == connectionId).ToImmutableArray();
        // Dropped here rather than left out of most requests: a service that filters on when a build was
        // created or queued would also leave out one from before the cutoff that is still running.
        // Also covers a response served from an ETag cached before the cutoff moved on.
        var cutoff = HistoryCutoff.Of(now, state.Settings.HistoryDays);
        var arrived = outcome.Builds
            .Where(_ => HistoryCutoff.Keeps(_, cutoff))
            .Select(_ => Offered(_, outcome.Access))
            .ToImmutableArray();
        var next = UpdateConnection(
            state,
            connectionId,
            _ => _ with
            {
                Health = outcome.Health,
                Error = outcome.Error,
                RetryAfter = outcome.RetryAfter,
                LastPolled = outcome.Fetched.Count > 0 ? now : _.LastPolled,
                Pipelines = outcome.Pipelines,
                Progress = null,
                Access = outcome.Access,
                Partial = outcome.Partial,
                BlockedBy = outcome.BlockedBy
            });
        var applied = next with
        {
            Builds =
            [
                .. next.Builds.Where(_ => _.ConnectionId != connectionId),
                .. previous
                    .Where(_ => discovered.Contains(_.PipelineId) &&
                                !outcome.Fetched.Contains(_.PipelineId) &&
                                HistoryCutoff.Keeps(_, cutoff))
                    .Select(_ => Offered(_, outcome.Access)),
                .. arrived
            ]
        };
        if (state.Settings.NotifyOnFailure &&
            state.Locked is null)
        {
            var fetched = arrived.Where(_ => !outcome.FirstFetch.Contains(_.PipelineId)).ToImmutableArray();
            applied = Announce(applied, FailureDetector.NewFailures(previous, fetched));
        }

        return FollowPolled(state, LiftDeferrals(applied, now), now);
    }

    /// <summary>
    /// Whether <see cref="ApplyFetch"/> would change anything but when the connection was last
    /// polled. A 304 hands back the value cached from the answer before it, so a cycle over quiet
    /// groups brings builds equal to the ones already held, and applying them anyway made a new
    /// state every few seconds: the rows projected twice to follow the selection, and the screen
    /// and the tray built again, for nothing new. Where unsure it says true, which only costs the
    /// apply it would have skipped.
    /// </summary>
    public static bool FetchChanges(SessionState state, string connectionId, FetchOutcome outcome, DateTimeOffset now)
    {
        if (state.Connection(connectionId) is not { } connection ||
            connection.Health != outcome.Health ||
            connection.Error != outcome.Error ||
            connection.RetryAfter != outcome.RetryAfter ||
            connection.Access != outcome.Access ||
            connection.Partial != outcome.Partial ||
            connection.Progress is not null ||
            !connection.BlockedBy.SequenceEqual(outcome.BlockedBy) ||
            !connection.Pipelines.SequenceEqual(outcome.Pipelines))
        {
            return true;
        }

        // A deferral falling due is lifted by the apply of whichever poll comes after it.
        if (Deferrals.Standing(state.Settings.Deferrals, state.Builds, state.PullRequests, now) != state.Settings.Deferrals)
        {
            return true;
        }

        var discovered = outcome.Pipelines.Select(_ => _.Id).ToHashSet();
        var cutoff = HistoryCutoff.Of(now, state.Settings.HistoryDays);
        var held = new HashSet<Build>();
        foreach (var build in state.Builds)
        {
            if (build.ConnectionId != connectionId)
            {
                continue;
            }

            // The apply would drop it: its pipeline has gone, or it has aged out of the history.
            if (!discovered.Contains(build.PipelineId) ||
                !HistoryCutoff.Keeps(build, cutoff))
            {
                return true;
            }

            if (outcome.Fetched.Contains(build.PipelineId))
            {
                held.Add(build);
            }
        }

        var arrived = 0;
        foreach (var build in outcome.Builds)
        {
            if (!HistoryCutoff.Keeps(build, cutoff))
            {
                continue;
            }

            arrived++;
            if (!held.Contains(Offered(build, outcome.Access)))
            {
                return true;
            }
        }

        return arrived != held.Count;
    }

    /// <summary>
    /// A fetch that changed nothing, as <see cref="FetchChanges"/> found, still moves when the
    /// connection was last polled, which the footer counts from. Only that, so no row is projected.
    /// </summary>
    public static SessionState Polled(SessionState state, string connectionId, DateTimeOffset now) =>
        UpdateConnection(
            state,
            connectionId,
            _ => _ with
            {
                LastPolled = now
            });

    /// <summary>
    /// What a service holding repositories said about failed branches. One found merged, closed or
    /// deleted folds into its pipeline's hover, which moves the rows as a poll does, so the selection
    /// follows them the same way. An answer that the service could not tell never replaces one another
    /// connection gave: a second connection whose credential cannot see the repository would otherwise
    /// undo what the first found. Only the answers about branches still failing, and about what passed
    /// since a failed tag, are kept, so a session left running does not collect every branch it ever
    /// asked about. Still failing whether or not a deferral hides its pipeline; see
    /// <see cref="RowProjection.Undeferred"/>.
    /// </summary>
    public static SessionState ApplyVerdicts(SessionState state, IReadOnlyList<KeyValuePair<string, BranchVerdict>> verdicts, DateTimeOffset now)
    {
        var next = state.Verdicts.ToBuilder();
        foreach (var (key, verdict) in verdicts)
        {
            if (verdict.Fate == BranchFate.Unknown &&
                next.TryGetValue(key, out var known) &&
                known.Fate != BranchFate.Unknown)
            {
                continue;
            }

            next[key] = verdict;
        }

        // Read with the new answers in: one saying a failed run was a tag's is what makes the answers
        // about the passes since it worth keeping.
        var answered = next.ToImmutable();
        var asked = BranchVerdicts.Asked(RowProjection.Undeferred(state), answered)
            .Select(BranchVerdicts.KeyOf)
            .OfType<string>()
            .ToHashSet();
        return Follow(
            state,
            state with
            {
                Verdicts = answered.RemoveRange(answered.Keys.Where(_ => !asked.Contains(_)))
            },
            now);
    }

    /// <summary>
    /// A connection's pull requests as its poll found them, in place of those it found before. One
    /// another connection already lists is left to it, so two connections to one host show each
    /// pull request once. The same state where nothing changed, so a poll that found what the last
    /// one did builds no screen. Dropped while the option is off: a poll that was in flight when it
    /// was turned off lands after the settings that emptied the list. A deferral of one found pushed
    /// to, commented on or reviewed since ends here, not saved: the poller saves the settings when
    /// these differ from the ones it was handed.
    /// </summary>
    public static SessionState ApplyPullRequests(SessionState state, string connectionId, IReadOnlyList<PullRequest> pullRequests)
    {
        if (!state.Settings.ShowPullRequests ||
            state.Connection(connectionId) is null)
        {
            return state;
        }

        // One another connection lists as someone else's gives way to this one listing it as the
        // user's, whichever was polled first: an account that is not the user's can watch the
        // repository the user's account was asked to review in.
        var theirs = pullRequests
            .Where(_ => _.Role != PullRequestRole.Other)
            .Select(_ => _.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var elsewhere = state.PullRequests
            .Where(_ => _.ConnectionId != connectionId)
            .ToList();
        var others = elsewhere
            .Where(_ => _.Role != PullRequestRole.Other || !theirs.Contains(_.Url))
            .ToList();
        var listed = others
            .Select(_ => _.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = pullRequests
            .Where(_ => listed.Add(_.Url))
            .ToList();
        var polled = state.PullRequestPolls.GetValueOrDefault(connectionId);
        if (polled is {Error: null} &&
            others.Count == elsewhere.Count &&
            own.SequenceEqual(state.PullRequests.Where(_ => _.ConnectionId == connectionId)))
        {
            return state;
        }

        var next = state with
        {
            PullRequests = [.. others, .. own],
            PullRequestPolls = state.PullRequestPolls.SetItem(connectionId, new(null))
        };
        // Swapped only when one ended, so the settings every projection is cached against stay the
        // same instance across a poll that ended none.
        var quiet = Deferrals.Quiet(state.Settings.Deferrals, next.PullRequests);
        if (quiet != state.Settings.Deferrals)
        {
            next = next with
            {
                Settings = state.Settings with
                {
                    Deferrals = quiet
                }
            };
        }

        return FollowPullRequests(state, next);
    }

    /// <summary>
    /// A connection's pull request poll failed. Its pull requests stay as the last poll found them,
    /// and the error says they may be stale.
    /// </summary>
    public static SessionState PullRequestsFailed(SessionState state, string connectionId, string error)
    {
        if (!state.Settings.ShowPullRequests ||
            state.Connection(connectionId) is null ||
            state.PullRequestPolls.GetValueOrDefault(connectionId)?.Error == error)
        {
            return state;
        }

        return state with
        {
            PullRequestPolls = state.PullRequestPolls.SetItem(connectionId, new(error))
        };
    }

    /// <summary>
    /// A connection's code scanning alerts as its poll found them, in place of those it found
    /// before, by the rules <see cref="ApplyPullRequests"/> has: one another connection lists is
    /// left to it, the same state comes back where nothing changed, and a poll that lands after the
    /// option was turned off is dropped.
    /// </summary>
    public static SessionState ApplyCodeAlerts(SessionState state, string connectionId, IReadOnlyList<CodeAlert> alerts)
    {
        if (!state.Settings.ShowCodeAlerts ||
            state.Connection(connectionId) is null)
        {
            return state;
        }

        var others = state.CodeAlerts
            .Where(_ => _.ConnectionId != connectionId)
            .ToList();
        var listed = others
            .Select(_ => _.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var own = alerts
            .Where(_ => listed.Add(_.Url))
            .ToList();
        if (state.CodeAlertPolls.GetValueOrDefault(connectionId) is {Error: null} &&
            own.SequenceEqual(state.CodeAlerts.Where(_ => _.ConnectionId == connectionId)))
        {
            return state;
        }

        return FollowPullRequests(
            state,
            state with
            {
                CodeAlerts = [.. others, .. own],
                CodeAlertPolls = state.CodeAlertPolls.SetItem(connectionId, new(null))
            });
    }

    /// <summary>
    /// A connection's poll for alerts failed. Its alerts stay as the last poll found them, and the
    /// error says they may be stale.
    /// </summary>
    public static SessionState CodeAlertsFailed(SessionState state, string connectionId, string error)
    {
        if (!state.Settings.ShowCodeAlerts ||
            state.Connection(connectionId) is null ||
            state.CodeAlertPolls.GetValueOrDefault(connectionId)?.Error == error)
        {
            return state;
        }

        return state with
        {
            CodeAlertPolls = state.CodeAlertPolls.SetItem(connectionId, new(error))
        };
    }

    /// <summary>
    /// The failures worth announcing: those with a row to be read on. A deferred pipeline failing
    /// again is the failure the user put off. A run a filter excludes was announced all the same:
    /// only the pipeline, repository and organisation filters are applied before a fetch, so a
    /// branch excluded as noise, such as a bot's, still popped a balloon for each of its failures,
    /// and the click on it found no row to select. So did another branch's failure while the
    /// options show a pipeline's own run only.
    /// </summary>
    /// <param name="state">With the builds the failures came in, which say what each pipeline's own
    /// run now is.</param>
    static ImmutableArray<Build> News(SessionState state, ImmutableArray<Build> failures)
    {
        var settings = state.Settings;
        failures = failures.RemoveAll(_ => Deferrals.Hides(settings.Deferrals, _) ||
                                           Filters.Excludes(settings.Filters, _));
        if (failures.Length == 0 ||
            settings.ShowOtherBranches)
        {
            return failures;
        }

        var heads = RowProjection.Undeferred(state)
            .Select(_ => _.Head)
            .OfType<Build>()
            .ToList();
        return failures.RemoveAll(_ => !heads.Any(head => SameRun(head, _)));
    }

    /// <summary>
    /// Puts what a poll found newly failed before the loop, as one announcement with whatever an
    /// earlier poll found that the loop has not shown yet. Each poll's announcement replaced the one
    /// waiting, so of two connections' polls landing between two frames, the first one's failure
    /// was never announced.
    /// </summary>
    static SessionState Announce(SessionState state, ImmutableArray<Build> failures)
    {
        var news = News(state, failures);
        if (news.Length == 0)
        {
            return state;
        }

        ImmutableArray<Build> waiting =
        [
            .. state.Announcing.Where(_ => !news.Any(failure => SameRun(failure, _))),
            .. news
        ];
        return state with
        {
            Notification = FailureDetector.Describe(waiting),
            Announcing = waiting
        };
    }

    /// <summary>
    /// Ends the deferrals that are due, whose pipeline has passed since or whose pull request has
    /// moved since, with the poll that brought the builds saying so. Checked on a poll because a poll is what can end one early,
    /// and the next one is never more than an interval away from one falling due. Not saved here:
    /// the poller saves the settings when these differ from the ones it was handed.
    /// </summary>
    public static SessionState LiftDeferrals(SessionState state, DateTimeOffset now)
    {
        var standing = Deferrals.Standing(state.Settings.Deferrals, state.Builds, state.PullRequests, now);
        if (standing == state.Settings.Deferrals)
        {
            return state;
        }

        return state with
        {
            Settings = state.Settings with
            {
                Deferrals = standing
            }
        };
    }

    /// <summary>
    /// How long after a poll changes what a position shows a click on it is still taken as aimed
    /// at what was there: longer than it takes to see a row move and aim again, short enough that a
    /// second click after reading the status line acts.
    /// </summary>
    public static readonly TimeSpan MoveGrace = TimeSpan.FromSeconds(1.5);

    /// <summary>
    /// Records which visible positions a poll changed. Only a poll's changes count: a group the user
    /// opened, or a filter they typed, moves rows under a pointer they know is moving them. A change
    /// still inside its grace joins the new one, where the list has not scrolled since, so a second
    /// connection's poll landing just after the first does not clear what the first moved.
    /// </summary>
    static SessionState Moved(SessionState before, ImmutableArray<Row> previous, SessionState after, ImmutableArray<Row> rows, DateTimeOffset now)
    {
        var positions = ImmutableHashSet.CreateBuilder<int>();
        if (after.Moved is { } earlier &&
            now - earlier.At < MoveGrace &&
            earlier.ScrollTop == after.ScrollTop)
        {
            positions.UnionWith(earlier.Positions);
        }

        var body = BodyRows(after);
        for (var position = 0; position < body; position++)
        {
            if (Occupant(previous, before.ScrollTop + position) != Occupant(rows, after.ScrollTop + position))
            {
                positions.Add(position);
            }
        }

        if (positions.Count == 0)
        {
            return after;
        }

        return after with
        {
            Moved = new(now, after.ScrollTop, positions.ToImmutable())
        };
    }

    /// <summary>
    /// What a position shows, as far as a click on it goes: which row, and for a build its status,
    /// since a build that finishes where it stood swaps Cancel for Retry under the pointer. Null
    /// past the end of the rows.
    /// </summary>
    static (RowIdentity Row, BuildStatus? Status)? Occupant(ImmutableArray<Row> rows, int index)
    {
        if (index < 0 ||
            index >= rows.Length)
        {
            return null;
        }

        return (Identity(rows[index]), rows[index].Build?.Status);
    }

    /// <summary>
    /// Whether a click at <paramref name="at"/> on the visible <paramref name="position"/> came
    /// within <see cref="MoveGrace"/> of a poll changing what it shows. A click from before the
    /// poll, as an unstamped one in a test reads, is not.
    /// </summary>
    public static bool JustMoved(SessionState state, int position, DateTimeOffset at) =>
        state.Moved is { } moved &&
        at >= moved.At &&
        at - moved.At < MoveGrace &&
        moved.ScrollTop == state.ScrollTop &&
        moved.Positions.Contains(position);

    static Build Offered(Build build, BuildAccess access)
    {
        if (access == BuildAccess.Watch)
        {
            return build.WatchOnly();
        }

        return build;
    }

    public static SessionState Notify(SessionState state, Notification notification) =>
        state with
        {
            Notification = notification
        };

    /// <summary>
    /// Clears the notification the loop has handed to the tray, and only that one, as
    /// <see cref="Copied"/> clears only the copy the loop made. Cleared whatever it held, one a poll
    /// put there between the frame being built and the loop clearing it went before any frame had
    /// it, and that failure was never announced.
    /// </summary>
    public static SessionState ClearNotification(SessionState state, Notification shown)
    {
        if (state.Notification != shown)
        {
            return state;
        }

        return state with
        {
            Notification = null,
            Announcing = []
        };
    }

    /// <summary>
    /// The desktop session locked. The builds as they are now are what <see cref="Unlock"/> judges
    /// news against. Locking again while locked keeps the first, or a failure between the two
    /// would never be announced.
    /// </summary>
    public static SessionState Lock(SessionState state)
    {
        if (state.Locked is not null)
        {
            return state;
        }

        return state with
        {
            Locked = new(state.Builds)
        };
    }

    /// <summary>
    /// The desktop session unlocked: one announcement of what is failing now that was not when it
    /// locked. A build that failed and went green again while locked is not news by now, and several
    /// failures are one announcement rather than a balloon each. Only pipelines held at the lock count, as a pipeline's
    /// first fetch is not news on a poll either, and a session that locked before the first poll
    /// had nothing to judge by.
    /// </summary>
    public static SessionState Unlock(SessionState state)
    {
        if (state.Locked is not { } locked)
        {
            return state;
        }

        var next = state with
        {
            Locked = null
        };
        if (!state.Settings.NotifyOnFailure)
        {
            return next;
        }

        var held = locked.Builds.Select(_ => (_.ConnectionId, _.PipelineId)).ToHashSet();
        // The latest run of each, as a failed run a newer one has passed since is still held.
        var current = state.Builds
            .Where(_ => held.Contains((_.ConnectionId, _.PipelineId)))
            .GroupBy(_ => _.Key)
            .Select(_ => _.MaxBy(_ => _.Ordering ?? DateTimeOffset.MinValue)!)
            .ToImmutableArray();
        return Announce(next, FailureDetector.NewFailures(locked.Builds, current));
    }

    public static SessionState ApplyMedians(SessionState state, ImmutableDictionary<string, TimeSpan> medians) =>
        state with
        {
            Medians = medians
        };

    /// <param name="root">The code directory the index was scanned from, or null where none is
    /// set.</param>
    public static SessionState ApplyLocalRepos(SessionState state, ImmutableDictionary<string, string> repos, string? root) =>
        state with
        {
            LocalRepos = repos,
            ScannedCodeDirectory = root
        };

    static SessionState UpdateConnection(SessionState state, string connectionId, Func<ConnectionState, ConnectionState> change)
    {
        var index = -1;
        var connections = state.Connections;
        for (var candidate = 0; candidate < connections.Length; candidate++)
        {
            if (connections[candidate].Connection.Id == connectionId)
            {
                index = candidate;
                break;
            }
        }

        if (index < 0)
        {
            return state;
        }

        return state with
        {
            Connections = connections.SetItem(index, change(connections[index]))
        };
    }

    // Triage

    /// <summary>
    /// Whether a triage of this run, or a fix, is still collecting. By run rather than by row: a
    /// retry that puts a new failure on the row gets a chip of its own to click, rather than the
    /// busy one of the run before it, whose download may still be going.
    /// </summary>
    public static bool IsTriaging(SessionState state, Build build) =>
        state.Triaging.Any(_ => SameRun(_.Build, build));

    /// <summary>
    /// Whether what is collecting for the run is a fix. Read before <see cref="EndTriage"/>, which
    /// forgets which of the two it was.
    /// </summary>
    static bool IsFixing(SessionState state, Build build) =>
        state.Triaging.Any(_ => _.Fix && SameRun(_.Build, build));

    /// <summary>
    /// The row's chip turns busy and the footer says what is being collected, until
    /// <see cref="Triaged"/> or <see cref="TriageFailed"/> ends it.
    /// <para>
    /// The clipboard is emptied at the click. Collecting takes seconds, and someone who takes the
    /// click as the copy pastes straight away; with the clipboard left alone that pastes whatever
    /// was copied before, into an agent that then works on it as if it were the failure.
    /// </para>
    /// </summary>
    /// <param name="fix">Whether the prompt being collected for asks for the fix.</param>
    public static SessionState StartTriage(SessionState state, Build build, bool fix = false)
    {
        if (IsTriaging(state, build))
        {
            return state;
        }

        return state with
        {
            Triaging = state.Triaging.Add(new(build, fix)),
            Clipboard = new("")
        };
    }

    /// <summary>
    /// The prompt is composed and waits for the window like any other copy. What the tray says
    /// about it travels with it rather than being said now: only the window taking the text puts
    /// it on the clipboard, and the user this is for has usually left the window to paste it
    /// somewhere else.
    /// <para>
    /// Where <paramref name="openedIn"/> has it typed already, it is still copied, but the tray says
    /// nothing either way. The app coming forward with the prompt in it says it is ready, and a
    /// notification to paste on top of that sends someone off to paste it a second time.
    /// </para>
    /// </summary>
    public static SessionState Triaged(SessionState state, Build build, string prompt, string status, Assistant? openedIn = null)
    {
        if (openedIn is not null)
        {
            return EndTriage(state, build) with
            {
                Clipboard = new(prompt),
                Status = status
            };
        }

        var name = $"{build.PipelineName} {build.RunNumberLabel()}".TrimEnd();
        var which = IsFixing(state, build) ? "Fix" : "Triage";
        return EndTriage(state, build) with
        {
            Clipboard = new(
                prompt,
                new("Ready to paste", $"The {which.ToLowerInvariant()} prompt for {name} is on the clipboard.", build.Key, NotificationKind.Info),
                new($"{which} prompt not copied", "Another app is holding the clipboard. Try again.", build.Key)),
            Status = status
        };
    }

    /// <summary>
    /// Told to the tray as well as the footer: whoever clicked is likely waiting in another window
    /// for a prompt that is not coming, with the clipboard still holding what they copied before.
    /// A fix is named as its prompt: "Fix failed" reads as a fix that was tried.
    /// </summary>
    public static SessionState TriageFailed(SessionState state, Build build, string status)
    {
        var title = IsFixing(state, build) ? "Fix prompt failed" : "Triage failed";
        return EndTriage(state, build) with
        {
            Status = status,
            Notification = new(title, status, build.Key)
        };
    }

    /// <summary>
    /// The AI apps the desktop has a handler for now. The same state where nothing changed, which is
    /// every time but the one after an install or a removal.
    /// </summary>
    public static SessionState FoundAssistants(SessionState state, ImmutableArray<Assistant> found)
    {
        if (state.InstalledAssistants.SequenceEqual(found))
        {
            return state;
        }

        return state with
        {
            InstalledAssistants = found
        };
    }

    /// <summary>
    /// Whether GitHub Desktop's link handler was found. The same state where it is as it was.
    /// </summary>
    public static SessionState FoundGitHubDesktop(SessionState state, bool found)
    {
        if (state.GitHubDesktop == found)
        {
            return state;
        }

        return state with
        {
            GitHubDesktop = found
        };
    }

    static SessionState EndTriage(SessionState state, Build build) =>
        state with
        {
            Triaging = state.Triaging.RemoveAll(_ => SameRun(_.Build, build))
        };

    static bool SameRun(Build first, Build second) =>
        first.SameKey(second) &&
        first.RunNumber == second.RunNumber;

    // Window

    public static SessionState SetStatus(SessionState state, string status)
    {
        if (state.Status == status)
        {
            return state;
        }

        return state with
        {
            Status = status
        };
    }

    /// <summary>
    /// Text fetched in the background, waiting for the loop to put it on the clipboard.
    /// </summary>
    public static SessionState Copy(SessionState state, string text, string status) =>
        state with
        {
            Clipboard = new(text),
            Status = status
        };

    /// <summary>
    /// Clears only the copy the loop made, so a second log that arrived meanwhile keeps its turn,
    /// and hands the tray whatever the copy carries, now that it really is on the clipboard.
    /// </summary>
    public static SessionState Copied(SessionState state, PendingCopy copy)
    {
        if (ReferenceEquals(state.Clipboard, copy))
        {
            return state with
            {
                Clipboard = null,
                Notification = copy.Copied ?? state.Notification
            };
        }

        return state;
    }

    /// <summary>
    /// What the status says when the desktop would not take the text. It asks for the click again
    /// because that is the whole remedy: whatever is holding the clipboard lets go of it in a
    /// moment, and every button that copies can be pressed twice.
    /// </summary>
    public const string ClipboardBusy = "Could not copy: another app is holding the clipboard. Try again.";

    /// <summary>
    /// Gives up on text the window would not take, after <see cref="ClipboardPump"/> has tried.
    /// Clears it for the same reason <see cref="Copied"/> does, and replaces the status that said
    /// it had been copied: a stale clipboard under a status line claiming otherwise is how this was
    /// invisible in the first place. A copy that would have been announced has its failure
    /// announced instead, or someone waiting on the first would go on waiting.
    /// </summary>
    public static SessionState CopyFailed(SessionState state, PendingCopy copy)
    {
        if (ReferenceEquals(state.Clipboard, copy))
        {
            return state with
            {
                Clipboard = null,
                Status = ClipboardBusy,
                Notification = copy.Failed ?? state.Notification
            };
        }

        return state;
    }

    public static SessionState Hide(SessionState state) =>
        state with
        {
            Hidden = true,
            Menu = null
        };

    public static SessionState Show(SessionState state) =>
        state with
        {
            Hidden = false
        };

    public static SessionState Quit(SessionState state) =>
        state with
        {
            Exit = true
        };

    static string Flag(bool value)
    {
        if (value)
        {
            return "true";
        }

        return "false";
    }
}
