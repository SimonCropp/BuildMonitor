/// <summary>
/// The pull request step of a connection's cycle: on its own cadence, and never the builds' problem.
/// </summary>
public class PullRequestPollerTests
{
    const string graphUrl = "https://api.github.com/graphql";

    const string onePullRequest =
        """
        {"data":{"review":{"nodes":[
          {"number":1412,"title":"Scrub inline guids","url":"https://github.com/VerifyTests/Verify/pull/1412","createdAt":"2025-12-29T10:00:00Z","updatedAt":"2026-01-01T09:00:00Z","headRefName":"scrub-guids","baseRefName":"main","repository":{"nameWithOwner":"VerifyTests/Verify","url":"https://github.com/VerifyTests/Verify"}}
        ]},"authored":{"nodes":[]}}}
        """;

    static FakeHttpHandler Handler(string? graph = onePullRequest, HttpStatusCode status = HttpStatusCode.OK)
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                """[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"}]""")
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows?per_page=100",
                """{"total_count":1,"workflows":[{"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"}]}""")
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"total_count":1,"workflow_runs":[
                  {"id":499,"workflow_id":10,"run_number":1,"status":"completed","conclusion":"success","head_branch":"main","html_url":"https://github.com/x/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:00Z","pull_requests":[]}
                ]}
                """);
        if (graph is not null)
        {
            handler.Map("POST", graphUrl, graph, status);
        }

        return handler;
    }

    static (SessionHost Host, MemorySecretStore Secrets) Setup(bool watching = true)
    {
        var settings = new Settings
        {
            Connections = [Fixtures.GitHub],
            ShowPullRequests = watching,
            ShowCodeAlerts = false
        };
        var host = new SessionHost(SessionState.Start(settings));
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(Fixtures.GitHub.Id), "token");
        return (host, secrets);
    }

    // The searches for the user's own, not the query of others' in the repositories watched,
    // which goes to the same address on its own interval.
    static int Searches(FakeHttpHandler handler) =>
        handler.Requests.Count(_ => _.StartsWith($"POST {graphUrl}", StringComparison.Ordinal) &&
                                    _.Contains("search(", StringComparison.Ordinal));

    static int OthersQueries(FakeHttpHandler handler) =>
        handler.Requests.Count(_ => _.StartsWith($"POST {graphUrl}", StringComparison.Ordinal) &&
                                    _.Contains("repository(", StringComparison.Ordinal));

    [Test]
    public async Task AWatchingPollBringsThePullRequests()
    {
        var (host, secrets) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), Handler(), null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        var state = host.State;
        await Assert.That(state.PullRequests.Single().Url).IsEqualTo("https://github.com/VerifyTests/Verify/pull/1412");
        await Assert.That(state.PullRequestPolls[Fixtures.GitHub.Id].Error).IsNull();
    }

    [Test]
    public async Task NotWatchingAsksNothing()
    {
        var (host, secrets) = Setup(watching: false);
        var handler = Handler();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        await Assert.That(Searches(handler)).IsEqualTo(0);
        await Assert.That(host.State.PullRequests).IsEmpty();
    }

    /// <summary>
    /// The builds were fine, so the connection stays Ok, and only the pull requests say they failed.
    /// </summary>
    [Test]
    public async Task AFailedPullRequestPollLeavesTheBuildsHealthy()
    {
        var (host, secrets) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), Handler("upstream gone", HttpStatusCode.BadGateway), null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Builds).IsNotEmpty();
        await Assert.That(host.State.PullRequestPolls[Fixtures.GitHub.Id].Error).Contains("502");
    }

    /// <summary>
    /// A secondary limit on the search pauses the pull requests alone. Thrown up to the cycle, it
    /// would have paused every build of the connection, which were fine.
    /// </summary>
    [Test]
    public async Task ARateLimitedSearchDoesNotPauseTheConnection()
    {
        var (host, secrets) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), Handler("""{"message":"You have exceeded a secondary rate limit."}""", HttpStatusCode.Forbidden), null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.PullRequestPolls[Fixtures.GitHub.Id].Error).IsNotNull();
    }

    /// <summary>
    /// A scheduled cycle soon after asks again only once the floor has passed, while a refresh asks
    /// at once.
    /// </summary>
    [Test]
    public async Task PullRequestsWaitForTheirFloorButNotForARefresh()
    {
        var (host, secrets) = Setup();
        var handler = Handler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => now);

        await poller.PollDue(Cancel.None);
        await Assert.That(Searches(handler)).IsEqualTo(1);

        now += TimeSpan.FromSeconds(10);
        await poller.PollDue(Cancel.None);
        await Assert.That(Searches(handler)).IsEqualTo(1);

        now += ConnectionPoller.PullRequestFloor;
        await poller.PollDue(Cancel.None);
        await Assert.That(Searches(handler)).IsEqualTo(2);

        await poller.PollOnce(Cancel.None);
        await Assert.That(Searches(handler)).IsEqualTo(3);
    }

    /// <summary>
    /// Others' in the repositories watched are asked for with the first poll, then only once their
    /// slower interval has passed, while a refresh asks at once.
    /// </summary>
    [Test]
    public async Task OthersWaitForTheirIntervalButNotForARefresh()
    {
        var (host, secrets) = Setup();
        var handler = Handler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => now);

        await poller.PollDue(Cancel.None);
        await Assert.That(OthersQueries(handler)).IsEqualTo(1);
        await Assert.That(handler.Requests.Single(_ => _.Contains("repository(", StringComparison.Ordinal)))
            .Contains("""repository(owner:\u0022VerifyTests\u0022,name:\u0022DiffEngine\u0022)""");

        now += ConnectionPoller.PullRequestFloor;
        await poller.PollDue(Cancel.None);
        await Assert.That(Searches(handler)).IsEqualTo(2);
        await Assert.That(OthersQueries(handler)).IsEqualTo(1);

        await poller.PollOnce(Cancel.None);
        await Assert.That(OthersQueries(handler)).IsEqualTo(2);
    }

    /// <summary>
    /// A repository known only through a pull request of the user's shows that pull request's runs,
    /// and is not asked for others'. One of the user's own is, though they have one open there too.
    /// </summary>
    [Test]
    public async Task OthersAreNotAskedOfARepositoryOnlyContributedTo()
    {
        var (host, secrets) = Setup();
        var handler = Handler()
            .Get(
                "https://api.github.com/search/issues?q=is:pr+is:open+author:@me+archived:false&per_page=100",
                """
                {"total_count":2,"items":[
                  {"number":42,"repository_url":"https://api.github.com/repos/VerifyTests/DiffEngine"},
                  {"number":12,"repository_url":"https://api.github.com/repos/dotnet/sdk"}
                ]}
                """)
            .Get(
                "https://api.github.com/repos/dotnet/sdk/pulls/12",
                """{"number":12,"state":"open","head":{"ref":"fix","sha":"sha702","repo":{"full_name":"SimonCropp/sdk","html_url":"https://github.com/SimonCropp/sdk"}}}""")
            .Get(
                "https://api.github.com/repos/dotnet/sdk/actions/workflows?per_page=100",
                """{"workflows":[{"id":30,"name":"Tests","path":".github/workflows/tests.yml","state":"active"}]}""")
            .Get(
                "https://api.github.com/repos/dotnet/sdk/actions/runs?branch=fix&event=pull_request&per_page=5",
                """
                {"workflow_runs":[
                  {"id":702,"workflow_id":30,"run_number":87,"status":"completed","conclusion":"failure","head_branch":"fix","head_sha":"sha702","html_url":"https://github.com/dotnet/sdk/actions/runs/702","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","head_repository":{"full_name":"SimonCropp/sdk","html_url":"https://github.com/SimonCropp/sdk"},"pull_requests":[]}
                ]}
                """);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        await Assert.That(host.State.Builds.Select(_ => _.RepoName)).IsEquivalentTo(["VerifyTests/DiffEngine", "dotnet/sdk"]);
        var asked = handler.Requests.Single(_ => _.Contains("repository(", StringComparison.Ordinal));
        await Assert.That(asked).Contains("""repository(owner:\u0022VerifyTests\u0022,name:\u0022DiffEngine\u0022)""");
        await Assert.That(asked).DoesNotContain("dotnet");
    }

    /// <summary>
    /// With the option off, no repository is asked of.
    /// </summary>
    [Test]
    public async Task OthersOffAsksForNone()
    {
        var (host, secrets) = Setup();
        host.Mutate(_ => _ with
        {
            Settings = _.Settings with
            {
                ShowOtherPullRequests = false
            }
        });
        var handler = Handler();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        await poller.PollDue(Cancel.None);
        await Assert.That(Searches(handler)).IsEqualTo(1);
        await Assert.That(OthersQueries(handler)).IsEqualTo(0);
    }
}
