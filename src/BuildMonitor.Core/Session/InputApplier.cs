/// <summary>
/// Turns one frame's <see cref="MonitorInput"/> into the next state, asking
/// <see cref="MonitorActions"/> for whatever has to happen in the world. The one place a click
/// is interpreted, for every head.
/// </summary>
static class InputApplier
{
    public static SessionState Apply(SessionState state, MonitorInput input, MonitorActions actions, IMonitorWindow window)
    {
        var after = Applied(state, input, actions, window);
        DropLeftCredential(state, after, actions);
        return EndLeftSignIn(state, after, actions);
    }

    /// <summary>
    /// Deletes the credential a new connection's sign in stored, once this input has left that
    /// connection unsaved, or changed what the credential was for. It is stored under the draft's
    /// id before there is a connection to hold it, and only the editor's own Cancel deleted it: a
    /// page opened over the editor from the tray's menu, or a quit, left it in the desktop's keyring
    /// for good, under an id nothing would name again. Checked here, once a frame, as
    /// <see cref="EndLeftSignIn"/> is, so no way out of the editor has to remember to.
    /// <para>
    /// A save is what makes the credential the connection's, and an edited connection's was its
    /// own all along, so neither is touched.
    /// </para>
    /// </summary>
    static void DropLeftCredential(SessionState before, SessionState after, MonitorActions actions)
    {
        if (before.Form is not AddConnectionFormState {SignedIn: true} draft ||
            after.Settings.Connections.Any(_ => _.Id == draft.ConnectionId))
        {
            return;
        }

        if (after is {Exit: false, Form: AddConnectionFormState {SignedIn: true} kept} &&
            kept.ConnectionId == draft.ConnectionId)
        {
            return;
        }

        actions.DeleteSecret(SecretKeys.Token(draft.ConnectionId));
        actions.DeleteSecret(SecretKeys.Refresh(draft.ConnectionId));
    }

    /// <summary>
    /// Ends the sign in this input left behind, wherever it left it: Escape, Cancel, Back, or a page
    /// the tray's menu opened over the editor. Left running, the flow went on waiting on the browser
    /// or the device code for minutes and then stored the token it got, replacing the credential of
    /// the connection the user had backed out of signing in again. Checked here, once a frame, so no
    /// transition that drops the sign in has to remember to say so.
    /// </summary>
    static SessionState EndLeftSignIn(SessionState before, SessionState after, MonitorActions actions)
    {
        if (LiveSignIn.Of(before) is not { } flow ||
            LiveSignIn.Of(after)?.FlowId == flow.FlowId)
        {
            return after;
        }

        actions.CancelSignIn(flow.FlowId);
        // Kept by a page opened over the editor, where the result would have nowhere to land.
        if (after.SignIn?.FlowId == flow.FlowId)
        {
            return MonitorSession.CancelSignIn(after);
        }

        return after;
    }

    static SessionState Applied(SessionState state, MonitorInput input, MonitorActions actions, IMonitorWindow window)
    {
        if (input is {Columns: > 0, Rows: > 0} &&
            (input.Columns != state.Columns || input.Rows != state.Rows))
        {
            state = MonitorSession.Resize(state, input.Columns, input.Rows);
        }

        if (input.Placement is { } placement &&
            placement != state.Settings.Window)
        {
            state = MonitorSession.PlaceWindow(state, placement);
            actions.SaveSettings(state.Settings);
        }

        if (input.Minimized is { } minimized)
        {
            state = MonitorSession.Minimize(state, minimized);
        }

        // The last message has been seen, unless the input is the click that copies it: cleared
        // first, the copy would take whatever the footer falls back to, "Polled 3s ago". The Undo
        // beside an exclude's message goes with it, unless it is what was clicked.
        if (input.Any &&
            input.Key != CommandKind.CopyStatus)
        {
            state = MonitorSession.SetStatus(state, "");
            if (!ClicksUndo(state, input))
            {
                state = MonitorSession.ForgetUndo(state);
            }
        }

        // A click in a list gives it the keyboard, as a click in a text box would. The wheel and a
        // hover do not: scrolling the list beside the one being read should not move the keys.
        if (input.Pane is { } focused &&
            (input.ClickedRow >= 0 ||
             input.ClickedChipRow >= 0 ||
             input.ClickedOverflowRow >= 0 ||
             input.RightClickedRow >= 0))
        {
            state = MonitorSession.ShowPane(state, focused);
        }

        // Which list the row indexes below count in.
        var pane = input.Pane ?? state.ActivePane;
        input = Picking(input);

        // The row indexes count from the top of the rows the head drew, which a wheel turned in
        // the same frame has since moved: read against the scrolled top, a click landed that many
        // rows away, and a Retry or Cancel chip there acted on another build at once.
        var drawn = state;
        var top = Top(state, pane);
        if (input.ScrollDelta != 0)
        {
            state = MonitorSession.Scroll(state, pane, input.ScrollDelta);
        }

        if (input.ScrollTo >= 0)
        {
            state = MonitorSession.ScrollTo(state, pane, input.ScrollTo);
        }

        if (input.FieldChanges is {Count: > 0} changes)
        {
            foreach (var change in changes)
            {
                state = MonitorSession.FieldChanged(state, change.Id, change.Value);
            }
        }

        // Before the clicks, so the click that lets the rows go is measured against the button the
        // pointer is on now rather than the one it was on last frame.
        state = MonitorSession.Hover(
            state,
            pane,
            input.HoveredChipRow < 0 ? -1 : top + input.HoveredChipRow,
            input.HoveredChip);

        if (input.MenuClosed)
        {
            state = MonitorSession.CloseMenu(state);
        }

        state = pane == Pane.PullRequests
            ? PullRequestRows(state, input, top, actions, window)
            : BuildRows(state, drawn, input, top, actions, window);

        if (input.ClickedMenuItem >= 0)
        {
            var (chosen, command, target) = MonitorSession.ChooseMenuItem(state, input.ClickedMenuItem);
            state = Execute(chosen, command, target, actions, window);
        }

        if (input.ClickedButton >= 0 &&
            ClickedButton(state, input) is { } button)
        {
            state = Execute(state, button.Command, null, actions, window);
        }

        if (input.ClickedField is { } field)
        {
            state = ClickField(state, field, actions);
        }

        // After the clicks, which index the rows that were on screen, and before the keys, so an
        // Enter pressed as the text changed opens what the filter left selected.
        if (input.Search is { } search)
        {
            state = MonitorSession.Search(state, search);
        }

        // Escape lets go of rows picked out together before it hides the window, as it empties the
        // filter box first: hiding, it would leave them picked for whenever the window came back.
        if (input.Key == CommandKind.Hide &&
            state.Page == Page.Builds &&
            MonitorSession.MarkedCount(state, state.ActivePane) > 0)
        {
            state = MonitorSession.Unmark(state, state.ActivePane);
        }
        else if (input.Key != CommandKind.None)
        {
            state = Execute(state, input.Key, null, actions, window);
        }

        if (input.TrayIconClicked)
        {
            state = Show(state, window);
        }

        // A failure that pops and then does nothing when clicked is the one moment the user is
        // already looking for that build: the window comes up on the builds page with its row
        // selected, ready for the log and the retry the row carries.
        if (input.ClickedNotification is { } announced)
        {
            state = Show(MonitorSession.ShowPane(MonitorSession.OpenBuilds(state), Pane.Builds), window);
            if (announced.Length > 0)
            {
                state = MonitorSession.SelectBuild(state, announced);
            }
        }

        if (input.TrayItem is { } item)
        {
            state = TrayItem(state, item, actions, window);
        }

        if (input.CloseRequested)
        {
            state = Execute(state, CommandKind.Hide, null, actions, window);
        }

        return state;
    }

    /// <summary>
    /// The first row in view of a list, which the row indexes a head reports count from.
    /// </summary>
    static int Top(SessionState state, Pane pane) =>
        pane == Pane.PullRequests ? state.PullRequestPosition.ScrollTop : state.ScrollTop;

    /// <summary>
    /// A click, a chip, a drop down or a right click on a row of the builds.
    /// </summary>
    /// <param name="drawn">The state before this input moved the list, whose rows the click was
    /// aimed at.</param>
    /// <param name="top">The first row in view when the rows were drawn, which the indexes count
    /// from.</param>
    static SessionState BuildRows(SessionState state, SessionState drawn, MonitorInput input, int top, MonitorActions actions, IMonitorWindow window)
    {
        if (input.ClickedRow >= 0)
        {
            state = ClickRow(MonitorSession.CloseMenu(state), Pane.Builds, top + input.ClickedRow, input, actions);
        }

        if (input.ClickedChipRow >= 0)
        {
            state = MonitorSession.HoverClicked(ClickChip(state, drawn, top, input.ClickedChipRow, input.ClickedChip, input.At, actions, window));
        }

        if (input.ClickedOverflowRow >= 0)
        {
            // The drop down it opens is a menu, which holds the rows still on its own until the
            // user chooses from it or dismisses it.
            state = MonitorSession.HoverClicked(MonitorSession.OpenOverflow(state, top + input.ClickedOverflowRow, input.OverflowFrom));
        }

        if (input.RightClickedRow >= 0)
        {
            state = MonitorSession.OpenMenu(state, top + input.RightClickedRow);
        }

        return state;
    }

    /// <summary>
    /// A click on a row of either list: with Shift, a range from the anchor; with Control, the row
    /// picked out or put back; otherwise the row alone selected. A Control click on a group's or a
    /// section's row is a click on it, as there is nothing on it to pick out.
    /// </summary>
    static SessionState ClickRow(SessionState state, Pane pane, int clicked, MonitorInput input, MonitorActions actions)
    {
        if (input.ClickExtends)
        {
            return MonitorSession.MarkRange(state, pane, clicked, input.ClickToggles);
        }

        if (input.ClickToggles &&
            MonitorSession.Markable(state, pane, clicked))
        {
            return MonitorSession.ToggleMark(state, pane, clicked);
        }

        if (pane == Pane.PullRequests)
        {
            state = MonitorSession.SelectPullRequestRow(state, clicked);
            // A section's header opens or closes once it is selected, as a group of builds does.
            if (state.PullRequestPosition.SelectedRow == clicked &&
                MonitorSession.SelectedPullRequestRow(state) is {IsHeader: true} header)
            {
                return MonitorSession.ToggleSection(state, header);
            }

            return state;
        }

        state = MonitorSession.SelectRow(state, clicked);
        // A group row draws an arrow and has nothing to open, so a click on it opens or closes
        // it. Selecting it alone looked like the click did nothing. A head sends a double click
        // on a group as one click, or it would open and close again.
        if (state.SelectedRow == clicked &&
            MonitorSession.SelectedRow(state) is {Kind: RowKind.Group, Group: { } group})
        {
            return ToggleGroup(state, group, actions);
        }

        return state;
    }

    /// <summary>
    /// A click with Control or Shift on a row's chip, link or overflow chip, as a click on the row:
    /// see <see cref="MonitorInput.ClickToggles"/>.
    /// </summary>
    static MonitorInput Picking(MonitorInput input)
    {
        if (input is
            {
                ClickToggles: false,
                ClickExtends: false
            })
        {
            return input;
        }

        if (input.ClickedChipRow >= 0)
        {
            return input with
            {
                ClickedRow = input.ClickedChipRow,
                ClickedChipRow = -1,
                ClickedChip = ChipKind.None
            };
        }

        if (input.ClickedOverflowRow >= 0)
        {
            return input with
            {
                ClickedRow = input.ClickedOverflowRow,
                ClickedOverflowRow = -1,
                OverflowFrom = ChipKind.None
            };
        }

        return input;
    }

    /// <summary>
    /// The same, on a row of the pull requests. A chip or a link acts on the pull request or the
    /// alert, whose row is selected first.
    /// </summary>
    static SessionState PullRequestRows(SessionState state, MonitorInput input, int top, MonitorActions actions, IMonitorWindow window)
    {
        if (input.ClickedRow >= 0)
        {
            state = ClickRow(MonitorSession.CloseMenu(state), Pane.PullRequests, top + input.ClickedRow, input, actions);
        }

        if (input.ClickedChipRow >= 0)
        {
            var row = top + input.ClickedChipRow;
            // A header carries no chip and no link, so a stale frame's click on one does nothing,
            // rather than land on the pull request clamped into its place.
            if (PullRequestProjection.At(state, row) is not null)
            {
                state = Execute(MonitorSession.SelectPullRequestRow(state, row), RowChips.Command(input.ClickedChip), null, actions, window);
            }

            state = MonitorSession.HoverClicked(state);
        }

        if (input.ClickedOverflowRow >= 0)
        {
            state = MonitorSession.HoverClicked(MonitorSession.OpenPullRequestOverflow(state, top + input.ClickedOverflowRow, input.OverflowFrom));
        }

        if (input.RightClickedRow >= 0)
        {
            state = MonitorSession.OpenPullRequestMenu(state, top + input.RightClickedRow);
        }

        return state;
    }

    /// <summary>
    /// A command that reads the selected row, while the pull requests have the keyboard. Those
    /// that a pull request answers act on it; those only a build can answer do nothing, since the
    /// build selected in the other list is out of sight, or out of mind beside it. Null for every
    /// other command, which does what it does on any list.
    /// </summary>
    static SessionState? PullRequestCommand(SessionState state, CommandKind command, string? target, MonitorActions actions, IMonitorWindow? window)
    {
        var row = MonitorSession.SelectedPullRequestRow(state);
        if (row?.Alert is { } alert &&
            AlertCommand(state, alert, command, actions, window) is { } done)
        {
            return done;
        }

        // Null on an alert's row too, so what it leaves to the switch below, such as deferring it,
        // does nothing there, as on a header.
        var pullRequest = row?.PullRequest;
        // A header's menu is its pull requests', so what it offers acts on each of them, as on
        // several picked out. Enter and its Collapse still open or close it.
        if (row is {PullRequest: null, Members.IsDefaultOrEmpty: false} &&
            command is not (CommandKind.OpenBuild or CommandKind.ToggleGroup) &&
            MarkedPullRequestCommand(state, row.Members, command, target, actions, window) is { } acted)
        {
            return acted;
        }

        switch (command)
        {
            case CommandKind.ToggleGroup:
            case CommandKind.OpenBuild when row is {IsHeader: true}:
                if (row is null)
                {
                    return state;
                }

                return MonitorSession.ToggleSection(state, row);
            case CommandKind.OpenBuild:
            case CommandKind.OpenPullRequest:
                if (pullRequest is not null)
                {
                    actions.OpenUrl(pullRequest.Url);
                }

                return state;
            case CommandKind.OpenRepo:
                if (pullRequest is not null)
                {
                    actions.OpenUrl(pullRequest.RepoUrl);
                }

                return state;
            case CommandKind.CopyBuildUrl:
                if (pullRequest is null)
                {
                    return state;
                }

                if (window is not null &&
                    !window.SetClipboard(pullRequest.Url))
                {
                    return MonitorSession.SetStatus(state, MonitorSession.ClipboardBusy);
                }

                return MonitorSession.SetStatus(state, "Copied pull request URL");
            case CommandKind.OpenMenu:
                return MonitorSession.OpenPullRequestMenu(state, state.PullRequestPosition.SelectedRow);
            case CommandKind.OpenRepoDirectory:
            {
                if (pullRequest is null ||
                    PullRequestChips.Directory(state, pullRequest) is not { } directory)
                {
                    return state;
                }

                actions.OpenDirectory(directory);
                return MonitorSession.SetStatus(state, $"Opened {directory}");
            }
            case CommandKind.CloneRepo:
            {
                if (pullRequest is null ||
                    GitHubDesktop.CloneLink(state, pullRequest) is not { } link)
                {
                    return state;
                }

                actions.OpenUrl(link);
                return MonitorSession.SetStatus(state, $"Opened GitHub Desktop to clone {GitHubDesktop.CloneName(pullRequest)}");
            }
            case CommandKind.Triage:
            {
                // Through the lookup that offered the chip, so a checkout gone since the row was
                // drawn opens no prompt that sends an assistant to it.
                if (pullRequest is null ||
                    PullRequestChips.Directory(state, pullRequest) is not { } directory)
                {
                    return state;
                }

                return PromptPullRequest(state, pullRequest, directory, fix: false, actions);
            }
            case CommandKind.Fix:
            {
                // By the rule that offered it as well as the checkout: a poll while the menu was up
                // can have found nothing holding it up any more, and a fix of nothing sends an
                // assistant to change code that is not broken.
                if (pullRequest is null ||
                    !PullRequestPrompt.Triages(pullRequest) ||
                    PullRequestChips.Directory(state, pullRequest) is not { } directory)
                {
                    return state;
                }

                return PromptPullRequest(state, pullRequest, directory, fix: true, actions);
            }
            case CommandKind.ExcludeRepo:
                if (pullRequest is null)
                {
                    return state;
                }

                return Excluded(state, MonitorSession.ExcludePullRequestRepo(state, pullRequest), actions);
            case CommandKind.ExcludeOrg:
                if (pullRequest is null)
                {
                    return state;
                }

                return Excluded(state, MonitorSession.ExcludePullRequestOrg(state, pullRequest), actions);
            case CommandKind.Defer:
                if (pullRequest is null ||
                    !int.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out var days))
                {
                    return state;
                }

                return Deferred(state, MonitorSession.DeferPullRequest(state, pullRequest, days, DateTimeOffset.UtcNow), days, actions);
            case CommandKind.OpenBranch:
            case CommandKind.OpenPipeline:
            case CommandKind.CopyLog:
            case CommandKind.Retry:
            case CommandKind.Cancel:
            case CommandKind.OpenBlocker:
            case CommandKind.CancelBlocker:
            case CommandKind.RunNext:
            case CommandKind.ExcludePipeline:
            case CommandKind.ExcludeBranch:
            case CommandKind.GroupByPrefix:
            case CommandKind.RemoveGroupPrefix:
            case CommandKind.ToggleGroupByOrg:
                return state;
            default:
                return null;
        }
    }

    /// <summary>
    /// What a command does to the code scanning alert selected, or null for one an alert has no
    /// answer to of its own, which <see cref="PullRequestCommand"/> then has.
    /// </summary>
    static SessionState? AlertCommand(SessionState state, CodeAlert alert, CommandKind command, MonitorActions actions, IMonitorWindow? window)
    {
        switch (command)
        {
            case CommandKind.OpenBuild:
            case CommandKind.OpenPullRequest:
                actions.OpenUrl(alert.Url);
                return state;
            case CommandKind.OpenRepo:
                actions.OpenUrl(alert.RepoUrl);
                return state;
            case CommandKind.CopyBuildUrl:
                if (window is not null &&
                    !window.SetClipboard(alert.Url))
                {
                    return MonitorSession.SetStatus(state, MonitorSession.ClipboardBusy);
                }

                return MonitorSession.SetStatus(state, "Copied alert URL");
            case CommandKind.OpenRepoDirectory:
            {
                if (AlertChips.Directory(state, alert) is not { } directory)
                {
                    return state;
                }

                actions.OpenDirectory(directory);
                return MonitorSession.SetStatus(state, $"Opened {directory}");
            }
            case CommandKind.CloneRepo:
            {
                if (GitHubDesktop.CloneLink(state, alert) is not { } link)
                {
                    return state;
                }

                actions.OpenUrl(link);
                return MonitorSession.SetStatus(state, $"Opened GitHub Desktop to clone {alert.RepoName}");
            }
            case CommandKind.Triage:
            {
                // Through the lookup that offered the chip, as a pull request's prompt is.
                if (AlertChips.Directory(state, alert) is not { } directory)
                {
                    return state;
                }

                return HandPrompt(state, AlertPrompt.Subject(alert), AlertPrompt.Of(alert, directory), directory, actions);
            }
            case CommandKind.ExcludeRepo:
                return Excluded(state, MonitorSession.ExcludeAlertRepo(state, alert), actions);
            case CommandKind.ExcludeOrg:
                return Excluded(state, MonitorSession.ExcludeAlertOrg(state, alert), actions);
            default:
                return null;
        }
    }

    /// <summary>
    /// A command that reads the selection while several builds are picked out together. Those that
    /// have a form for several act on each build they apply to, by the gate each applies to one, and
    /// say how many; the menu offered them only where at least one would. Those that make sense of
    /// one build alone do nothing, rather than act on whichever row holds the keyboard's cursor,
    /// and a key for one says so. Null for every other command, which does what it does with one row
    /// selected.
    /// </summary>
    static SessionState? MarkedCommand(SessionState state, ImmutableArray<Build> builds, CommandKind command, string? target, MonitorActions actions, IMonitorWindow? window)
    {
        switch (command)
        {
            case CommandKind.OpenBuild:
                foreach (var build in builds)
                {
                    actions.OpenUrl(build.BuildUrl);
                }

                return MonitorSession.SetStatus(state, $"Opened {ScreenBuilder.Plural(builds.Length, "build")}");
            case CommandKind.CopyBuildUrl:
            {
                // One a line, which is what a chat message, an issue or a terminal takes them as.
                var urls = string.Join('\n', builds.Select(_ => _.BuildUrl));
                if (window is not null &&
                    !window.SetClipboard(urls))
                {
                    return MonitorSession.SetStatus(state, MonitorSession.ClipboardBusy);
                }

                return MonitorSession.SetStatus(state, $"Copied {ScreenBuilder.Plural(builds.Length, "build URL")}");
            }
            case CommandKind.Retry:
            {
                var retried = builds.Where(_ => _.Retryable()).ToList();
                if (retried.Count == 0)
                {
                    return state;
                }

                foreach (var build in retried)
                {
                    actions.Retry(build);
                }

                return MonitorSession.SetStatus(state, $"Retrying {ScreenBuilder.Plural(retried.Count, "build")}");
            }
            case CommandKind.Cancel:
            {
                var cancelled = builds.Where(_ => _.CanCancel).ToList();
                if (cancelled.Count == 0)
                {
                    return state;
                }

                foreach (var build in cancelled)
                {
                    actions.Cancel(build);
                }

                return MonitorSession.SetStatus(state, $"Cancelling {ScreenBuilder.Plural(cancelled.Count, "build")}");
            }
            case CommandKind.Defer:
                if (!int.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out var days))
                {
                    return state;
                }

                return Deferred(state, MonitorSession.Defer(state, builds, days, DateTimeOffset.UtcNow), days, actions);
            case CommandKind.ExcludePipeline:
                return Excluded(state, MonitorSession.ExcludePipeline(state, builds), actions);
            case CommandKind.ExcludeBranch:
                return Excluded(state, MonitorSession.ExcludeBranch(state, builds), actions);
            case CommandKind.ExcludeRepo:
                return Excluded(state, MonitorSession.ExcludeRepo(state, builds), actions);
            case CommandKind.ExcludeOrg:
                return Excluded(state, MonitorSession.ExcludeOrg(state, builds), actions);
            case CommandKind.OpenRepoDirectory:
            {
                if (LocalRepos.Shared(state.LocalRepos, builds) is not { } directory)
                {
                    return state;
                }

                actions.OpenDirectory(directory);
                return MonitorSession.SetStatus(state, $"Opened {directory}");
            }
            case CommandKind.CopyLog:
                return MonitorSession.SetStatus(state, "Select one build to copy its log");
            case CommandKind.Triage:
                return MonitorSession.SetStatus(state, "Select one build to triage it");
            case CommandKind.OpenBranch:
            case CommandKind.OpenPullRequest:
            case CommandKind.OpenPipeline:
            case CommandKind.OpenRepo:
            case CommandKind.OpenBlocker:
            case CommandKind.CancelBlocker:
            case CommandKind.RunNext:
            case CommandKind.Fix:
            case CommandKind.CloneRepo:
            case CommandKind.ToggleGroup:
            case CommandKind.EditConnection when target is null:
                return state;
            default:
                return null;
        }
    }

    /// <summary>
    /// The same while several pull requests are picked out together. Null for every other command,
    /// which <see cref="PullRequestCommand"/> then reads as it does with one row selected, doing
    /// nothing for one only a build answers.
    /// </summary>
    static SessionState? MarkedPullRequestCommand(SessionState state, ImmutableArray<PullRequest> pullRequests, CommandKind command, string? target, MonitorActions actions, IMonitorWindow? window)
    {
        switch (command)
        {
            case CommandKind.OpenBuild:
            case CommandKind.OpenPullRequest:
                foreach (var pullRequest in pullRequests)
                {
                    actions.OpenUrl(pullRequest.Url);
                }

                return MonitorSession.SetStatus(state, $"Opened {ScreenBuilder.Plural(pullRequests.Length, "pull request")}");
            case CommandKind.OpenRepo:
            {
                // Each repository once, however many of its pull requests are picked.
                var repos = pullRequests
                    .Select(_ => _.RepoUrl)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var repo in repos)
                {
                    actions.OpenUrl(repo);
                }

                return MonitorSession.SetStatus(state, $"Opened {ScreenBuilder.Plural(repos.Count, "repo")}");
            }
            case CommandKind.CopyBuildUrl:
            {
                var urls = string.Join('\n', pullRequests.Select(_ => _.Url));
                if (window is not null &&
                    !window.SetClipboard(urls))
                {
                    return MonitorSession.SetStatus(state, MonitorSession.ClipboardBusy);
                }

                return MonitorSession.SetStatus(state, $"Copied {ScreenBuilder.Plural(pullRequests.Length, "pull request URL")}");
            }
            case CommandKind.OpenRepoDirectory:
            {
                if (PullRequestChips.SharedDirectory(state, pullRequests) is not { } directory)
                {
                    return state;
                }

                actions.OpenDirectory(directory);
                return MonitorSession.SetStatus(state, $"Opened {directory}");
            }
            case CommandKind.Defer:
                if (!int.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out var days))
                {
                    return state;
                }

                return Deferred(state, MonitorSession.DeferPullRequest(state, pullRequests, days, DateTimeOffset.UtcNow), days, actions);
            case CommandKind.ExcludeRepo:
                return Excluded(state, MonitorSession.ExcludePullRequestRepo(state, pullRequests), actions);
            case CommandKind.ExcludeOrg:
                return Excluded(state, MonitorSession.ExcludePullRequestOrg(state, pullRequests), actions);
            case CommandKind.Triage:
                return MonitorSession.SetStatus(state, "Select one pull request for its prompt");
            case CommandKind.Fix:
            case CommandKind.CloneRepo:
            case CommandKind.ToggleGroup:
                return state;
            default:
                return null;
        }
    }

    /// <summary>
    /// A chip acts on the selected build, so its row is selected first. A row that is gone, or is a
    /// group now, takes nothing: clamped, the selection would land on another build and act on it.
    /// </summary>
    /// <param name="drawn">The state the rows were drawn from, which says whether a poll had just
    /// moved the row under the pointer when it was clicked.</param>
    /// <param name="visible">The row's index among those drawn, counted from <paramref name="top"/>.</param>
    static SessionState ClickChip(SessionState state, SessionState drawn, int top, int visible, ChipKind chip, DateTimeOffset at, MonitorActions actions, IMonitorWindow? window)
    {
        var row = top + visible;
        var rows = RowProjection.Rows(state);
        // The folder and the repository are what a group's row carries, since both resolve its
        // members rather than one build, and a run set's branch and pull request, which its members
        // share. Every other command reads the row's build, so a group would do nothing anyway, and
        // letting one through would have a stale frame's click toggle the group.
        if (row < 0 ||
            row >= rows.Length ||
            (rows[row].Build is null &&
             chip is not (ChipKind.OpenDirectory or ChipKind.Repo) &&
             !(chip is ChipKind.Branch or ChipKind.PullRequest && rows[row].Group is {IsRunSet: true})))
        {
            return state;
        }

        // A click that would change a service's builds, on a position a poll has only just given
        // another build or another status, was aimed at what was there before. It is said rather
        // than done, and a second click, after the status line has been read, acts.
        if (rows[row].Build is { } build &&
            Changes(state, chip, build) &&
            MonitorSession.JustMoved(drawn, visible, at))
        {
            return MonitorSession.SetStatus(state, Held(chip, build));
        }

        return Execute(MonitorSession.SelectRow(state, row), RowChips.Command(chip), null, actions, window);
    }

    /// <summary>
    /// Whether the chip would change what runs on the build's service, as Retry, Cancel and Run next
    /// do, by the same gates each applies, so the status line never holds back what would not have
    /// happened anyway.
    /// </summary>
    static bool Changes(SessionState state, ChipKind chip, Build build) =>
        chip switch
        {
            ChipKind.Retry => build.Retryable(),
            ChipKind.Cancel => build.CanCancel,
            ChipKind.RunNext => MonitorSession.Descriptor(state, build) is { } descriptor && build.CanRunNext(descriptor),
            _ => false
        };

    /// <summary>
    /// What the status line says for a click held back, naming what a second click will do.
    /// </summary>
    static string Held(ChipKind chip, Build build)
    {
        var name = $"{build.PipelineName} {build.RunNumberLabel()}".TrimEnd();
        return chip switch
        {
            ChipKind.Retry => $"The rows moved as you clicked, so nothing was retried: click again to retry {name}",
            ChipKind.Cancel => $"The rows moved as you clicked, so nothing was cancelled: click again to cancel {name}",
            _ => $"The rows moved as you clicked, so the queue was left alone: click again to run {name} next"
        };
    }

    /// <summary>
    /// What a click on a form's field does, by the field's id. The one rule: a field used to carry
    /// the command as well, and nothing read it, so the two could say different things and only
    /// this one was ever obeyed.
    /// </summary>
    static SessionState ClickField(SessionState state, string id, MonitorActions actions)
    {
        if (id.StartsWith(FormFields.ConnectionPrefix, StringComparison.Ordinal))
        {
            return Execute(state, CommandKind.EditConnection, id[FormFields.ConnectionPrefix.Length..], actions, null);
        }

        if (id.StartsWith(FormFields.FilterPrefix, StringComparison.Ordinal))
        {
            return Execute(state, CommandKind.RemoveFilter, id[FormFields.FilterPrefix.Length..], actions, null);
        }

        if (id.StartsWith(FormFields.DeferralPrefix, StringComparison.Ordinal))
        {
            return Execute(state, CommandKind.RemoveDeferral, id[FormFields.DeferralPrefix.Length..], actions, null);
        }

        switch (id)
        {
            // A click on a Directory field is its Browse button: the box itself reports edits, not
            // clicks.
            case FormFields.CodeDirectory:
                return Execute(state, CommandKind.BrowseCodeDirectory, null, actions, null);
            case FormFields.AddFilter:
                return Execute(state, CommandKind.AddFilter, null, actions, null);
            case FormFields.OpenLogs:
                return Execute(state, CommandKind.OpenLogs, null, actions, null);
            case FormFields.RaiseIssue:
                return Execute(state, CommandKind.RaiseIssue, null, actions, null);
            case FormFields.Update:
                return Execute(state, CommandKind.Update, null, actions, null);
            case FormFields.Documentation:
                actions.OpenUrl("https://github.com/SimonCropp/BuildMonitor");
                return state;
            case FormFields.TokenHelp when state.Form is ConnectionFormState form:
                actions.OpenUrl(form.Descriptor.TokenHelpUrl);
                return state;
            case FormFields.ProviderDocs when state.Form is ConnectionFormState form:
                actions.OpenUrl(form.Descriptor.DocsUrl);
                return state;
            case FormFields.VerificationUrl when state.SignIn?.VerificationUrl is { } url:
                actions.OpenUrl(url);
                return state;
            default:
                return state;
        }
    }

    static SessionState TrayItem(SessionState state, string id, MonitorActions actions, IMonitorWindow window) =>
        id switch
        {
            TrayMenu.Open => Show(state, window),
            TrayMenu.PullRequests => Show(MonitorSession.ShowPane(MonitorSession.OpenBuilds(state), Pane.PullRequests), window),
            TrayMenu.Refresh => Execute(state, CommandKind.Refresh, null, actions, window),
            TrayMenu.Connections => Show(Execute(state, CommandKind.OpenConnections, null, actions, window), window),
            TrayMenu.Options => Show(Execute(state, CommandKind.OpenOptions, null, actions, window), window),
            TrayMenu.Filters => Show(Execute(state, CommandKind.OpenFilters, null, actions, window), window),
            TrayMenu.CodeDirectory => Execute(state, CommandKind.OpenCodeDirectory, null, actions, window),
            TrayMenu.Logs => Execute(state, CommandKind.OpenLogs, null, actions, window),
            TrayMenu.Issue => Execute(state, CommandKind.RaiseIssue, null, actions, window),
            // With the window, because this one now has something to show rather than something
            // to do: a menu item that opened nothing would look like it had done nothing.
            TrayMenu.Update => Show(Execute(state, CommandKind.Update, null, actions, window), window),
            TrayMenu.Exit => Execute(state, CommandKind.Quit, null, actions, window),
            _ => state
        };

    static SessionState Show(SessionState state, IMonitorWindow? window)
    {
        window?.SetHidden(false);
        window?.Focus();
        return MonitorSession.Show(state);
    }

    /// <summary>
    /// One command, from whichever surface asked for it.
    /// </summary>
    public static SessionState Execute(SessionState state, CommandKind command, string? target, MonitorActions actions, IMonitorWindow? window)
    {
        if (state is
            {
                Page: Page.Builds,
                ActivePane: Pane.PullRequests
            } &&
            MonitorSession.MarkedPullRequests(state) is {IsEmpty: false} pullRequests &&
            MarkedPullRequestCommand(state, pullRequests, command, target, actions, window) is { } actedOnPullRequests)
        {
            return actedOnPullRequests;
        }

        if (state is
            {
                Page: Page.Builds,
                ActivePane: Pane.PullRequests
            } &&
            PullRequestCommand(state, command, target, actions, window) is { } done)
        {
            return done;
        }

        if (state is
            {
                Page: Page.Builds,
                ActivePane: Pane.Builds
            } &&
            MonitorSession.Marked(state) is {IsEmpty: false} marked &&
            MarkedCommand(state, marked, command, target, actions, window) is { } acted)
        {
            return acted;
        }

        switch (command)
        {
            case CommandKind.None:
                return state;
            case CommandKind.SelectAll when state.Page == Page.Builds:
                return MonitorSession.MarkAll(state);
            case CommandKind.ExtendUp when state.Page == Page.Builds:
                return MonitorSession.ExtendSelection(state, -1);
            case CommandKind.ExtendDown when state.Page == Page.Builds:
                return MonitorSession.ExtendSelection(state, 1);
            // Only on the page that holds the lists: on a form, Ctrl+Tab belongs to the form.
            case CommandKind.ShowBuildsPane when state.Page == Page.Builds:
                return MonitorSession.ShowPane(state, Pane.Builds);
            case CommandKind.ShowPullRequestsPane when state.Page == Page.Builds:
                return MonitorSession.ShowPane(state, Pane.PullRequests);
            case CommandKind.NextPane when state.Page == Page.Builds:
                return MonitorSession.NextPane(state);
            // The keys that move through a list, likewise. Both heads send them from a form page too,
            // where they moved the selection and the scroll of the builds behind it: an arrow
            // pressed on the options left another build selected for whenever the form closed.
            case CommandKind.ScrollUp when state.Page == Page.Builds:
                return MonitorSession.Scroll(state, -1);
            case CommandKind.ScrollDown when state.Page == Page.Builds:
                return MonitorSession.Scroll(state, 1);
            case CommandKind.PageUp when state.Page == Page.Builds:
                return MonitorSession.PageUp(state);
            case CommandKind.PageDown when state.Page == Page.Builds:
                return MonitorSession.PageDown(state);
            case CommandKind.ScrollHome when state.Page == Page.Builds:
                return MonitorSession.ScrollHome(state);
            case CommandKind.ScrollEnd when state.Page == Page.Builds:
                return MonitorSession.ScrollEnd(state);
            case CommandKind.NextRow when state.Page == Page.Builds:
                return MonitorSession.NextRow(state);
            case CommandKind.PreviousRow when state.Page == Page.Builds:
                return MonitorSession.PreviousRow(state);
            case CommandKind.OpenBuild:
            case CommandKind.OpenBranch:
            case CommandKind.OpenPullRequest:
            case CommandKind.OpenPipeline:
            case CommandKind.OpenRepo:
            {
                // A group has no one build to open, so Enter or a double click opens or closes it.
                if (command == CommandKind.OpenBuild &&
                    MonitorSession.SelectedRow(state) is {Kind: RowKind.Group, Group: { } group})
                {
                    return ToggleGroup(state, group, actions);
                }

                // A group's name is its members' repository, which every member of a group agrees
                // on, so the first of them answers for the row that has no build of its own. So
                // for a run set's branch and pull request, which its members all share.
                var selected = MonitorSession.SelectedBuild(state);
                if (selected is null &&
                    MonitorSession.SelectedRow(state) is {Kind: RowKind.Group, Members: [var first, ..]} shared &&
                    (command == CommandKind.OpenRepo ||
                     (shared.Group is {IsRunSet: true} && command is CommandKind.OpenBranch or CommandKind.OpenPullRequest)))
                {
                    selected = first;
                }

                if (selected is not { } build)
                {
                    return state;
                }

                var url = command switch
                {
                    CommandKind.OpenBranch => build.BranchUrl,
                    CommandKind.OpenPullRequest => build.PullRequestUrl,
                    CommandKind.OpenPipeline => build.PipelineUrl,
                    CommandKind.OpenRepo => build.RepoUrl,
                    _ => build.BuildUrl
                };
                if (url is not null)
                {
                    actions.OpenUrl(url);
                }

                return state;
            }
            case CommandKind.CopyBuildUrl:
                if (MonitorSession.SelectedBuild(state) is { } copied)
                {
                    // Straight at the window rather than through the state, because a URL is
                    // already in hand and has nothing to fetch. That skips ClipboardPump's retry,
                    // so the one thing it has to keep is the honest status.
                    if (window is not null &&
                        !window.SetClipboard(copied.BuildUrl))
                    {
                        return MonitorSession.SetStatus(state, MonitorSession.ClipboardBusy);
                    }

                    return MonitorSession.SetStatus(state, "Copied build URL");
                }

                return state;
            case CommandKind.CopyUserCode:
                return MonitorSession.CopyUserCode(state);
            case CommandKind.CopyStatus:
                if (ScreenBuilder.StatusUrl(state, DateTimeOffset.UtcNow) is { } statusUrl)
                {
                    actions.OpenUrl(statusUrl);
                    return state;
                }

                // The footer as shown, and left as it is: a status saying it was copied would replace
                // the error being copied, often before it was read in full.
                if (ScreenBuilder.Status(state, DateTimeOffset.UtcNow) is {Length: > 0} status)
                {
                    return state with
                    {
                        Clipboard = new(status)
                    };
                }

                return state;
            case CommandKind.CopyLog:
                if (MonitorSession.SelectedBuild(state) is { } logged)
                {
                    return CopyLog(state, logged, actions);
                }

                return state;
            case CommandKind.Triage:
                if (MonitorSession.SelectedBuild(state) is { } triaged)
                {
                    return Triage(state, triaged, fix: false, actions);
                }

                return state;
            case CommandKind.Fix:
                if (MonitorSession.SelectedBuild(state) is { } fixing)
                {
                    return Triage(state, fixing, fix: true, actions);
                }

                return state;
            case CommandKind.Retry:
                if (MonitorSession.SelectedBuild(state) is { } retry)
                {
                    return Retry(state, retry, actions);
                }

                return state;
            case CommandKind.Cancel:
                if (MonitorSession.SelectedBuild(state) is { } cancel)
                {
                    return Cancel(state, cancel, actions);
                }

                return state;
            case CommandKind.OpenBlocker:
                if (MonitorSession.SelectedBlocker(state) is { } blocking)
                {
                    actions.OpenUrl(blocking.BuildUrl);
                }

                return state;
            case CommandKind.CancelBlocker:
                if (MonitorSession.SelectedBlocker(state) is { } blocker)
                {
                    return Cancel(state, blocker, actions);
                }

                return state;
            case CommandKind.RunNext:
                if (MonitorSession.SelectedBuild(state) is { } next)
                {
                    return RunNext(state, next, actions);
                }

                return state;
            case CommandKind.OpenRepoDirectory:
            {
                // Resolved through the same lookup that decided to offer the chip, so the two
                // cannot disagree about which checkout the row belongs to. A group's row resolves
                // its members, which offer it only while they are all the one checkout.
                if (MonitorSession.SelectedRow(state) is not { } opening ||
                    LocalRepos.Shared(state.LocalRepos, opening.Builds) is not { } directory)
                {
                    return state;
                }

                actions.OpenDirectory(directory);
                return MonitorSession.SetStatus(state, $"Opened {directory}");
            }
            case CommandKind.CloneRepo:
            {
                // Through the rule that offered the chip, so a checkout found since the row was
                // drawn opens nothing rather than a second clone of it.
                if (MonitorSession.SelectedBuild(state) is not { } cloning ||
                    GitHubDesktop.CloneLink(state, cloning) is not { } link)
                {
                    return state;
                }

                actions.OpenUrl(link);
                return MonitorSession.SetStatus(state, $"Opened GitHub Desktop to clone {cloning.RepoName}");
            }
            // Asked for rather than shown: see MonitorActions.BrowseDirectory. What it picks comes
            // back through Picked.
            case CommandKind.BrowseCodeDirectory:
                if (state.Form is OptionsFormState browsing)
                {
                    actions.BrowseDirectory(Started(browsing));
                }

                return state;
            case CommandKind.Refresh:
                // No status of its own: the poller marks each connection polling on the next
                // frame, and the footer counts that poll down. A "Refreshing" here outranked it
                // and stayed until the next click, so the counting never showed.
                actions.Refresh(null);
                return state;
            case CommandKind.ToggleGroup:
                if (MonitorSession.SelectedRow(state)?.Group is { } toggled)
                {
                    return ToggleGroup(state, toggled, actions);
                }

                return state;
            // The menu a right click would open on the selected row, so everything it offers,
            // Exclude and Group by prefix among it, has a way in from the keyboard.
            case CommandKind.OpenMenu:
                if (state.Page != Page.Builds)
                {
                    return state;
                }

                return MonitorSession.OpenMenu(state, state.SelectedRow);
            case CommandKind.GroupByPrefix:
            {
                if (target is not {Length: > 0})
                {
                    return state;
                }

                var grouped = MonitorSession.GroupByPrefix(state, target);
                actions.SaveSettings(grouped.Settings);
                return MonitorSession.SetStatus(grouped, $"Grouping by {target}");
            }
            case CommandKind.RemoveGroupPrefix:
            {
                if (target is not {Length: > 0})
                {
                    return state;
                }

                var ungrouped = MonitorSession.RemoveGroupPrefix(state, target);
                actions.SaveSettings(ungrouped.Settings);
                return MonitorSession.SetStatus(ungrouped, $"Stopped grouping by {target}");
            }
            case CommandKind.ToggleGroupByOrg:
            {
                var byOrg = MonitorSession.ToggleGroupByOrg(state);
                actions.SaveSettings(byOrg.Settings);
                if (byOrg.Settings.GroupByOrg)
                {
                    return MonitorSession.SetStatus(byOrg, "Grouping by org");
                }

                return MonitorSession.SetStatus(byOrg, "Stopped grouping by org");
            }
            case CommandKind.ExcludePipeline:
            {
                if (MonitorSession.SelectedRow(state) is not { } row)
                {
                    return state;
                }

                return Excluded(state, MonitorSession.ExcludePipeline(state, row.Builds), actions);
            }
            case CommandKind.ExcludeBranch:
            {
                if (MonitorSession.SelectedRow(state) is not { } row)
                {
                    return state;
                }

                return Excluded(state, MonitorSession.ExcludeBranch(state, row.Builds), actions);
            }
            case CommandKind.ExcludeRepo:
            {
                if (MonitorSession.SelectedRow(state) is not { } row)
                {
                    return state;
                }

                return Excluded(state, MonitorSession.ExcludeRepo(state, row.Builds), actions);
            }
            case CommandKind.ExcludeOrg:
            {
                if (MonitorSession.SelectedRow(state) is not { } row)
                {
                    return state;
                }

                return Excluded(state, MonitorSession.ExcludeOrg(state, row.Builds), actions);
            }
            case CommandKind.Defer:
            {
                if (MonitorSession.SelectedBuild(state) is not { } failed ||
                    !int.TryParse(target, NumberStyles.None, CultureInfo.InvariantCulture, out var days))
                {
                    return state;
                }

                return Deferred(state, MonitorSession.Defer(state, failed, days, DateTimeOffset.UtcNow), days, actions);
            }
            case CommandKind.UndoExclude:
            {
                if (state.Undo is not { } undo)
                {
                    return state;
                }

                state = MonitorSession.UndoExclude(state);
                actions.SaveSettings(state.Settings);
                return MonitorSession.SetStatus(state, $"Showing the {undo.What} again");
            }
            case CommandKind.OpenBuilds:
                return MonitorSession.OpenBuilds(state);
            case CommandKind.OpenConnections:
                return MonitorSession.OpenConnections(state);
            case CommandKind.OpenOptions:
                actions.FindAssistants();
                actions.FindGitHubDesktop();
                return MonitorSession.OpenOptions(state);
            case CommandKind.OpenAbout:
                return MonitorSession.OpenAbout(state);
            case CommandKind.OpenFilters:
                return MonitorSession.OpenFilters(state);
            case CommandKind.AddConnection:
                return MonitorSession.OpenAddConnection(state, Guid.NewGuid().ToString("N"));
            case CommandKind.EditConnection:
            {
                var id = target ?? MonitorSession.SelectedRow(state)?.Connection?.Id;
                if (id is null)
                {
                    return state;
                }

                return MonitorSession.OpenEditConnection(state, id);
            }
            case CommandKind.EditUnhealthyConnection:
                // Resolved from the state as the button was, so it opens the connection it named.
                if (MonitorSession.NeedingUser(state) is not { } unhealthy)
                {
                    return state;
                }

                return MonitorSession.OpenEditConnection(state, unhealthy.Connection.Id);
            case CommandKind.GrantAccess:
                if (MonitorSession.GrantUrl(state) is { } grantUrl)
                {
                    actions.OpenUrl(grantUrl);
                }

                return state;
            case CommandKind.RemoveConnection:
                return MonitorSession.OpenRemoveConnection(state);
            case CommandKind.ConfirmRemoveConnection:
            {
                // Only from the page that asked, so no other page's button can reach the delete.
                if (state.Form is not RemoveConnectionFormState removing)
                {
                    return state;
                }

                // Gone since the page opened, which leaves nothing to remove and no editor to go
                // back to, only the page the editor was opened from.
                if (state.Connection(removing.ConnectionId)?.Connection is not { } removed)
                {
                    return MonitorSession.CloseForm(state);
                }

                state = MonitorSession.CloseForm(MonitorSession.RemoveConnection(state, removed.Id));
                // The connection goes either way: a credential the store would not let go of is
                // worth saying, and is not worth keeping a connection the user asked to remove.
                var token = actions.DeleteSecret(SecretKeys.Token(removed.Id));
                var refresh = actions.DeleteSecret(SecretKeys.Refresh(removed.Id));
                actions.SaveSettings(state.Settings);
                if ((token ?? refresh) is { } failed)
                {
                    return MonitorSession.SetStatus(state, $"Removed {removed.Name}, but its credential could not be deleted: {failed}");
                }

                return MonitorSession.SetStatus(state, $"Removed {removed.Name}");
            }
            case CommandKind.AddFilter:
                return MonitorSession.AddFilter(state);
            case CommandKind.RemoveFilter:
                if (int.TryParse(target, out var index))
                {
                    return MonitorSession.RemoveFilter(state, index);
                }

                return state;
            case CommandKind.RemoveDeferral:
                if (int.TryParse(target, out var ended))
                {
                    return MonitorSession.RemoveDeferral(state, ended);
                }

                return state;
            case CommandKind.SignIn:
            {
                if (state.Form is not ConnectionFormState form)
                {
                    return state;
                }

                var method = ConnectionDraft.Method(form);
                if (method == AuthMethod.Token)
                {
                    return state;
                }

                var connection = ConnectionDraft.Build(form);
                var flowId = Guid.NewGuid();
                state = MonitorSession.BeginSignIn(state, connection, method, flowId);
                actions.SignIn(connection, method, flowId);
                return state;
            }
            // The flow itself is ended by Apply, as every way of leaving a sign in is.
            case CommandKind.CancelSignIn:
                return MonitorSession.CancelSignIn(state);
            case CommandKind.TestConnection:
            {
                if (state.Form is not ConnectionFormState form)
                {
                    return state;
                }

                // The answer comes back under this id, which only this editor's latest test holds.
                var testId = Guid.NewGuid();
                actions.Test(ConnectionDraft.Build(form), ConnectionDraft.Token(form), testId);
                return MonitorSession.BeginTest(state, testId);
            }
            case CommandKind.Save:
                return Save(state, actions);
            case CommandKind.CancelForm:
            {
                // A no to removing goes back to the editor it was asked from, edits and all. Escape
                // on that page arrives here too.
                if (state.Form is RemoveConnectionFormState)
                {
                    return MonitorSession.CancelRemoveConnection(state);
                }

                // Escape on the sign in page is that page's Cancel, back to the editor the sign in
                // was started from. Taken as the editor's, it closed the editor too, and backing out
                // of a browser tab threw away the connection being added with everything typed in it.
                if (state.Page == Page.SignIn)
                {
                    return MonitorSession.CancelSignIn(state);
                }

                // The token a new connection's sign in stored goes with it: see DropLeftCredential.
                return MonitorSession.CloseForm(state);
            }
            case CommandKind.OpenLogs:
                actions.OpenLogs();
                return state;
            case CommandKind.OpenCodeDirectory:
                // Only offered while the option holds something, so an empty one here is a menu
                // built before a save that cleared it.
                if (state.Settings.CodeDirectory is {Length: > 0} code)
                {
                    actions.OpenDirectory(code);
                }

                return state;
            case CommandKind.RaiseIssue:
                actions.RaiseIssue();
                return state;
            case CommandKind.Update:
            {
                // Listed here rather than by the page, which is a pure projection of the state and
                // is built every frame: processes are not something to enumerate sixty times a
                // second, and the set warned about should be the set the user agreed to. Checked
                // again at every opening rather than once a run, since a tray stays up for weeks and
                // a release in between is the one this page is opened to find.
                var opened = MonitorSession.OpenUpdate(state, actions.RunningServers());
                actions.CheckForUpdate();
                return opened;
            }
            case CommandKind.ConfirmUpdate:
                actions.Update();
                // Returned rather than left to the action, which is what makes it happen: a quit
                // swapped into the host from inside an action is undone the moment this returns.
                return MonitorSession.Quit(state);
            case CommandKind.Hide:
                window?.SetHidden(true);
                return MonitorSession.Hide(state);
            case CommandKind.Quit:
                return MonitorSession.Quit(state);
            default:
                return state;
        }
    }

    /// <summary>
    /// The folder the chooser came back with, put in the field Browse was clicked beside. Applied in
    /// a mutation of its own once the chooser has closed, and only if the options are still the page
    /// open: they can have been saved or left from the tray's menu while it was up.
    /// </summary>
    public static SessionState Picked(SessionState state, string directory)
    {
        if (state.Form is not OptionsFormState)
        {
            return state;
        }

        return MonitorSession.FieldChanged(state, FormFields.CodeDirectory, directory);
    }

    /// <summary>
    /// Where the chooser opens: what is typed in the field, so a second Browse starts where the
    /// first one left off rather than at the desktop's idea of home.
    /// </summary>
    static string? Started(OptionsFormState form)
    {
        if (form.Value(FormFields.CodeDirectory) is {Length: > 0} typed)
        {
            return typed;
        }

        return null;
    }

    /// <summary>
    /// Against the buttons drawn, which still hold the Undo: the click is resolved against them
    /// again once it is gone, which is why ScreenBuilder puts it last.
    /// </summary>
    static bool ClicksUndo(SessionState state, MonitorInput input) =>
        input.ClickedButton >= 0 &&
        (input.ClickedButtonCommand ??
         ScreenBuilder.Buttons(state)
             .ElementAtOrDefault(input.ClickedButton)?
             .Command) == CommandKind.UndoExclude;

    /// <summary>
    /// The footer button clicked, by the command the drawn button carried, and only while the state
    /// still offers it. The footer changes between the frame and the click without any input: a
    /// poll puts the connection's Sign in button up or takes it down, just before an Undo, so the
    /// slot the pointer was on can hold the button beside it by the time the click is read, and the
    /// index alone opened the editor instead of undoing, or undid instead of opening it. The index is
    /// read against the state only where nothing says what was drawn, which is a test.
    /// </summary>
    static Button? ClickedButton(SessionState state, MonitorInput input)
    {
        var buttons = ScreenBuilder.Buttons(state);
        if (input.ClickedButtonCommand is { } drawn)
        {
            return buttons.FirstOrDefault(_ => _.Command == drawn && _.Enabled);
        }

        if (buttons.ElementAtOrDefault(input.ClickedButton) is {Enabled: true} button)
        {
            return button;
        }

        return null;
    }

    /// <summary>
    /// Saved at once, as an exclude is: which groups are open is kept for the next start, and a
    /// save held back for the exit would be lost to a shutdown that never lets the tray exit.
    /// </summary>
    static SessionState ToggleGroup(SessionState state, GroupKey group, MonitorActions actions)
    {
        state = MonitorSession.ToggleGroup(state, group);
        actions.SaveSettings(state.Settings);
        return state;
    }

    /// <summary>
    /// Saves the filter an exclusion added and names what it dropped: the rows it was asked on are
    /// gone by the time the status is read, so nothing else on the screen says. The footer offers
    /// Undo for as long as that message stands. An exclusion that added nothing, its filter being
    /// there already, has nothing to save, to report or to take back.
    /// </summary>
    /// <summary>
    /// Saves a deferral that was made and says so. One that was not, such as of a build that is no
    /// longer failing, leaves nothing to save or report, even where the Undo still holds an earlier
    /// deferral, which would otherwise be announced again.
    /// </summary>
    static SessionState Deferred(SessionState before, SessionState after, int days, MonitorActions actions)
    {
        if (ReferenceEquals(after.Settings, before.Settings) ||
            after.Undo is not {Deferrals.IsEmpty: false} undo)
        {
            return after;
        }

        actions.SaveSettings(after.Settings);
        return MonitorSession.SetStatus(after, $"Deferred the {undo.What} for {Deferrals.Span(days)}");
    }

    static SessionState Excluded(SessionState before, SessionState after, MonitorActions actions)
    {
        if (ReferenceEquals(after.Settings, before.Settings) ||
            after.Undo is not { } undo)
        {
            return after;
        }

        actions.SaveSettings(after.Settings);
        return MonitorSession.SetStatus(after, $"Excluded {undo.What}");
    }

    static SessionState Retry(SessionState state, Build build, MonitorActions actions)
    {
        if (!build.Retryable())
        {
            return state;
        }

        actions.Retry(build);
        return MonitorSession.SetStatus(state, $"Retrying {build.PipelineName} {build.RunNumberLabel()}".TrimEnd());
    }

    static SessionState Cancel(SessionState state, Build build, MonitorActions actions)
    {
        if (!build.CanCancel)
        {
            return state;
        }

        actions.Cancel(build);
        return MonitorSession.SetStatus(state, $"Cancelling {build.PipelineName} {build.RunNumberLabel()}".TrimEnd());
    }

    /// <summary>
    /// Gated again here rather than trusted from the chip that was drawn, as <see cref="Triage"/>
    /// is: a poll between the frame and the click can have started the build, and a build already
    /// running has no place in a queue to be moved to.
    /// </summary>
    static SessionState RunNext(SessionState state, Build build, MonitorActions actions)
    {
        if (MonitorSession.Descriptor(state, build) is not { } descriptor ||
            !build.CanRunNext(descriptor))
        {
            return state;
        }

        actions.RunNext(build);
        // The name is composed first rather than interpolated in place: a queued build often has no
        // number yet, and trimming the end cannot reach a gap with the rest of the sentence after it.
        var name = $"{build.PipelineName} {build.RunNumberLabel()}".TrimEnd();
        return MonitorSession.SetStatus(state, $"Moving {name} to the front of the queue");
    }

    static SessionState CopyLog(SessionState state, Build build, MonitorActions actions)
    {
        if (!build.LogCopyable())
        {
            return state;
        }

        actions.CopyLog(build);
        return MonitorSession.SetStatus(state, $"Fetching the log of {build.PipelineName} {build.RunNumberLabel()}".TrimEnd());
    }

    /// <summary>
    /// Gated again here rather than trusted from the chip that was drawn: a poll between the frame
    /// and the click can have finished the build green, or the watcher can have lost the checkout,
    /// and either leaves a download with nothing to say.
    /// <para>
    /// A run already collecting is left to finish. A second click is what a slow download invites,
    /// and it would fetch the whole bundle again, only to copy the same prompt a second time.
    /// </para>
    /// <para>
    /// No status is set: the footer says what is collecting for as long as it is, from the state,
    /// which is what outlives the next click clearing whatever the click set.
    /// </para>
    /// </summary>
    /// <param name="fix">Whether the prompt asks for the fix. Either way the same files are
    /// collected, so a run already collecting for one is left to finish for the other too.</param>
    static SessionState Triage(SessionState state, Build build, bool fix, MonitorActions actions)
    {
        if (!build.LogCopyable() ||
            LocalRepos.Find(state.LocalRepos, build) is null ||
            MonitorSession.IsTriaging(state, build))
        {
            return state;
        }

        actions.Triage(build, fix);
        return MonitorSession.StartTriage(state, build, fix);
    }

    static SessionState PromptPullRequest(SessionState state, PullRequest pullRequest, string directory, bool fix, MonitorActions actions)
    {
        var providerId = state.Connections
            .FirstOrDefault(_ => _.Connection.Id == pullRequest.ConnectionId)?
            .Connection.ProviderId ?? "";
        return HandPrompt(state, PullRequestPrompt.Subject(pullRequest, fix), PullRequestPrompt.Of(pullRequest, directory, providerId, fix), directory, actions);
    }

    /// <summary>
    /// A pull request's or an alert's prompt, copied and opened in the AI app the options pick, as a
    /// build's triage is, but at the click: everything it says is already in the state, so there is
    /// no download to wait for and no busy chip. The apps are those last found rather than looked
    /// for again, since on Linux looking starts a process for each, and this is the loop's thread.
    /// </summary>
    static SessionState HandPrompt(SessionState state, string subject, string prompt, string directory, MonitorActions actions)
    {
        var assistant = Assistants.Resolve(state.Settings.TriageAssistant, state.InstalledAssistants);
        var (_, lead) = PromptHandoff.Hand(subject, prompt, directory, assistant, actions.OpenAssistant);
        return MonitorSession.Copy(state, prompt, lead);
    }

    static SessionState Save(SessionState state, MonitorActions actions) =>
        state.Form switch
        {
            OptionsFormState form => SaveOptions(state, form, actions),
            FiltersFormState form => SaveFilters(state, form, actions),
            AddConnectionFormState form => SaveConnection(state, form, actions, MonitorSession.AddConnection),
            EditConnectionFormState form => SaveConnection(state, form, actions, MonitorSession.ReplaceConnection),
            _ => state
        };

    static SessionState SaveOptions(SessionState state, OptionsFormState form, MonitorActions actions)
    {
        if (!OptionsDraft.TryBuild(form, state.Settings, out var settings, out var error))
        {
            return MonitorSession.SetFormError(state, error);
        }

        string? runAtLoginError = null;
        if (settings.RunAtStartup != state.Settings.RunAtStartup)
        {
            runAtLoginError = actions.SetRunAtLogin(settings.RunAtStartup);
        }

        state = MonitorSession.ApplySettings(state, settings);
        actions.SaveSettings(settings);
        // The rest of the options are saved either way: one of them not taking is worth
        // saying, and is not worth throwing the others away over.
        return MonitorSession.SetStatus(MonitorSession.OpenBuilds(state), runAtLoginError ?? "Options saved");
    }

    static SessionState SaveFilters(SessionState state, FiltersFormState form, MonitorActions actions)
    {
        state = MonitorSession.ApplySettings(
            state,
            state.Settings with
            {
                Filters = form.Filters,
                // Only those the page left and a poll has not since ended: the page's copy is from
                // when it opened, and saved whole it would bring back one that ended while it was
                // open, such as a fixed pipeline's, to hide that pipeline's next break.
                Deferrals = state.Settings.Deferrals.RemoveAll(_ => !form.Deferrals.Contains(_))
            });
        actions.SaveSettings(state.Settings);
        return MonitorSession.SetStatus(MonitorSession.OpenBuilds(state), "Filters saved");
    }

    /// <summary>
    /// Each editor passes how its connection goes into the settings, rather than this looking up
    /// whether one with the id exists: a lookup is a guess at which page the save came from.
    /// </summary>
    static SessionState SaveConnection(SessionState state, ConnectionFormState form, MonitorActions actions, Func<SessionState, Connection, SessionState> apply)
    {
        if (ConnectionDraft.Validate(form) is { } error)
        {
            return MonitorSession.SetFormError(state, error);
        }

        var connection = ConnectionDraft.Build(form);
        if (ConnectionDraft.Token(form) is { } token)
        {
            // Before anything is saved, so a store that refuses leaves the editor open with what was
            // typed, rather than a connection saved with no credential.
            if (actions.StoreSecret(SecretKeys.Token(connection.Id), token) is { } failed)
            {
                return MonitorSession.SetFormError(state, new($"Could not store the credential: {failed}", FormFields.Token));
            }

            // A sign in's refresh token outlives a token pasted over it, and the poller traded it
            // for a fresh sign in once the pasted token expired: polling went on as whoever signed
            // in, under a connection that now said it used a token.
            if (connection.Auth == AuthMethod.Token)
            {
                actions.DeleteSecret(SecretKeys.Refresh(connection.Id));
            }
        }

        state = apply(state, connection);
        actions.SaveSettings(state.Settings);
        actions.Refresh(connection.Id);
        return MonitorSession.SetStatus(MonitorSession.CloseForm(state), $"Saved {connection.Name}");
    }
}
