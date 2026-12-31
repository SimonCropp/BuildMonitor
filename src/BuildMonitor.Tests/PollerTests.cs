public class PollerTests
{
    const string runsUrl = "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5";

    static FakeHttpHandler GitHubHandler() =>
        new FakeHttpHandler()
            .Get("https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                """[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"}]""")
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows?per_page=100",
                """{"total_count":1,"workflows":[{"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"}]}""")
            .Map("GET", runsUrl,
                """
                {"total_count":2,"workflow_runs":[
                  {"id":500,"workflow_id":10,"run_number":2,"status":"in_progress","head_branch":"main","html_url":"https://github.com/x/500","created_at":"2026-01-01T11:56:00Z","updated_at":"2026-01-01T11:57:00Z","run_started_at":"2026-01-01T11:57:00Z","pull_requests":[]},
                  {"id":499,"workflow_id":10,"run_number":1,"status":"completed","conclusion":"success","head_branch":"main","html_url":"https://github.com/x/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:00Z","pull_requests":[]}
                ]}
                """,
                HttpStatusCode.OK,
                ("ETag", "\"runs\""));

    static (SessionHost Host, MemorySecretStore Secrets, DurationHistory History) Setup(bool withToken = true)
    {
        var settings = new Settings
        {
            Connections = [Fixtures.GitHub],
            // The builds' requests alone, which these tests count and order: the pull request search
            // a GitHub connection also makes is PullRequestPollerTests', and what it asks of code
            // scanning CodeAlertPollerTests'.
            ShowPullRequests = false,
            ShowCodeAlerts = false
        };
        var host = new SessionHost(SessionState.Start(settings));
        var secrets = new MemorySecretStore();
        if (withToken)
        {
            secrets.Write(SecretKeys.Token(Fixtures.GitHub.Id), "token");
        }

        return (host, secrets, new());
    }

    [Test]
    public async Task ASuccessfulPollAppliesBuildsAndRecordsDurations()
    {
        var (host, secrets, history) = Setup();
        // The runs are from the day of Fixtures.Now, so the clock is too, or they fall outside the history.
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, GitHubHandler(), null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        var state = host.State;
        await Assert.That(state.Builds.Length).IsEqualTo(2);
        await Assert.That(state.Connection(Fixtures.GitHub.Id)!.Health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(state.Medians["gh/VerifyTests/DiffEngine/10"]).IsEqualTo(TimeSpan.FromMinutes(5));
    }

    [Test]
    public async Task ADurationIsRecordedOnce()
    {
        var (host, secrets, history) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, GitHubHandler(), null);
        await poller.PollOnce(Cancel.None);
        await poller.PollOnce(Cancel.None);
        history.Record("gh/VerifyTests/DiffEngine/10", TimeSpan.FromMinutes(1));
        // One recorded run plus the manual one: median of 5 and 1 is 3, not something skewed by a
        // second recording of the same run.
        await Assert.That(history.Median("gh/VerifyTests/DiffEngine/10")).IsEqualTo(TimeSpan.FromMinutes(3));
    }

    [Test]
    public async Task ADurationIsRecordedOnceAcrossARestart()
    {
        var (host, secrets, history) = Setup();
        await new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, GitHubHandler(), null, () => Fixtures.Now).PollOnce(Cancel.None);
        using var path = new TempFile();
        history.Save(path);

        // The app started again: its history read back, and a poller that has recorded nothing.
        var restarted = DurationHistory.Load(path);
        await new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, restarted, GitHubHandler(), null, () => Fixtures.Now).PollOnce(Cancel.None);
        restarted.Record("gh/VerifyTests/DiffEngine/10", TimeSpan.FromMinutes(1));

        // The median of 5 and 1. Recorded again on each start, the run counted twice, and its 5 won.
        await Assert.That(restarted.Median("gh/VerifyTests/DiffEngine/10")).IsEqualTo(TimeSpan.FromMinutes(3));
    }

    const string successesUrl = "https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows/10/runs?status=success&per_page=10";

    static FakeHttpHandler RunningWithoutAPass() =>
        GitHubHandler()
            .Map("GET", runsUrl,
                """
                {"workflow_runs":[
                  {"id":500,"workflow_id":10,"run_number":3,"status":"in_progress","head_branch":"main","html_url":"https://github.com/x/500","created_at":"2026-01-01T11:56:00Z","updated_at":"2026-01-01T11:57:00Z","run_started_at":"2026-01-01T11:57:00Z","pull_requests":[]},
                  {"id":499,"workflow_id":10,"run_number":2,"status":"completed","conclusion":"failure","head_branch":"main","html_url":"https://github.com/x/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:00Z","pull_requests":[]}
                ]}
                """)
            .Get(successesUrl,
                """
                {"workflow_runs":[
                  {"id":400,"workflow_id":10,"run_number":1,"status":"completed","conclusion":"success","head_branch":"feature","html_url":"https://github.com/x/400","created_at":"2025-12-01T11:00:00Z","updated_at":"2025-12-01T11:07:00Z","run_started_at":"2025-12-01T11:00:00Z","pull_requests":[]}
                ]}
                """);

    /// <summary>
    /// A running pipeline whose runs on the page have not passed is asked for its passes, so its
    /// bar has a duration to fill against.
    /// </summary>
    [Test]
    public async Task ARunningPipelineWithNoHistoryIsSeededFromItsPasses()
    {
        var (host, secrets, history) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, RunningWithoutAPass(), null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        await Assert.That(host.State.Medians["gh/VerifyTests/DiffEngine/10"]).IsEqualTo(TimeSpan.FromMinutes(7));
    }

    [Test]
    public async Task APipelineIsSeededOnce()
    {
        var (host, secrets, history) = Setup();
        var handler = RunningWithoutAPass()
            .Get(successesUrl, """{"workflow_runs":[]}""");
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);
        await poller.PollOnce(Cancel.None);

        await Assert.That(handler.Requests.Count(_ => _.StartsWith($"GET {successesUrl}"))).IsEqualTo(1);
    }

    [Test]
    public async Task ALaterPollRevalidatesWithTheETag()
    {
        var (host, secrets, history) = Setup();
        var handler = GitHubHandler();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => Fixtures.Now);
        await poller.PollOnce(Cancel.None);

        // An unchanged repository answers an empty 304; the rows come from the body the first poll kept.
        handler.Map("GET", runsUrl, "", HttpStatusCode.NotModified);
        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(handler.Requests[^1]).IsEqualTo($"GET {runsUrl}\n  If-None-Match: \"runs\"");
        await Assert.That(host.State.Builds.Length).IsEqualTo(2);
    }

    /// <summary>
    /// A cycle whose answers were all 304s brings the builds already held. Applying them anyway
    /// built the screen again every few seconds for a connection of many quiet repositories.
    /// </summary>
    [Test]
    public async Task AnUnchangedFetchLeavesAHiddenWindowsStateAlone()
    {
        var (host, secrets, history) = Setup();
        host.Mutate(MonitorSession.Hide);
        var handler = GitHubHandler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Map("GET", runsUrl, "", HttpStatusCode.NotModified);
        var before = host.State;
        handler.Requests.Clear();

        now = now.AddMinutes(1);
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, runsUrl)).IsEqualTo(1);
        await Assert.That(ReferenceEquals(host.State, before)).IsTrue();
    }

    [Test]
    public async Task AnUnchangedFetchOnlyMovesWhenAShownWindowWasPolled()
    {
        var (host, secrets, history) = Setup();
        var handler = GitHubHandler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Map("GET", runsUrl, "", HttpStatusCode.NotModified);
        var before = host.State;
        handler.Requests.Clear();

        now = now.AddMinutes(1);
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, runsUrl)).IsEqualTo(1);
        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.LastPolled).IsEqualTo(now);
        await Assert.That(host.State.Builds == before.Builds).IsTrue();
    }

    [Test]
    public async Task NoTokenNeedsAuth()
    {
        var (host, secrets, history) = Setup(withToken: false);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, GitHubHandler(), null);
        var health = await poller.PollOnce(Cancel.None);
        await Assert.That(health).IsEqualTo(ConnectionHealth.NeedsAuth);
        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Error).IsEqualTo("No credential stored");
    }

    [Test]
    public async Task ARefusedTokenNeedsAuth()
    {
        var (host, secrets, history) = Setup();
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user/repos", """{"message":"Bad credentials"}""", HttpStatusCode.Unauthorized);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null);
        var health = await poller.PollOnce(Cancel.None);
        await Assert.That(health).IsEqualTo(ConnectionHealth.NeedsAuth);
    }

    [Test]
    public async Task ARateLimitIsRememberedWithItsRetryTime()
    {
        var (host, secrets, history) = Setup();
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user/repos", "{}", HttpStatusCode.TooManyRequests, ("Retry-After", "600"));
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null);
        var health = await poller.PollOnce(Cancel.None);
        await Assert.That(health).IsEqualTo(ConnectionHealth.RateLimited);
        var connection = host.State.Connection(Fixtures.GitHub.Id)!;
        await Assert.That(connection.RetryAfter).IsNotNull();
        await Assert.That(connection.RetryAfter!.Value - DateTimeOffset.UtcNow).IsGreaterThan(TimeSpan.FromMinutes(9));
    }

    [Test]
    [Arguments(1, 60)]
    [Arguments(2, 120)]
    [Arguments(3, 240)]
    public async Task ARateLimitWithoutATimeBacksOffFromAMinute(int times, int seconds)
    {
        var (host, secrets, history) = Setup();
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user/repos", "{}", HttpStatusCode.TooManyRequests);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => Fixtures.Now);
        for (var attempt = 0; attempt < times; attempt++)
        {
            await poller.PollOnce(Cancel.None);
        }

        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.RetryAfter).IsEqualTo(Fixtures.Now.AddSeconds(seconds));
    }

    [Test]
    public async Task AnyOtherFailureIsAnError()
    {
        var (host, secrets, history) = Setup();
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user/repos", "boom", HttpStatusCode.InternalServerError);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null);
        var health = await poller.PollOnce(Cancel.None);
        await Assert.That(health).IsEqualTo(ConnectionHealth.Error);
        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Error).Contains("500");
    }

    [Test]
    public async Task ASecretStoreThatCannotBeReadFailsTheCycle()
    {
        var (host, _, history) = Setup();
        var secrets = new WatchedSecrets(new InvalidOperationException("The keychain is locked"));
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, GitHubHandler(), null);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Error);
        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Error).IsEqualTo("The keychain is locked");
    }

    /// <summary>
    /// The refresh ran inside the catch for the refusal, whose sibling handlers never see what its
    /// block throws, so a token endpoint that did not answer ended the connection's loop.
    /// </summary>
    [Test]
    public async Task ARefreshThatTimesOutFailsTheCycle()
    {
        var (host, secrets) = SignedIn();
        var handler = new Intercepting(
            GitHubHandler(),
            _ =>
            {
                if (_.RequestUri!.Host == "github.com")
                {
                    throw new TaskCanceledException();
                }

                return Refuse(_, "token");
            });
        var poller = new ConnectionPoller(refreshable.Id, host, secrets, new(), handler, new(secrets, handler));

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Error);
    }

    [Test]
    public async Task ARateLimitAfterARefreshIsRateLimited()
    {
        var (host, secrets) = SignedIn();
        var fake = new FakeHttpHandler()
            .Map("POST", tokenUrl, """{"access_token":"fresh"}""")
            .Map("GET", "https://api.github.com/user/repos", "{}", HttpStatusCode.TooManyRequests, ("Retry-After", "600"));
        var handler = new Intercepting(fake, _ => Refuse(_, "token"));
        var poller = new ConnectionPoller(refreshable.Id, host, secrets, new(), handler, new(secrets, handler));

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.RateLimited);
        await Assert.That(secrets.Read(SecretKeys.Token(refreshable.Id))).IsEqualTo("fresh");
    }

    /// <summary>
    /// A cycle with no credential left the refresh asked for, so the loop ran the next at once,
    /// and the next, reading the secret store without pause until the app ended.
    /// </summary>
    [Test]
    public async Task ARefreshWithoutACredentialWaitsForAWake()
    {
        var (host, _, history) = Setup(withToken: false);
        var secrets = new WatchedSecrets();
        await using var poller = new Poller(host, secrets, history, GitHubHandler());
        poller.Start();
        await WaitFor(() => host.State.Connection(Fixtures.GitHub.Id)!.Health == ConnectionHealth.NeedsAuth);

        poller.Refresh(Fixtures.GitHub.Id);
        await WaitFor(() => secrets.Reads >= 2);
        await Task.Delay(300);

        // One when the loop started and one for the refresh.
        await Assert.That(secrets.Reads).IsEqualTo(2);
    }

    [Test]
    public async Task ARetryRefusedForAnExpiredSignInRefreshesItAndRetries()
    {
        var (host, secrets) = SignedIn();
        var fake = GitHubHandler()
            .Map("POST", tokenUrl, """{"access_token":"fresh"}""")
            .Map("POST", rerun, "", HttpStatusCode.Created);
        var handler = new Intercepting(fake, _ => Refuse(_, "expired"));
        await new ConnectionPoller(refreshable.Id, host, secrets, new(), handler, null, () => Fixtures.Now).PollOnce(Cancel.None);
        var passed = host.State.Builds.Single(_ => _.RunNumber == "1");
        // Expired since that poll.
        secrets.Write(SecretKeys.Token(refreshable.Id), "expired");
        await using var poller = new Poller(host, secrets, new(), handler, new(secrets, handler));

        await poller.Retry(passed, Cancel.None);

        await Assert.That(secrets.Read(SecretKeys.Token(refreshable.Id))).IsEqualTo("fresh");
        await Assert.That(fake.Requests.Count(_ => _ == $"POST {rerun}")).IsEqualTo(1);
    }

    [Test]
    public async Task ExcludedPipelinesAreNotFetched()
    {
        var (host, secrets, history) = Setup();
        host.Mutate(_ => MonitorSession.ApplySettings(
            _,
            _.Settings with
            {
                Filters = [new(FilterKind.Exact, FilterTarget.Pipeline, "Test")]
            }));
        var handler = GitHubHandler();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null);
        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests.Any(_ => _.Contains("actions/runs"))).IsFalse();
        await Assert.That(host.State.Builds).IsEmpty();
    }

    [Test]
    public async Task TheLoopPollsAtStartAndOnRefresh()
    {
        var (host, secrets, history) = Setup();
        var handler = GitHubHandler();
        await using var poller = new Poller(host, secrets, history, handler);
        poller.Start();
        await WaitFor(() => host.State.Connection(Fixtures.GitHub.Id)!.LastPolled is not null);
        var runs = handler.Requests.Count(_ => _.Contains("actions/runs"));

        poller.Refresh(Fixtures.GitHub.Id);
        await WaitFor(() => handler.Requests.Count(_ => _.Contains("actions/runs")) > runs);
    }

    [Test]
    public async Task SyncStopsRemovedConnections()
    {
        var (host, secrets, history) = Setup();
        await using var poller = new Poller(host, secrets, history, GitHubHandler());
        poller.Start();
        await WaitFor(() => host.State.Connection(Fixtures.GitHub.Id)!.LastPolled is not null);
        poller.Sync(new());
        // Disposal waits for the loops; a stopped loop returns at once.
    }

    [Test]
    [Arguments(1, 30)]
    [Arguments(2, 60)]
    [Arguments(3, 120)]
    [Arguments(20, 600)]
    public async Task BackoffDoublesToTenMinutes(int failures, int seconds) =>
        await Assert.That(Backoff.Next(TimeSpan.FromSeconds(30), failures)).IsEqualTo(TimeSpan.FromSeconds(seconds));

    const string busyRuns = "https://api.github.com/repos/VerifyTests/Busy/actions/runs?per_page=5";
    const string quietRuns = "https://api.github.com/repos/VerifyTests/Quiet/actions/runs?per_page=5";

    // Busy has a run a minute in with no estimate, so it is finishing and due every ten seconds.
    // Quiet last built a day before, so it waits the five minute idle cap.
    static FakeHttpHandler TwoRepositories() =>
        new FakeHttpHandler()
            .Get("https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                """
                [
                  {"full_name":"VerifyTests/Busy","html_url":"https://github.com/VerifyTests/Busy","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"},
                  {"full_name":"VerifyTests/Quiet","html_url":"https://github.com/VerifyTests/Quiet","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"}
                ]
                """)
            .Get("https://api.github.com/repos/VerifyTests/Busy/actions/workflows?per_page=100",
                """{"total_count":1,"workflows":[{"id":1,"name":"Busy","path":".github/workflows/busy.yml","state":"active"}]}""")
            .Get("https://api.github.com/repos/VerifyTests/Quiet/actions/workflows?per_page=100",
                """{"total_count":1,"workflows":[{"id":2,"name":"Quiet","path":".github/workflows/quiet.yml","state":"active"}]}""")
            .Get(busyRuns,
                """{"total_count":1,"workflow_runs":[{"id":10,"workflow_id":1,"run_number":5,"status":"in_progress","head_branch":"main","html_url":"https://github.com/x/10","created_at":"2026-01-01T11:59:00Z","updated_at":"2026-01-01T11:59:30Z","run_started_at":"2026-01-01T11:59:00Z","pull_requests":[]}]}""")
            .Get(quietRuns,
                """{"total_count":1,"workflow_runs":[{"id":20,"workflow_id":2,"run_number":3,"status":"completed","conclusion":"success","head_branch":"main","html_url":"https://github.com/x/20","created_at":"2025-12-31T12:00:00Z","updated_at":"2025-12-31T12:05:00Z","run_started_at":"2025-12-31T12:00:00Z","pull_requests":[]}]}""");

    static int Fetches(FakeHttpHandler handler, string url) =>
        handler.Requests.Count(_ => _.StartsWith($"GET {url}", StringComparison.Ordinal));

    [Test]
    public async Task OnlyDueRepositoriesAreFetched()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        await Assert.That(poller.WakeAt!.Value - now).IsBetween(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(12));
        handler.Requests.Clear();

        now = now.AddSeconds(40);
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, busyRuns)).IsEqualTo(1);
        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(0);
    }

    [Test]
    public async Task AFailingRepositoryDoesNotHideTheOthers()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories().Map("GET", quietRuns, "boom", HttpStatusCode.InternalServerError);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Error);
        await Assert.That(host.State.Builds.Select(_ => _.RunNumber)).IsEquivalentTo(["5"]);
        var connection = host.State.Connection(Fixtures.GitHub.Id)!;
        await Assert.That(connection.Error).StartsWith("1 of 2 failed: 500");
        await Assert.That(connection.Partial).IsTrue();
    }

    /// <summary>
    /// Every group failing is the whole connection failing, which the tray ranks above a failing build.
    /// </summary>
    [Test]
    public async Task EveryRepositoryFailingIsNotPartial()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories()
            .Map("GET", busyRuns, "boom", HttpStatusCode.InternalServerError)
            .Map("GET", quietRuns, "boom", HttpStatusCode.InternalServerError);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Error);
        var connection = host.State.Connection(Fixtures.GitHub.Id)!;
        await Assert.That(connection.Error).StartsWith("2 of 2 failed: 500");
        await Assert.That(connection.Partial).IsFalse();
    }

    [Test]
    public async Task AFailingRepositoryBacksOffAlone()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories().Map("GET", quietRuns, "boom", HttpStatusCode.InternalServerError);
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);

        // First failure: retried after about thirty seconds, alongside the busy repository.
        now = now.AddSeconds(40);
        handler.Requests.Clear();
        await poller.PollDue(Cancel.None);
        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(1);

        // Second failure: about a minute, while the busy repository keeps its ten seconds.
        now = now.AddSeconds(20);
        handler.Requests.Clear();
        await poller.PollDue(Cancel.None);
        await Assert.That(Fetches(handler, busyRuns)).IsEqualTo(1);
        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(0);
    }

    [Test]
    public async Task ANudgeFetchesOnlyThatRepository()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();

        now = now.AddSeconds(3);
        poller.Nudge("VerifyTests/Quiet/2");
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(1);
        await Assert.That(Fetches(handler, busyRuns)).IsEqualTo(0);
    }

    [Test]
    public async Task ARefreshFetchesEveryRepository()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();

        now = now.AddSeconds(3);
        poller.Refresh();
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(1);
        await Assert.That(Fetches(handler, busyRuns)).IsEqualTo(1);
    }

    [Test]
    public async Task NothingIsRequestedDuringARateLimitPauseEvenOnRefresh()
    {
        var (host, secrets, history) = Setup();
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user/repos", "{}", HttpStatusCode.TooManyRequests, ("Retry-After", "600"));
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();

        now = now.AddSeconds(30);
        poller.Refresh();
        var health = await poller.PollDue(Cancel.None);

        await Assert.That(handler.Requests).IsEmpty();
        await Assert.That(health).IsEqualTo(ConnectionHealth.RateLimited);
    }

    [Test]
    public async Task NothingIsRequestedWhileAContextMenuIsOpen()
    {
        var (host, secrets, history) = Setup();
        var handler = GitHubHandler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();
        host.Mutate(_ => MonitorSession.OpenMenu(_, 0));

        now = now.AddSeconds(3);
        poller.Refresh();
        await poller.PollDue(Cancel.None);

        await Assert.That(handler.Requests).IsEmpty();

        // The refresh the menu held is still waiting, so the rows update as soon as the menu closes
        // rather than after the schedule's next due group.
        host.Mutate(MonitorSession.CloseMenu);
        await poller.PollDue(Cancel.None);

        await Assert.That(handler.Requests).IsNotEmpty();
    }

    [Test]
    public async Task NothingIsRequestedWhileThePointerIsOnARowsButton()
    {
        var (host, secrets, history) = Setup();
        var handler = GitHubHandler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();
        host.Mutate(_ => MonitorSession.Hover(_, 0, ChipKind.Retry));

        now = now.AddSeconds(3);
        poller.Refresh();
        await poller.PollDue(Cancel.None);

        await Assert.That(handler.Requests).IsEmpty();

        // The click the hold was for: a retry wants the poll it nudges, so the rows are let go at
        // once rather than waiting for the pointer to move off the chip.
        host.Mutate(MonitorSession.HoverClicked);
        await poller.PollDue(Cancel.None);

        await Assert.That(handler.Requests).IsNotEmpty();
    }

    [Test]
    public async Task AContextMenuLeftOpenStopsHoldingPollingOff()
    {
        var (host, secrets, history) = Setup();
        var handler = GitHubHandler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();
        host.Mutate(_ => MonitorSession.OpenMenu(_, 0));
        poller.Refresh();
        await poller.PollDue(Cancel.None);
        await Assert.That(handler.Requests).IsEmpty();

        now += ConnectionPoller.HoldLimit + TimeSpan.FromSeconds(1);
        await poller.PollDue(Cancel.None);

        await Assert.That(handler.Requests).IsNotEmpty();
    }

    [Test]
    public async Task AFilterAddedLaterStopsFetchingAtOnce()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        host.Mutate(_ => MonitorSession.ApplySettings(
            _,
            _.Settings
                with
                {
                    Filters = [new(FilterKind.Exact, FilterTarget.Pipeline, "Quiet")]
                }));
        handler.Requests.Clear();

        now = now.AddSeconds(3);
        await poller.PollOnce(Cancel.None);

        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(0);
        await Assert.That(Fetches(handler, busyRuns)).IsEqualTo(1);
    }

    const string listing = "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1";

    [Test]
    public async Task TheFirstProbeOnlyRecords()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();

        // The first cycle discovered, which counts as the probe's turn; the next comes an interval later.
        now = now.AddSeconds(31);
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, listing)).IsEqualTo(1);
        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(0);
    }

    [Test]
    public async Task APushNudgesItsRepository()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        // The first probe records what it sees.
        now = now.AddSeconds(31);
        await poller.PollDue(Cancel.None);

        handler.Get(
            listing,
            """
            [
              {"full_name":"VerifyTests/Busy","html_url":"https://github.com/VerifyTests/Busy","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"},
              {"full_name":"VerifyTests/Quiet","html_url":"https://github.com/VerifyTests/Quiet","archived":false,"disabled":false,"pushed_at":"2099-01-02T00:00:00Z"}
            ]
            """);
        handler.Requests.Clear();
        now = now.AddSeconds(31);
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, quietRuns)).IsEqualTo(1);
    }

    const string newWorkflows = "https://api.github.com/repos/VerifyTests/New/actions/workflows?per_page=100";

    [return: Json]
    static string WithNew(string pushed) =>
        $$"""
          [
            {"full_name":"VerifyTests/New","html_url":"https://github.com/VerifyTests/New","archived":false,"disabled":false,"pushed_at":"{{pushed}}"},
            {"full_name":"VerifyTests/Busy","html_url":"https://github.com/VerifyTests/Busy","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"},
            {"full_name":"VerifyTests/Quiet","html_url":"https://github.com/VerifyTests/Quiet","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"}
          ]
          """;

    [Test]
    public async Task APushToARepositoryWithoutPipelinesDiscoversAgainSoon()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories()
            .Get(listing, WithNew("2099-01-01T00:00:00Z"))
            .Get(newWorkflows, """{"total_count":0,"workflows":[]}""");
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        // The first probe records what it sees.
        now = now.AddSeconds(31);
        await poller.PollDue(Cancel.None);

        // Its first workflow is pushed, which the probe sees and the next cycle discovers, where
        // before it waited out the ten minutes.
        handler
            .Get(listing, WithNew("2099-01-02T00:00:00Z"))
            .Get(newWorkflows, """{"total_count":1,"workflows":[{"id":3,"name":"New","path":".github/workflows/new.yml","state":"active"}]}""");
        now = now.AddSeconds(31);
        await poller.PollDue(Cancel.None);
        await Assert.That(PipelineIds(host)).DoesNotContain("VerifyTests/New/3");

        handler.Requests.Clear();
        now = now.AddSeconds(1);
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, newWorkflows)).IsEqualTo(1);
        await Assert.That(PipelineIds(host)).Contains("VerifyTests/New/3");
    }

    [Test]
    public async Task AQuietRepositoryWithoutPipelinesDoesNotDiscoverAgain()
    {
        var (host, secrets, history) = Setup();
        var handler = WithScopes(
            TwoRepositories()
                .Get(listing, WithNew("2099-01-01T00:00:00Z"))
                .Get(newWorkflows, """{"total_count":0,"workflows":[]}"""),
            "read:org");
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        now = now.AddSeconds(31);
        await poller.PollDue(Cancel.None);
        now = now.AddSeconds(31);
        await poller.PollDue(Cancel.None);

        handler.Requests.Clear();
        now = now.AddSeconds(1);
        await poller.PollDue(Cancel.None);

        // Discovery asks what the token may do first.
        await Assert.That(handler.Requests).DoesNotContain($"GET {user}");
    }

    [Test]
    public async Task AnAccountWithNoPipelinesIsNotDiscoveredEveryCycle()
    {
        var (host, secrets, history) = Setup();
        var handler = WithScopes(new FakeHttpHandler().Get(listing, "[]"), "repo");
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();

        now = now.AddSeconds(3);
        await poller.PollDue(Cancel.None);

        // Discovery asks what the token may do first.
        await Assert.That(handler.Requests).DoesNotContain($"GET {user}");
    }

    [Test]
    public async Task ChangingTheConnectionsScopeDiscoversAtOnce()
    {
        var (host, secrets, history) = Setup();
        const string orgListing = "https://api.github.com/orgs/VerifyTests/repos?per_page=100&sort=pushed&type=all&page=1";
        var handler = GitHubHandler()
            .Get(orgListing, """[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"}]""");
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        host.Mutate(_ => MonitorSession.ApplySettings(
            _,
            _.Settings with
            {
                Connections =
                [
                    Fixtures.GitHub with
                    {
                        Scope = ImmutableDictionary<string, string>.Empty.Add("owner", "VerifyTests")
                    }
                ]
            }));

        now = now.AddSeconds(3);
        await poller.PollDue(Cancel.None);

        await Assert.That(Fetches(handler, orgListing)).IsEqualTo(1);
    }

    static IEnumerable<string> PipelineIds(SessionHost host) =>
        host.State.Connection(Fixtures.GitHub.Id)!.Pipelines.Select(_ => _.Id);

    [Test]
    public async Task AFailingProbeDoesNotFailTheConnection()
    {
        var (host, secrets, history) = Setup();
        var handler = TwoRepositories();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Map("GET", listing, "boom", HttpStatusCode.InternalServerError);

        now = now.AddSeconds(31);
        var health = await poller.PollDue(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Error).IsNull();
    }

    const string user = "https://api.github.com/user";

    static FakeHttpHandler WithScopes(FakeHttpHandler handler, string scopes) =>
        handler.Map("GET", user, """{"login":"simon"}""", HttpStatusCode.OK, ("X-OAuth-Scopes", scopes));

    static Build Running(SessionHost host) =>
        host.State.Builds.Single(_ => _.RunNumber == "2");

    [Test]
    public async Task ATokenThatCanOnlyWatchOffersNoRetryOrCancel()
    {
        var (host, secrets, history) = Setup();
        var handler = WithScopes(GitHubHandler(), "read:org");
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Access).IsEqualTo(BuildAccess.Watch);
        await Assert.That(Running(host).CanCancel).IsFalse();
    }

    [Test]
    public async Task AnotherTokenIsAskedAboutAtOnce()
    {
        // Pasting a token with the repo scope brings retry and cancel back without waiting for the
        // next rediscovery, or for the repository's group to come due.
        var (host, secrets, history) = Setup();
        var handler = WithScopes(GitHubHandler(), "read:org");
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);

        secrets.Write(SecretKeys.Token(Fixtures.GitHub.Id), "another");
        WithScopes(handler, "repo");
        now = now.AddSeconds(3);
        await poller.PollDue(Cancel.None);

        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Access).IsEqualTo(BuildAccess.Change);
        await Assert.That(Running(host).CanCancel).IsTrue();
    }

    [Test]
    public async Task TheSameTokenIsNotAskedAboutUntilTheNextDiscovery()
    {
        var (host, secrets, history) = Setup();
        var handler = WithScopes(GitHubHandler(), "read:org");
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);
        handler.Requests.Clear();

        now = now.AddSeconds(3);
        await poller.PollOnce(Cancel.None);

        await Assert.That(handler.Requests).DoesNotContain($"GET {user}");
    }

    [Test]
    public async Task AFailedCheckKeepsTheAnswerAboutTheSameToken()
    {
        var (host, secrets, history) = Setup();
        var handler = WithScopes(GitHubHandler(), "read:org");
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, history, handler, null, () => now);
        await poller.PollOnce(Cancel.None);

        handler.Map("GET", user, "boom", HttpStatusCode.InternalServerError);
        now += ConnectionPoller.RediscoverAfter + TimeSpan.FromSeconds(1);
        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Connection(Fixtures.GitHub.Id)!.Access).IsEqualTo(BuildAccess.Watch);
        await Assert.That(Running(host).CanCancel).IsFalse();
    }

    [Test]
    public async Task AGitLabSignInIsPolledWithABearerToken()
    {
        var connection = new Connection
        {
            Id = "gl",
            ProviderId = "gitlab",
            Name = "GitLab",
            Auth = AuthMethod.Device
        };
        var host = new SessionHost(
            SessionState.Start(
                new()
                {
                    Connections = [connection]
                }));
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(connection.Id), "signed-in");
        var handler = new FakeHttpHandler()
            .Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""")
            .Get("https://gitlab.com/oauth/token/info", """{"scope":["read_api"]}""")
            .Get("https://gitlab.com/api/v4/projects?membership=true&min_access_level=20&simple=true&archived=false&order_by=last_activity_at&per_page=100", "[]");
        var poller = new ConnectionPoller(connection.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Connection(connection.Id)!.Access).IsEqualTo(BuildAccess.Watch);
        await Assert.That(handler.RequestHeaders.Select(_ => _.Authorization?.ToString() ?? "none").Distinct()).IsEquivalentTo(["Bearer signed-in"]);
    }

    static readonly Connection appVeyor = new()
    {
        Id = "av",
        ProviderId = "appveyor",
        Name = "AppVeyor",
        Auth = AuthMethod.Token
    };

    const string markingsPullRequest = "https://api.github.com/repos/pmcau/AustralianProtectiveMarkings/pulls/205";

    /// <summary>
    /// A GitHub connection beside an AppVeyor one whose project on GitHub has a Dependabot pull
    /// request failing, and main built since.
    /// </summary>
    static (SessionHost Host, MemorySecretStore Secrets) WithAppVeyorPullRequest()
    {
        var settings = new Settings
        {
            Connections = [Fixtures.GitHub, appVeyor]
        };
        var state = SessionState.Start(settings);
        const string branch = "dependabot/nuget/src/DiffEngine-20.4.0";
        var builds = ImmutableArray.Create(
            Fixtures.Build(appVeyor.Id, "pmcau/markings", "markings", "pmcau/AustralianProtectiveMarkings", branch, "40", BuildStatus.Failed, started: Fixtures.Now - TimeSpan.FromHours(3), finished: Fixtures.Now - TimeSpan.FromHours(2), pullRequest: "205"),
            Fixtures.Build(appVeyor.Id, "pmcau/markings", "markings", "pmcau/AustralianProtectiveMarkings", "main", "41", BuildStatus.Succeeded, started: Fixtures.Now - TimeSpan.FromHours(1), finished: Fixtures.Now - TimeSpan.FromMinutes(50)));
        state = MonitorSession.ApplyPoll(state, appVeyor.Id, [], [..builds.Select(_ => _ with { DefaultBranch = "main" })], Fixtures.Now);
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(Fixtures.GitHub.Id), "token");
        return (new(state), secrets);
    }

    static bool Shows(SessionHost host, string branch) =>
        RowProjection.Builds(host.State).Any(_ => _.Branch?.EndsWith(branch, StringComparison.Ordinal) == true);

    /// <summary>
    /// GitHub is asked about a pull request another service built, on the GitHub connection's own
    /// credential, and a merged one leaves the rows.
    /// </summary>
    [Test]
    public async Task AGitHubConnectionFoldsAnotherServicesMergedPullRequest()
    {
        var (host, secrets) = WithAppVeyorPullRequest();
        // Main has built since it failed, so it is held back while GitHub is asked.
        await Assert.That(Shows(host, "DiffEngine-20.4.0")).IsFalse();
        var handler = GitHubHandler()
            .Get(markingsPullRequest, """{"number":205,"state":"closed","merged_at":"2026-01-01T10:00:00Z"}""");
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        await Assert.That(Shows(host, "DiffEngine-20.4.0")).IsFalse();
        await Assert.That(host.State.Verdicts.Values.Single().Fate).IsEqualTo(BranchFate.Merged);

        // Merged is final for that run, so the next cycle asks nothing.
        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {markingsPullRequest}")).IsEqualTo(1);
    }

    /// <summary>
    /// A failed release leaves the rows once GitHub says that it, and then what passed since, are
    /// tags, without its row coming back between the two answers.
    /// </summary>
    [Test]
    public async Task AFailedTagGoesOnceANewerOneIsFoundToHavePassed()
    {
        var (host, secrets) = WithAppVeyorPullRequest();
        host.Mutate(_ => MonitorSession.ApplyPoll(_, appVeyor.Id, [], [.. Fixtures.Releases().Select(build => build with { ConnectionId = appVeyor.Id })], Fixtures.Now));
        const string tags = "https://api.github.com/repos/SimonCropp/Lode/git/matching-refs/tags";
        var handler = GitHubHandler()
            .Get($"{tags}/1.7.5", """[{"ref":"refs/tags/1.7.5"}]""")
            .Get($"{tags}/1.7.6", """[{"ref":"refs/tags/1.7.6"}]""");
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests).Contains($"GET {tags}/1.7.5");
        await Assert.That(handler.Requests).DoesNotContain($"GET {tags}/1.7.6");
        await Assert.That(Shows(host, "1.7.5")).IsFalse();

        await poller.PollOnce(Cancel.None);
        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {tags}/1.7.6")).IsEqualTo(1);
        await Assert.That(host.State.Verdicts.Values.Select(_ => _.Fate)).IsEquivalentTo([BranchFate.Tag, BranchFate.Tag]);
        await Assert.That(Shows(host, "1.7.5")).IsFalse();
    }

    /// <summary>
    /// A token refused the pull request, as a fine grained one without Pull requests read is, cannot
    /// say, which is neither a merge nor a credential gone bad: the connection stays healthy, the
    /// question waits an hour, and the branch folds because main has built since.
    /// </summary>
    [Test]
    public async Task ARefusedQuestionCannotSay()
    {
        var (host, secrets) = WithAppVeyorPullRequest();
        var now = Fixtures.Now;
        var handler = GitHubHandler()
            .Map("GET", markingsPullRequest, """{"message":"Resource not accessible by personal access token"}""", HttpStatusCode.Forbidden);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Verdicts.Values.Single().Fate).IsEqualTo(BranchFate.Unknown);
        await Assert.That(Shows(host, "DiffEngine-20.4.0")).IsFalse();

        now += TimeSpan.FromMinutes(30);
        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {markingsPullRequest}")).IsEqualTo(1);

        now += TimeSpan.FromMinutes(31);
        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {markingsPullRequest}")).IsEqualTo(2);
    }

    /// <summary>
    /// A question that fails otherwise leaves the branch as it was, still held back as main has built
    /// since, and the connection healthy, and backs the questions off rather than asking again every
    /// cycle.
    /// </summary>
    [Test]
    public async Task AFailedQuestionLeavesTheBranchAndTheConnection()
    {
        var (host, secrets) = WithAppVeyorPullRequest();
        var now = Fixtures.Now;
        var handler = GitHubHandler()
            .Map("GET", markingsPullRequest, "boom", HttpStatusCode.InternalServerError);
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Verdicts).IsEmpty();
        await Assert.That(Shows(host, "DiffEngine-20.4.0")).IsFalse();

        now += TimeSpan.FromSeconds(30);
        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {markingsPullRequest}")).IsEqualTo(1);
    }

    static readonly Connection refreshable = Fixtures.GitHub with
    {
        ClientId = "app",
        Auth = AuthMethod.Browser
    };

    const string tokenUrl = "https://github.com/login/oauth/access_token";
    const string rerun = "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/499/rerun";

    /// <summary>
    /// A connection signed in through the browser, whose token can be refreshed.
    /// </summary>
    static (SessionHost Host, MemorySecretStore Secrets) SignedIn()
    {
        var host = new SessionHost(SessionState.Start(new()
        {
            Connections = [refreshable],
            ShowPullRequests = false,
            ShowCodeAlerts = false
        }));
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(refreshable.Id), "token");
        secrets.Write(SecretKeys.Refresh(refreshable.Id), "refresh");
        return (host, secrets);
    }

    /// <summary>
    /// GitHub refusing <paramref name="token"/>, as it does one that has expired.
    /// </summary>
    static HttpResponseMessage? Refuse(HttpRequestMessage request, string token)
    {
        if (request.RequestUri!.Host != "api.github.com" ||
            request.Headers.Authorization?.Parameter != token)
        {
            return null;
        }

        return new(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("""{"message":"Bad credentials"}""")
        };
    }

    /// <summary>
    /// Answers what <paramref name="answer"/> answers and passes the rest on, so a test can refuse
    /// one token, or have a request fail outright, over canned responses.
    /// </summary>
    sealed class Intercepting(HttpMessageHandler inner, Func<HttpRequestMessage, HttpResponseMessage?> answer) :
        DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancel)
        {
            if (answer(request) is not { } response)
            {
                return base.SendAsync(request, cancel);
            }

            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }

    /// <summary>
    /// A store with no credential, or one that cannot be read at all, as a locked keychain, that
    /// counts how often it is asked.
    /// </summary>
    sealed class WatchedSecrets(Exception? failure = null) : ISecretStore
    {
        int reads;

        public int Reads => Volatile.Read(ref reads);

        public string? Read(string key)
        {
            Interlocked.Increment(ref reads);
            if (failure is not null)
            {
                throw failure;
            }

            return null;
        }

        public void Write(string key, string value)
        {
        }

        public void Delete(string key)
        {
        }
    }

    static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException();
            }

            await Task.Delay(20);
        }
    }
}
