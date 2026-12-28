/// <summary>
/// Code scanning alerts for the state, list and tool tests, each told apart by its number.
/// </summary>
static class CodeAlertFixtures
{
    public static CodeAlert Make(int number, AlertSeverity severity = AlertSeverity.Medium, string repo = "VerifyTests/Verify", string connectionId = "gh") =>
        new(
            connectionId,
            repo,
            $"https://github.com/{repo}",
            number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"cs/rule-{number}",
            $"Finding {number}",
            severity,
            "CodeQL",
            $"What was found at {number}.",
            $"src/File{number}.cs",
            number,
            $"https://github.com/{repo}/security/code-scanning/{number}",
            Fixtures.Now - TimeSpan.FromHours(number));

    /// <summary>
    /// The canonical alerts, out of order: one that needs seeing to, two that can wait, of which
    /// DiffEngine's is in a repository checked out in <see cref="Fixtures.LocalRepoIndex"/>, and one
    /// about no file from a scanner that gives no severity.
    /// </summary>
    public static ImmutableArray<CodeAlert> Canonical() =>
    [
        new(
            "gh",
            "VerifyTests/DiffEngine",
            "https://github.com/VerifyTests/DiffEngine",
            "3",
            "actions/missing-workflow-permissions",
            "Workflow does not contain permissions",
            AlertSeverity.Medium,
            "CodeQL",
            "Actions job or workflow does not limit the permissions of the GITHUB_TOKEN.",
            ".github/workflows/on-tag-do-release.yml",
            8,
            "https://github.com/VerifyTests/DiffEngine/security/code-scanning/3",
            Fixtures.Now - TimeSpan.FromDays(4)),
        new(
            "gh",
            "SimonCropp/Polyfill",
            "https://github.com/SimonCropp/Polyfill",
            "12",
            "",
            "Unpinned base image",
            AlertSeverity.Unrated,
            "Scorecard",
            null,
            null,
            null,
            "https://github.com/SimonCropp/Polyfill/security/code-scanning/12",
            Fixtures.Now - TimeSpan.FromMinutes(5)),
        new(
            "gh",
            "SimonCropp/BuildMonitor",
            "https://github.com/SimonCropp/BuildMonitor",
            "7",
            "cs/sql-injection",
            "SQL query built from user-controlled sources",
            AlertSeverity.High,
            "CodeQL",
            "This query depends on this ASP.NET Core MVC action method parameter.",
            "src/Store/Query.cs",
            42,
            "https://github.com/SimonCropp/BuildMonitor/security/code-scanning/7",
            Fixtures.Now - TimeSpan.FromHours(2)),
        new(
            "gh",
            "VerifyTests/Verify",
            "https://github.com/VerifyTests/Verify",
            "9",
            "cs/useless-assignment-to-local",
            "Useless assignment to local variable",
            AlertSeverity.Warning,
            "CodeQL",
            "This assignment to text is useless, since its value is never read.",
            "src/Verify/Scrubber.cs",
            117,
            "https://github.com/VerifyTests/Verify/security/code-scanning/9",
            Fixtures.Now - TimeSpan.FromDays(1))
    ];

    /// <summary>
    /// The pull requests' canonical list with the alerts under it, its tab shown.
    /// </summary>
    public static SessionState OnPullRequests(SessionState? state = null) =>
        MonitorSession.ApplyCodeAlerts(PullRequestFixtures.OnPullRequests(state), "gh", Canonical());

    /// <summary>
    /// The alerts alone, as someone who turned the pull requests off has them, their tab shown.
    /// </summary>
    public static SessionState Alone(SessionState? state = null) =>
        MonitorSession.ShowPane(MonitorSession.ApplyCodeAlerts(state ?? Fixtures.WithBuilds(), "gh", Canonical()), Pane.PullRequests);

    /// <summary>
    /// The row of the alert with that number.
    /// </summary>
    public static int RowOf(SessionState state, string number)
    {
        var rows = PullRequestProjection.Rows(state);
        for (var index = 0; index < rows.Length; index++)
        {
            if (rows[index].Alert?.Number == number)
            {
                return index;
            }
        }

        throw new($"No row for alert {number}");
    }
}
