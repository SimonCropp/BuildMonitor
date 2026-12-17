/// <summary>
/// Pull requests for the state and list tests, each told apart by its number, and the canonical
/// state with the option to watch them on.
/// </summary>
static class PullRequestFixtures
{
    public static PullRequest Make(int number, PullRequestRole role = PullRequestRole.Review, string repo = "VerifyTests/Verify", string connectionId = "gh") =>
        new(
            connectionId,
            role,
            repo,
            $"https://github.com/{repo}",
            number.ToString(System.Globalization.CultureInfo.InvariantCulture),
            $"Change {number}",
            $"https://github.com/{repo}/pull/{number}",
            "someone",
            false,
            PullRequestChecks.Passing,
            PullRequestReview.Required,
            false,
            $"branch-{number}",
            null,
            "main",
            Fixtures.Now - TimeSpan.FromDays(1),
            Fixtures.Now - TimeSpan.FromHours(1),
            Fixtures.Now - TimeSpan.FromHours(2));

    public static SessionState Watching(SessionState? state = null)
    {
        state ??= Fixtures.WithBuilds();
        return MonitorSession.ApplySettings(state, state.Settings with
        {
            ShowPullRequests = true
        });
    }

    /// <summary>
    /// The canonical list: two waiting on review, one failing its checks with changes asked for
    /// and one still running them, three of the user's own, in conflict, approved and a draft, and
    /// two more of theirs waiting only on a review, one with its checks passing and one still running
    /// them.
    /// DiffEngine is checked out under the code directory in <see cref="Fixtures.LocalRepoIndex"/>,
    /// so with <see cref="Fixtures.WithLocalRepos"/> its row carries the folder chip.
    /// </summary>
    public static ImmutableArray<PullRequest> Canonical() =>
    [
        new(
            "gh",
            PullRequestRole.Review,
            "VerifyTests/Verify",
            "https://github.com/VerifyTests/Verify",
            "1412",
            "Scrub inline guids",
            "https://github.com/VerifyTests/Verify/pull/1412",
            "jdoe",
            false,
            PullRequestChecks.Failing,
            PullRequestReview.ChangesRequested,
            false,
            "inline-guids",
            "jdoe/Verify",
            "main",
            Fixtures.Now - TimeSpan.FromHours(3),
            Fixtures.Now - TimeSpan.FromMinutes(20),
            Fixtures.Now - TimeSpan.FromHours(1)),
        new(
            "gh",
            PullRequestRole.Review,
            "SimonCropp/Polyfill",
            "https://github.com/SimonCropp/Polyfill",
            "301",
            "Add Lock polyfill",
            "https://github.com/SimonCropp/Polyfill/pull/301",
            "octocat",
            false,
            PullRequestChecks.Pending,
            PullRequestReview.Required,
            false,
            "lock",
            null,
            "main",
            Fixtures.Now - TimeSpan.FromDays(1),
            Fixtures.Now - TimeSpan.FromHours(5),
            Fixtures.Now - TimeSpan.FromHours(5)),
        new(
            "gh",
            PullRequestRole.Authored,
            "VerifyTests/DiffEngine",
            "https://github.com/VerifyTests/DiffEngine",
            "640",
            "Tray rewrite",
            "https://github.com/VerifyTests/DiffEngine/pull/640",
            "simon",
            false,
            PullRequestChecks.Passing,
            PullRequestReview.Required,
            true,
            "tray",
            null,
            "main",
            Fixtures.Now - TimeSpan.FromDays(9),
            Fixtures.Now - TimeSpan.FromDays(5),
            Fixtures.Now - TimeSpan.FromDays(6)),
        new(
            "gh",
            PullRequestRole.Authored,
            "VerifyTests/Verify",
            "https://github.com/VerifyTests/Verify",
            "1409",
            "Async scrubbers",
            "https://github.com/VerifyTests/Verify/pull/1409",
            "simon",
            false,
            PullRequestChecks.Passing,
            PullRequestReview.Approved,
            false,
            "async-scrubbers",
            null,
            "main",
            Fixtures.Now - TimeSpan.FromDays(2),
            Fixtures.Now - TimeSpan.FromHours(2),
            Fixtures.Now - TimeSpan.FromHours(3)),
        new(
            "gh",
            PullRequestRole.Authored,
            "SimonCropp/BuildMonitor",
            "https://github.com/SimonCropp/BuildMonitor",
            "171",
            "Pull request pane",
            "https://github.com/SimonCropp/BuildMonitor/pull/171",
            "simon",
            true,
            PullRequestChecks.None,
            PullRequestReview.None,
            false,
            "pull-request-pane",
            null,
            "main",
            Fixtures.Now - TimeSpan.FromHours(4),
            Fixtures.Now - TimeSpan.FromHours(1),
            Fixtures.Now - TimeSpan.FromHours(4)),
        new(
            "gh",
            PullRequestRole.Authored,
            "VerifyTests/Verify",
            "https://github.com/VerifyTests/Verify",
            "1415",
            "Bump Argon",
            "https://github.com/VerifyTests/Verify/pull/1415",
            "simon",
            false,
            PullRequestChecks.Passing,
            PullRequestReview.Required,
            false,
            "bump-argon",
            null,
            "main",
            Fixtures.Now - TimeSpan.FromDays(3),
            Fixtures.Now - TimeSpan.FromDays(3),
            Fixtures.Now - TimeSpan.FromDays(3)),
        new(
            "gh",
            PullRequestRole.Authored,
            "SimonCropp/Polyfill",
            "https://github.com/SimonCropp/Polyfill",
            "305",
            "Span helpers",
            "https://github.com/SimonCropp/Polyfill/pull/305",
            "simon",
            false,
            PullRequestChecks.Pending,
            PullRequestReview.Required,
            false,
            "span-helpers",
            null,
            "main",
            Fixtures.Now - TimeSpan.FromHours(6),
            Fixtures.Now - TimeSpan.FromMinutes(30),
            Fixtures.Now - TimeSpan.FromMinutes(45))
    ];

    /// <summary>
    /// Watching, with <see cref="Canonical"/> polled, at the fixtures' 120 columns, which hold the
    /// lists behind tabs, the builds' tab shown.
    /// </summary>
    public static SessionState WithPullRequests(SessionState? state = null) =>
        MonitorSession.ApplyPullRequests(Watching(state), "gh", Canonical());

    /// <summary>
    /// The pull requests' tab shown.
    /// </summary>
    public static SessionState OnPullRequests(SessionState? state = null) =>
        MonitorSession.ShowPane(WithPullRequests(state), Pane.PullRequests);

    /// <summary>
    /// Wide enough for the two lists side by side.
    /// </summary>
    public static SessionState Split(SessionState? state = null) =>
        MonitorSession.Resize(WithPullRequests(state), 200, 30);

    /// <summary>
    /// The row of the pull request with that number.
    /// </summary>
    public static int RowOf(SessionState state, string number)
    {
        var rows = PullRequestProjection.Rows(state);
        for (var index = 0; index < rows.Length; index++)
        {
            if (rows[index].PullRequest?.Number == number)
            {
                return index;
            }
        }

        throw new($"No row for #{number}");
    }
}
