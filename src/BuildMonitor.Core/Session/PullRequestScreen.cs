/// <summary>
/// The pull request list as a <see cref="BuildsPage"/>, and the tabs over the two lists. A pull
/// request's row is composed as a build's is, into a <see cref="BuildRow"/>, so every head draws
/// the second list with the code that draws the first: its columns, marks, links, chips, hovers,
/// menu and scroll bar. What each cell holds is decided here, so no head reads a pull request. The
/// code scanning alerts under them are composed by <see cref="AlertRows"/>.
/// </summary>
static class PullRequestScreen
{
    /// <summary>
    /// What the filter box says on hover while this list has the keyboard: the same text is tried
    /// against both lists, and each list's rows say different things.
    /// </summary>
    const string searchTooltip = "Filter by repository, number, title, author or branch";

    const string alertsSearchTooltip = "Filter by repository, number, title, author or branch, or an alert's rule or file";

    /// <summary>
    /// The list, sliced to the visible rows. <paramref name="hidden"/> leaves the rows out, as the
    /// builds page does while no one can see it.
    /// </summary>
    /// <param name="marked">The pull requests picked out together, as
    /// <see cref="MonitorSession.MarkedPullRequests"/> gives them, which the footer counts too.</param>
    public static BuildsPage Page(SessionState state, DateTimeOffset now, ImmutableArray<PullRequest> marked, bool hidden)
    {
        var shown = PullRequestList.Shown(state);
        var alerts = AlertList.Shown(state);
        var header = Header(state, shown, alerts.Length);
        var filterTooltip = alerts.IsEmpty ? searchTooltip : alertsSearchTooltip;
        if (hidden)
        {
            return new(header, [], 0, 0, -1, 0, 0, [], [], [], false, state.Search, filterTooltip, "");
        }

        var rows = PullRequestProjection.Rows(state);
        var body = MonitorSession.BodyRows(state);
        var position = state.PullRequestPosition;
        var top = Math.Clamp(position.ScrollTop, 0, Math.Max(0, rows.Length - body));
        // Across every pull request rather than the visible rows, and the ones a filter hides, so
        // the columns hold still while scrolling and typing, as the builds' do.
        var authors = AuthorNames.Of(shown
            .Where(_ => _.Role != PullRequestRole.Authored)
            .Select(_ => _.Author));
        var visible = rows.Skip(top).Take(body).ToList();
        var composed = new List<BuildRow>(visible.Count);
        // Every row picked out together draws as selected, as the builds' do.
        HashSet<string>? urls = null;
        if (!marked.IsEmpty)
        {
            urls = marked.Select(_ => _.Url).ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        for (var index = 0; index < visible.Count; index++)
        {
            var drawn = urls is null
                ? top + index == position.SelectedRow
                : visible[index].PullRequest is { } pullRequest && urls.Contains(pullRequest.Url);
            composed.Add(Compose(state, visible[index], drawn, now, authors));
        }

        var selected = position.SelectedRow >= top && position.SelectedRow < top + visible.Count
            ? position.SelectedRow - top
            : -1;
        var loading = Loading(state, rows.Length);
        var names = shown
            .Select(_ => _.RepoName)
            .Concat(alerts.Select(_ => _.RepoName))
            .Select(BuildExtensions.ShortRepoName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var headers = rows.Where(_ => _.IsHeader).ToList();
        var marks = shown
            .Select(ReviewMarks.Of)
            .Where(_ => _.Length > 0)
            .ToList();
        return new(
            header,
            composed,
            top,
            rows.Length,
            selected,
            shown.Count(_ => _.Checks == PullRequestChecks.Failing),
            shown.Count(_ => _.Checks == PullRequestChecks.Pending),
            names,
            [.. headers.Select(_ => _.Name)],
            [
                .. shown
                    .Select(DetailText)
                    .Concat(alerts.Select(AlertRows.DetailText))
                    .Concat(headers.Select(SectionDetail))
                    .Distinct(StringComparer.Ordinal)
            ],
            loading,
            state.Search,
            filterTooltip,
            Empty(state, shown, !alerts.IsEmpty, rows.Length, loading),
            authors.Values.Distinct().ToList(),
            MemberNames: names,
            MarkedGroupNames: [],
            MarkedDetails: [],
            NameMarks: shown.Any(_ => RepoHosts.MarkOf(_.RepoUrl).Length > 0) ||
                       alerts.Any(_ => RepoHosts.MarkOf(_.RepoUrl).Length > 0),
            DetailMarks: marks.Count > 0,
            Providers: marks.Count > 0);
    }

    /// <summary>
    /// What the list's header, and its tab, count: one number for each section, as its header
    /// names it, so the count of the user's own waiting on them is not swollen by those waiting on
    /// a reviewer. The last is left out at none, as the builds' header leaves out none failing. All
    /// of them rather than those a filter leaves, as the builds' header counts every pipeline.
    /// Before the first answer it says so, since "0 to review" then claimed a quiet morning the poll
    /// had not yet looked for. Others' and the alerts last, and left out at none, as those in review
    /// are. With pull requests turned off it is the alerts alone, since "0 to review" would then be
    /// of a list nobody asked for.
    /// <para>
    /// "In review" rather than "waiting": beside a tab called "Waiting on you", a count of those
    /// waiting on somebody else read as the opposite of what it was.
    /// </para>
    /// </summary>
    static string Header(SessionState state, ImmutableArray<PullRequest> shown, int alerts)
    {
        var found = ScreenBuilder.Plural(alerts, "alert");
        if (!state.Settings.ShowPullRequests)
        {
            return found;
        }

        if (Loading(state, shown.Length))
        {
            return "loading";
        }

        var review = shown.Count(_ => _.Role == PullRequestRole.Review);
        var inReview = shown.Count(PullRequestList.WaitsOnReview);
        var others = shown.Count(_ => _.Role == PullRequestRole.Other);
        var header = $"{review} to review, {shown.Length - review - inReview - others} yours";
        if (inReview > 0)
        {
            header = $"{header}, {inReview} in review";
        }

        if (others > 0)
        {
            header = $"{header}, {others} others";
        }

        if (alerts > 0)
        {
            header = $"{header}, {found}";
        }

        return header;
    }

    /// <summary>
    /// No rows because a connection that lists pull requests has not been asked yet, rather than
    /// because nothing is waiting. A connection that cannot be polled at all, signed out or
    /// failing, is never asked, and its spinner would turn for good: the footer says why instead.
    /// </summary>
    static bool Loading(SessionState state, int rows) =>
        rows == 0 &&
        state.Settings.ShowPullRequests &&
        state.Connections.Any(_ => ProviderDescriptors.Get(_.Connection.ProviderId).ListsPullRequests &&
                                   !state.PullRequestPolls.ContainsKey(_.Connection.Id) &&
                                   _.Health is ConnectionHealth.Unpolled or ConnectionHealth.Polling or ConnectionHealth.Ok);

    /// <summary>
    /// What the body says with no rows: still asking, a connection that could not say, nothing
    /// matching the filter, or nothing waiting. An empty list is the answer this list exists to
    /// give, so it is only said where every connection that lists pull requests has answered.
    /// </summary>
    /// <param name="alerts">Whether there are any alerts, shown or left out by the filter box.</param>
    static string Empty(SessionState state, ImmutableArray<PullRequest> shown, bool alerts, int rows, bool loading)
    {
        if (rows > 0)
        {
            return "";
        }

        if (loading)
        {
            return "Loading pull requests";
        }

        var search = state.Search.Trim();
        if (search.Length > 0 &&
            alerts)
        {
            return $"Nothing matches \"{search}\"";
        }

        if (search.Length > 0 &&
            shown.Length > 0)
        {
            return $"No pull requests match \"{search}\"";
        }

        foreach (var connection in state.Connections)
        {
            if (state.PullRequestPolls.GetValueOrDefault(connection.Connection.Id)?.Error is { } error)
            {
                return $"{connection.Connection.Name}: {error}";
            }

            if (Unasked(state, connection) is { } unasked)
            {
                return unasked;
            }
        }

        return "Nothing is waiting on you";
    }

    /// <summary>
    /// Why a connection that lists pull requests has never been asked for them: it is signed out or
    /// failing, and is not polled until that is put right. Left to the fall through, its list said
    /// nothing was waiting, of a search nobody had run.
    /// </summary>
    static string? Unasked(SessionState state, ConnectionState connection)
    {
        var name = connection.Connection.Name;
        if (state.PullRequestPolls.ContainsKey(connection.Connection.Id) ||
            !ProviderDescriptors.Get(connection.Connection.ProviderId).ListsPullRequests)
        {
            return null;
        }

        return connection.Health switch
        {
            ConnectionHealth.NeedsAuth => $"Sign in to {name} to see its pull requests",
            ConnectionHealth.RateLimited => $"{name} is rate limited, so its pull requests have not been asked for yet",
            ConnectionHealth.Error => $"{name} is failing to poll, so its pull requests have not been asked for yet",
            _ => null
        };
    }

    static BuildRow Compose(SessionState state, PullRequestRow row, bool selected, DateTimeOffset now, IReadOnlyDictionary<string, string> authors)
    {
        if (row.Alert is { } alert)
        {
            return AlertRows.Compose(state, alert, selected, now);
        }

        if (row.PullRequest is not { } pullRequest)
        {
            return ComposeSection(row, selected, state.Settings.PullRequestOrder);
        }

        var mark = ReviewMarks.Of(pullRequest);
        // Who opened it, on every row but the user's own, which they opened.
        var author = pullRequest is {Role: not PullRequestRole.Authored, Author: { } login} &&
                     authors.TryGetValue(login.Trim(), out var shown)
            ? shown
            : "";
        return new(
            RowKind.Member,
            StatusOf(pullRequest.Checks),
            BuildExtensions.ShortRepoName(pullRequest.RepoName),
            ChipKind.Repo,
            RepoHosts.MarkOf(pullRequest.RepoUrl),
            // The square is the checks, and the pull request's page is where they are listed.
            ChipKind.PullRequest,
            [new(DetailText(pullRequest), ChipKind.PullRequest)],
            mark,
            mark.Length > 0 ? ChipKind.PullRequest : ChipKind.None,
            // The text renderer cannot draw the mark, so it writes the word in the column it keeps for
            // what the pixel heads draw as pictures.
            ReviewMarks.Word(mark),
            -1,
            Progress.Age(now - PullRequestList.AgeFrom(state.Settings, pullRequest)),
            selected,
            false,
            PullRequestChips.Of(state, pullRequest),
            TooltipsOf(pullRequest, mark, now, state.Settings.PullRequestOrder),
            author);
    }

    /// <summary>
    /// A header: its name and how many it holds, behind the arrow a group of builds has. No square
    /// of its own, since its pull requests' checks are not one state, and no chips.
    /// </summary>
    static BuildRow ComposeSection(PullRequestRow row, bool selected, PullRequestOrder order) =>
        new(
            RowKind.Group,
            BuildStatus.Unknown,
            row.Name,
            ChipKind.None,
            "",
            ChipKind.None,
            [new(SectionDetail(row))],
            "",
            ChipKind.None,
            "",
            -1,
            "",
            selected,
            row.Expanded,
            [],
            [new(RowPart.Row, SectionTooltip(row, order))]);

    static string SectionTooltip(PullRequestRow row, PullRequestOrder order)
    {
        var section = row.Section;
        if (row is {Section: PullRequestSection.Others, Repo: { } repo})
        {
            return $"Others' open pull requests in {repo}, the newest first. Its menu acts on all of them";
        }

        if (section == PullRequestSection.Review &&
            order == PullRequestOrder.Modified)
        {
            return "Pull requests waiting on your review, the most recently changed first";
        }

        return section switch
        {
            PullRequestSection.Review => "Pull requests waiting on your review, the longest waiting first",
            PullRequestSection.Yours => "Your open pull requests where the next move is yours, those sent back, failing or in conflict first",
            PullRequestSection.Alerts => "Open code scanning alerts on the default branch of the repos you watch, the most severe first",
            _ => "Your open pull requests waiting on a review, with nothing for you to do until it comes"
        };
    }

    static string SectionDetail(PullRequestRow header)
    {
        if (header.Section == PullRequestSection.Alerts)
        {
            return AlertRows.SectionDetail(header.Count);
        }

        return ScreenBuilder.Plural(header.Count, "pull request");
    }

    /// <summary>
    /// The number and the title, which is how GitHub's own lists name a pull request, a draft's
    /// title led by the word GitHub's lists put there.
    /// </summary>
    static string DetailText(PullRequest pullRequest)
    {
        var draft = pullRequest.Draft ? "Draft: " : "";
        return $"#{pullRequest.Number} {draft}{pullRequest.Title}";
    }

    /// <summary>
    /// The checks as the square a build's status is drawn as, so a head colours them with the
    /// palette it already has: still running reads as a build running.
    /// </summary>
    static BuildStatus StatusOf(PullRequestChecks checks) =>
        checks switch
        {
            PullRequestChecks.Passing => BuildStatus.Succeeded,
            PullRequestChecks.Failing => BuildStatus.Failed,
            PullRequestChecks.Pending => BuildStatus.Running,
            _ => BuildStatus.Unknown
        };

    static string ChecksText(PullRequestChecks checks) =>
        checks switch
        {
            PullRequestChecks.Passing => "Checks passing",
            PullRequestChecks.Failing => "Checks failing",
            PullRequestChecks.Pending => "Checks running",
            _ => "No checks"
        };

    /// <summary>
    /// The row's age said in full, of the date <see cref="PullRequestList.AgeFrom"/> counts it
    /// from.
    /// </summary>
    static string TimingTooltip(PullRequest pullRequest, PullRequestOrder order, string opened, string updated, string modified)
    {
        if (pullRequest.Role == PullRequestRole.Other)
        {
            return opened;
        }

        if (order == PullRequestOrder.Modified)
        {
            return modified;
        }

        if (pullRequest.Role == PullRequestRole.Review)
        {
            return opened;
        }

        return updated;
    }

    static IReadOnlyList<RowTooltip> TooltipsOf(PullRequest pullRequest, string mark, DateTimeOffset now, PullRequestOrder order)
    {
        var head = pullRequest.HeadRepository is { } fork
            ? $"{fork}:{pullRequest.HeadBranch}"
            : pullRequest.HeadBranch;
        List<string> lines =
        [
            pullRequest.Title,
            $"{head} into {pullRequest.BaseBranch}",
            ChecksText(pullRequest.Checks)
        ];
        if (ReviewMarks.Tooltip(mark) is {Length: > 0} review)
        {
            lines.Add(review);
        }

        var opened = pullRequest.Author is null
            ? $"Opened {Progress.Age(now - pullRequest.Created)} ago"
            : $"Opened by {pullRequest.Author} {Progress.Age(now - pullRequest.Created)} ago";
        var updated = $"Updated {Progress.Age(now - pullRequest.Updated)} ago";
        var modified = $"Last commit, comment or review {Progress.Age(now - pullRequest.Modified)} ago";
        lines.Add(opened);
        lines.Add(updated);
        lines.Add(modified);
        List<RowTooltip> tooltips =
        [
            new(RowPart.Row, string.Join('\n', lines)),
            new(RowPart.Status, $"{ChecksText(pullRequest.Checks)}: open the pull request"),
            new(RowPart.Name, $"Open {pullRequest.RepoName}"),
            new(RowPart.Pipeline, $"Open pull request #{pullRequest.Number}"),
            new(RowPart.Timing, TimingTooltip(pullRequest, order, opened, updated, modified))
        ];
        if (ReviewMarks.Tooltip(mark) is {Length: > 0} marked)
        {
            tooltips.Add(new(RowPart.DetailIcon, marked));
        }

        return tooltips;
    }

    /// <summary>
    /// The open menu, where it was opened on this list and its row is in view.
    /// </summary>
    public static MenuOverlay? Menu(SessionState state, BuildsPage page)
    {
        if (state.Menu is not {Pane: Pane.PullRequests} open ||
            open.Row < page.ScrollTop ||
            open.Row >= page.ScrollTop + page.Rows.Count)
        {
            return null;
        }

        return new(open.Row - page.ScrollTop, open.Items.Select(_ => new MenuEntry(_.Label, _.SeparatorAbove)).ToList(), open.Overflow, Pane.PullRequests);
    }

    /// <summary>
    /// What the second list is called, on its tab and in the tray's menu: by what puts a row in it
    /// rather than by what the rows are, since they are not all pull requests.
    /// </summary>
    public const string Title = "Waiting on you";

    /// <summary>
    /// The tabs over the two lists, the builds first.
    /// </summary>
    public static PaneLayout Layout(SessionState state, PaneArrangement arrangement, BuildsPage builds, BuildsPage pullRequests)
    {
        var alerts = AlertList.Shown(state);
        var waiting = PullRequestList.Shown(state).Any(PullRequestList.WaitsOnUser) ||
                      alerts.Any(AlertList.Severe);
        return new(
            arrangement,
            state.ActivePane,
            [
                new(Pane.Builds, "Builds", builds.Header, builds.FailingCount > 0, "The builds of every connection"),
                new(Pane.PullRequests, Title, pullRequests.Header, waiting, LayoutTooltip(state.Settings, !alerts.IsEmpty))
            ]);
    }

    static string LayoutTooltip(Settings settings, bool alerts)
    {
        const string found = "code scanning alerts";
        if (!settings.ShowPullRequests)
        {
            return "Open code scanning alerts in the repos you watch";
        }

        if (settings.ShowOtherPullRequests)
        {
            const string others = "others' in the repos you watch";
            return alerts
                ? $"Pull requests waiting on your review, your own, {others}, and {found}"
                : $"Pull requests waiting on your review, your own, and {others}";
        }

        return alerts
            ? $"Pull requests waiting on your review, your own, and {found}"
            : "Pull requests waiting on your review, and your own";
    }
}
