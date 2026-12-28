/// <summary>
/// The rows of the pull request list: <see cref="PullRequestList.Shown"/>, narrowed by the filter
/// box, under a header for each section that has any, and others' under one for each repository,
/// beside the sections rather than inside one, since no head draws a header inside another. Last,
/// under one header, <see cref="AlertList.Shown"/>. The one rule every reader of
/// <see cref="SessionState.PullRequestPosition"/> goes through, as <see cref="RowProjection"/> is
/// for the builds.
/// <para>
/// Handed back while the state holds the same instances of what it read, for the reason the
/// builds' rows are: the clock rebuilds the screen every second the window is open, and every
/// key and click reads the rows again.
/// </para>
/// </summary>
static class PullRequestProjection
{
    static ProjectedPullRequests? last;

    public static ImmutableArray<PullRequestRow> Rows(SessionState state)
    {
        if (last is { } previous &&
            previous.IsFor(state))
        {
            return previous.Rows;
        }

        var rows = Project(state);
        last = new(BranchChecks.Of(state), state.CodeAlerts, state.Settings, state.Search, state.ClosedSections, state.OpenedOtherRepos, state.ClosedWhileFiltering, rows);
        return rows;
    }

    static ImmutableArray<PullRequestRow> Project(SessionState state)
    {
        var search = state.Search.Trim();
        var shown = PullRequestList.Shown(state)
            .Where(_ => Matches(_, search))
            .ToList();
        var rows = ImmutableArray.CreateBuilder<PullRequestRow>();
        foreach (var section in (PullRequestSection[]) [PullRequestSection.Review, PullRequestSection.Yours, PullRequestSection.Waiting])
        {
            // In the order Shown puts them, which within the user's own is those waiting on them first.
            ImmutableArray<PullRequest> members = [.. shown.Where(_ => PullRequestList.SectionOf(_) == section)];
            var expanded = Expanded(state, search, section, null, !state.ClosedSections.Contains(section));
            Add(rows, section, MonitorSession.SectionName(section), members, expanded, null);
        }

        // Shown puts them in order of repository, so each one's run together.
        var others = shown
            .Where(_ => _.Role == PullRequestRole.Other)
            .GroupBy(_ => _.RepoName, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var shortNames = others
            .GroupBy(_ => BuildExtensions.ShortRepoName(_.Key), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(_ => _.Key, _ => _.Count(), StringComparer.OrdinalIgnoreCase);
        foreach (var repo in others)
        {
            var expanded = Expanded(state, search, PullRequestSection.Others, repo.Key, state.OpenedOtherRepos.Contains(repo.Key));
            Add(rows, PullRequestSection.Others, OthersName(repo.Key, shortNames), [.. repo], expanded, repo.Key);
        }

        AddAlerts(state, search, rows);
        return rows.ToImmutable();
    }

    /// <summary>
    /// The alerts under their header, below every pull request: one is seldom as pressing as someone
    /// waiting, and a repository's first scan can find dozens.
    /// </summary>
    static void AddAlerts(SessionState state, string search, ImmutableArray<PullRequestRow>.Builder rows)
    {
        const PullRequestSection section = PullRequestSection.Alerts;
        var alerts = AlertList.Shown(state)
            .Where(_ => Matches(_, search))
            .ToList();
        if (alerts.Count == 0)
        {
            return;
        }

        var name = MonitorSession.SectionName(section);
        var expanded = Expanded(state, search, section, null, !state.ClosedSections.Contains(section));
        rows.Add(new(RowKind.Group, section, null, name, Expanded: expanded, Alerts: alerts.Count));
        if (expanded)
        {
            rows.AddRange(alerts.Select(_ => new PullRequestRow(RowKind.Member, section, null, name, Alert: _)));
        }
    }

    /// <summary>
    /// Whether a header's pull requests follow it. A filter typed opens a closed one, as it lifts a
    /// build out of its closed group, since a match hidden under a header reads as no match; one
    /// closed from its row since then stays closed, or under a filter no header would close.
    /// <paramref name="open"/> is whether it is open without one.
    /// </summary>
    static bool Expanded(SessionState state, string search, PullRequestSection section, string? repo, bool open)
    {
        if (search.Length == 0)
        {
            return open;
        }

        return !state.ClosedWhileFiltering.Contains(PullRequestRow.Id(section, repo));
    }

    /// <summary>
    /// Whether the filter box holds anything, as the rows read it, which is what decides whether a
    /// header is closed through <see cref="SessionState.ClosedWhileFiltering"/>.
    /// </summary>
    public static bool Filtering(SessionState state) =>
        state.Search.Trim().Length > 0;

    static void Add(ImmutableArray<PullRequestRow>.Builder rows, PullRequestSection section, string name, ImmutableArray<PullRequest> members, bool expanded, string? repo)
    {
        if (members.IsEmpty)
        {
            return;
        }

        rows.Add(new(RowKind.Group, section, null, name, members, expanded, repo));
        if (!expanded)
        {
            return;
        }

        foreach (var pullRequest in members)
        {
            rows.Add(new(RowKind.Member, section, pullRequest, name, Repo: repo));
        }
    }

    /// <summary>
    /// What a header of one repository's others is called: the repository by the short name its
    /// rows go by, or by its whole name where another header would share the short one, as two
    /// owners' forks of one project do.
    /// </summary>
    static string OthersName(string repo, IReadOnlyDictionary<string, int> shortNames)
    {
        var name = BuildExtensions.ShortRepoName(repo);
        if (shortNames.GetValueOrDefault(name) > 1)
        {
            name = repo;
        }

        return $"Others · {name}";
    }

    /// <summary>
    /// Whether what was typed is in the repository, the number, the title, the author or either
    /// branch, ignoring case. The filter box is one for both lists, so its text is tried against
    /// what each list's rows say.
    /// </summary>
    public static bool Matches(PullRequest pullRequest, string search)
    {
        if (search.Length == 0)
        {
            return true;
        }

        return Contains(pullRequest.RepoName, search) ||
               Contains($"#{pullRequest.Number}", search) ||
               Contains(pullRequest.Title, search) ||
               Contains(pullRequest.Author, search) ||
               Contains(pullRequest.HeadBranch, search) ||
               Contains(pullRequest.BaseBranch, search);
    }

    /// <summary>
    /// Whether what was typed is in what an alert's row or its hover says: the repository, the
    /// number, the severity and title, the rule or the file.
    /// </summary>
    static bool Matches(CodeAlert alert, string search)
    {
        if (search.Length == 0)
        {
            return true;
        }

        return Contains(alert.RepoName, search) ||
               Contains($"#{alert.Number}", search) ||
               Contains(AlertRows.DetailText(alert), search) ||
               Contains(alert.Rule, search) ||
               Contains(alert.Path, search);
    }

    static bool Contains(string? text, string search) =>
        text is not null &&
        text.Contains(search, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The row of a pull request or an alert, by its index, or null for a header and an index past
    /// the end.
    /// </summary>
    public static PullRequestRow? At(SessionState state, int row)
    {
        var rows = Rows(state);
        if (row < 0 ||
            row >= rows.Length ||
            rows[row].IsHeader)
        {
            return null;
        }

        return rows[row];
    }
}
