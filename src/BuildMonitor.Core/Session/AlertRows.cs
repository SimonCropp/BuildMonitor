/// <summary>
/// A code scanning alert as a row of the pull request list, composed into the
/// <see cref="BuildRow"/> every other row is, so no head knows of alerts: apart from its square,
/// what one says is all text those heads already draw.
/// </summary>
static class AlertRows
{
    public static BuildRow Compose(SessionState state, CodeAlert alert, bool selected, DateTimeOffset now) =>
        new(
            RowKind.Member,
            AlertList.Severe(alert) ? BuildStatus.Failed : BuildStatus.Unknown,
            BuildExtensions.ShortRepoName(alert.RepoName),
            ChipKind.Repo,
            RepoHosts.MarkOf(alert.RepoUrl),
            // The kind a pull request's links are, being what a click on this list opens a row by:
            // the alert's page.
            ChipKind.PullRequest,
            [new(DetailText(alert), ChipKind.PullRequest)],
            "",
            ChipKind.None,
            "",
            -1,
            Progress.Age(now - alert.Created),
            selected,
            false,
            AlertChips.Of(state, alert),
            TooltipsOf(alert, now));

    /// <summary>
    /// The severity and what the rule looks for. The severity in words here rather than in a column
    /// or a mark of its own, which the pixel heads would each have to be taught to draw, and the
    /// square's red cannot tell a critical alert from a plain error.
    /// </summary>
    public static string DetailText(CodeAlert alert)
    {
        if (alert.Severity == AlertSeverity.Unrated)
        {
            return alert.Title;
        }

        return $"{alert.Severity}: {alert.Title}";
    }

    public static string SectionDetail(int count) =>
        ScreenBuilder.Plural(count, "alert");

    /// <summary>
    /// The file and line an alert is on, or null for one on no file.
    /// </summary>
    public static string? Place(CodeAlert alert)
    {
        if (alert is {Path: not null, Line: { } line})
        {
            return $"{alert.Path}:{line.ToString(CultureInfo.InvariantCulture)}";
        }

        return alert.Path;
    }

    /// <summary>
    /// The scanner and the rule of its that found an alert, or the scanner alone where it named no
    /// rule.
    /// </summary>
    public static string FoundBy(CodeAlert alert)
    {
        if (alert.Rule.Length == 0)
        {
            return alert.Tool;
        }

        return $"{alert.Tool} rule {alert.Rule}";
    }

    static IReadOnlyList<RowTooltip> TooltipsOf(CodeAlert alert, DateTimeOffset now)
    {
        var found = $"Found {Progress.Age(now - alert.Created)} ago";
        List<string> lines = [DetailText(alert)];
        if (Place(alert) is { } place)
        {
            lines.Add(place);
        }

        lines.Add(FoundBy(alert));
        lines.Add(found);
        return
        [
            new(RowPart.Row, string.Join('\n', lines)),
            new(RowPart.Status, $"{Rating(alert)}: open the alert"),
            new(RowPart.Name, $"Open {alert.RepoName}"),
            // In full rather than just what a click does: a long title is cut short to fit, and the
            // file is what says whether it is worth opening.
            new(RowPart.Pipeline, string.Join('\n', [.. lines, "Click to open the alert"])),
            new(RowPart.Timing, found)
        ];
    }

    static string Rating(CodeAlert alert)
    {
        if (alert.Severity == AlertSeverity.Unrated)
        {
            return "No severity given";
        }

        return $"{alert.Severity} severity";
    }
}
