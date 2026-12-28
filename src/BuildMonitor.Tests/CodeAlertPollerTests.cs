/// <summary>
/// The code scanning step of a connection's cycle: seldom, and never the builds' problem.
/// </summary>
public class CodeAlertPollerTests
{
    const string alertsUrl = "https://api.github.com/repos/VerifyTests/DiffEngine/code-scanning/alerts?state=open&per_page=100&page=1";

    const string oneAlert =
        """
        [{"number":3,"created_at":"2025-12-28T10:00:00Z","html_url":"https://github.com/VerifyTests/DiffEngine/security/code-scanning/3","rule":{"id":"actions/missing-workflow-permissions","description":"Workflow does not contain permissions","severity":"warning","security_severity_level":"medium"},"tool":{"name":"CodeQL"},"most_recent_instance":{"location":{"path":".github/workflows/release.yml","start_line":8}}}]
        """;

    static FakeHttpHandler Handler(string alerts = oneAlert, HttpStatusCode status = HttpStatusCode.OK) =>
        new FakeHttpHandler()
            .Get("https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                """[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"}]""")
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows?per_page=100",
                """{"total_count":1,"workflows":[{"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"}]}""")
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"total_count":1,"workflow_runs":[
                  {"id":499,"workflow_id":10,"run_number":1,"status":"completed","conclusion":"success","head_branch":"main","html_url":"https://github.com/x/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:00Z","pull_requests":[]}
                ]}
                """)
            .Map("GET", alertsUrl, alerts, status);

    static (SessionHost Host, MemorySecretStore Secrets) Setup(bool watching = true)
    {
        var host = new SessionHost(SessionState.Start(new()
        {
            Connections = [Fixtures.GitHub],
            // PullRequestPollerTests covers those.
            ShowPullRequests = false,
            ShowCodeAlerts = watching
        }));
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(Fixtures.GitHub.Id), "token");
        return (host, secrets);
    }

    static int Asked(FakeHttpHandler handler) =>
        handler.Requests.Count(_ => _.StartsWith($"GET {alertsUrl}", StringComparison.Ordinal));

    [Test]
    public async Task APollBringsTheAlerts()
    {
        var (host, secrets) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), Handler(), null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        await Assert.That(host.State.CodeAlerts.Single().Url).IsEqualTo("https://github.com/VerifyTests/DiffEngine/security/code-scanning/3");
        await Assert.That(host.State.CodeAlertPolls[Fixtures.GitHub.Id].Error).IsNull();
    }

    [Test]
    public async Task TurnedOffAsksNothing()
    {
        var (host, secrets) = Setup(watching: false);
        var handler = Handler();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);

        await Assert.That(Asked(handler)).IsEqualTo(0);
        await Assert.That(host.State.CodeAlerts).IsEmpty();
    }

    /// <summary>
    /// The builds were fine, so the connection stays Ok, and only the alerts say they failed.
    /// </summary>
    [Test]
    public async Task AFailedPollLeavesTheBuildsHealthy()
    {
        var (host, secrets) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), Handler("upstream gone", HttpStatusCode.BadGateway), null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Builds).IsNotEmpty();
        await Assert.That(host.State.CodeAlertPolls[Fixtures.GitHub.Id].Error).Contains("502");
    }

    /// <summary>
    /// A repository with no scanning set up is how most are, not something that failed.
    /// </summary>
    [Test]
    public async Task ARepositoryWithNoScanningIsNoProblem()
    {
        var (host, secrets) = Setup();
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), Handler("""{"message":"no analysis found"}""", HttpStatusCode.NotFound), null, () => Fixtures.Now);

        var health = await poller.PollOnce(Cancel.None);

        await Assert.That(health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.CodeAlertPolls[Fixtures.GitHub.Id].Error).IsNull();
        await Assert.That(host.State.CodeAlerts).IsEmpty();
    }

    /// <summary>
    /// Asked with the first poll, then only once the interval has passed, however many cycles the
    /// builds have in between, while a refresh asks at once.
    /// </summary>
    [Test]
    public async Task TheyWaitForTheirIntervalButNotForARefresh()
    {
        var (host, secrets) = Setup();
        var handler = Handler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => now);

        await poller.PollDue(Cancel.None);
        await Assert.That(Asked(handler)).IsEqualTo(1);

        now += ConnectionPoller.CodeAlertInterval - TimeSpan.FromSeconds(1);
        await poller.PollDue(Cancel.None);
        await Assert.That(Asked(handler)).IsEqualTo(1);

        now += TimeSpan.FromSeconds(1);
        await poller.PollDue(Cancel.None);
        await Assert.That(Asked(handler)).IsEqualTo(2);

        await poller.PollOnce(Cancel.None);
        await Assert.That(Asked(handler)).IsEqualTo(3);
    }

    /// <summary>
    /// A failure is tried again after a minute rather than the half hour an answer lasts, or a
    /// request dropped at startup would leave the list empty until then.
    /// </summary>
    [Test]
    public async Task AFailureIsTriedAgainSooner()
    {
        var (host, secrets) = Setup();
        var handler = Handler("upstream gone", HttpStatusCode.BadGateway);
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => now);
        await poller.PollDue(Cancel.None);
        handler.Get(alertsUrl, oneAlert);

        now += TimeSpan.FromMinutes(1);
        await poller.PollDue(Cancel.None);

        await Assert.That(host.State.CodeAlerts.Length).IsEqualTo(1);
        await Assert.That(host.State.CodeAlertPolls[Fixtures.GitHub.Id].Error).IsNull();
    }

    /// <summary>
    /// Turning the option on asks on the next cycle rather than when a poll from before it was
    /// turned off would have been due.
    /// </summary>
    [Test]
    public async Task TurningThemOnAsksOnTheNextCycle()
    {
        var (host, secrets) = Setup();
        var handler = Handler();
        var now = Fixtures.Now;
        var poller = new ConnectionPoller(Fixtures.GitHub.Id, host, secrets, new(), handler, null, () => now);
        await poller.PollDue(Cancel.None);
        Watch(false);
        now += TimeSpan.FromMinutes(1);
        await poller.PollDue(Cancel.None);
        await Assert.That(host.State.CodeAlerts).IsEmpty();
        Watch(true);

        now += TimeSpan.FromMinutes(1);
        await poller.PollDue(Cancel.None);

        await Assert.That(Asked(handler)).IsEqualTo(2);
        await Assert.That(host.State.CodeAlerts.Length).IsEqualTo(1);

        void Watch(bool show) =>
            host.Mutate(_ => MonitorSession.ApplySettings(_, _.Settings with
            {
                ShowCodeAlerts = show
            }));
    }
}
