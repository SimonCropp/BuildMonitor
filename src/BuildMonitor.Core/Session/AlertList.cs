/// <summary>
/// Which code scanning alerts are shown, and in what order: the one rule every reader of
/// <see cref="SessionState.CodeAlerts"/> goes through, as <see cref="PullRequestList"/> is for the
/// pull requests.
/// </summary>
static class AlertList
{
    static ShownAlerts? lastShown;

    /// <summary>
    /// The alerts the filters leave, the most severe first and within a severity the newest, since
    /// the one a push has just added is the one its author can still remember writing. Empty while
    /// the option is off, so nothing polled before it was turned off is served after.
    /// </summary>
    public static ImmutableArray<CodeAlert> Shown(SessionState state)
    {
        var settings = state.Settings;
        if (!settings.ShowCodeAlerts ||
            state.CodeAlerts.IsEmpty)
        {
            return [];
        }

        if (lastShown is { } last &&
            last.IsFor(state.CodeAlerts, settings.Filters))
        {
            return last.Shown;
        }

        ImmutableArray<CodeAlert> shown =
        [
            .. state.CodeAlerts
                .Where(_ => !Filters.ExcludesRepo(settings.Filters, _.RepoName))
                .OrderByDescending(_ => _.Severity)
                .ThenByDescending(_ => _.Created)
                .ThenBy(_ => _.Url, StringComparer.Ordinal)
        ];
        lastShown = new(state.CodeAlerts, settings.Filters, shown);
        return shown;
    }

    /// <summary>
    /// Whether an alert is one to see to now, which draws its square red and lights the tab. The
    /// rest are listed all the same: a repository newly scanned can have dozens of warnings, and a
    /// tab lit by those would say nothing the day a real hole arrives.
    /// </summary>
    public static bool Severe(CodeAlert alert) =>
        alert.Severity >= AlertSeverity.Error;
}
