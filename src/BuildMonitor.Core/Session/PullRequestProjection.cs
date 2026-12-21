/// <summary>
/// The rows of the pull request list: <see cref="PullRequestList.Shown"/>, narrowed by the filter
/// box, under a header for each section that has any. The one rule every reader of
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
        last = new(BranchChecks.Of(state), state.Settings, state.Search, state.ClosedSections, rows);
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
            var members = shown.Where(_ => PullRequestList.SectionOf(_) == section).ToList();
            if (members.Count == 0)
            {
                continue;
            }

            // A filter typed opens a closed section, as it lifts a build out of its closed group:
            // a match hidden under a header reads as no match.
            var expanded = search.Length > 0 ||
                           !state.ClosedSections.Contains(section);
            rows.Add(new(RowKind.Group, section, null, members.Count, expanded));
            if (!expanded)
            {
                continue;
            }

            foreach (var pullRequest in members)
            {
                rows.Add(new(RowKind.Member, section, pullRequest));
            }
        }

        return rows.ToImmutable();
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

    static bool Contains(string? text, string search) =>
        text is not null &&
        text.Contains(search, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The pull request a row of the list stands for, by its index, or null for a header and an
    /// index past the end.
    /// </summary>
    public static PullRequest? At(SessionState state, int row)
    {
        var rows = Rows(state);
        if (row < 0 ||
            row >= rows.Length)
        {
            return null;
        }

        return rows[row].PullRequest;
    }
}
