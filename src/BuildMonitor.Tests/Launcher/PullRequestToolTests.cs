/// <summary>
/// list_pull_requests against an in-process tray, and what status prints of the same list.
/// </summary>
public class PullRequestToolTests
{
    static MonitorTools Create(SessionState state, Func<Message, Response?>? answer = null)
    {
        var host = new SessionHost(state);
        var poller = new Poller(host, new MemorySecretStore(), new(), new FakeHttpHandler());
        var handler = new MessageHandler(
            host,
            poller,
            _ =>
            {
            },
            _ =>
            {
            },
            new(),
            () => Fixtures.Now);
        return new(new InProcessClient(handler, answer));
    }

    static SessionState WithPullRequests()
    {
        var sentBack = PullRequestFixtures.Make(171, PullRequestRole.Authored, "SimonCropp/BuildMonitor") with
        {
            Draft = true,
            Checks = PullRequestChecks.Failing,
            Review = PullRequestReview.ChangesRequested,
            Conflicts = true,
            Author = "SimonCropp"
        };
        var fromFork = PullRequestFixtures.Make(1412) with
        {
            Title = "Scrub inline guids",
            HeadRepository = "jdoe/Verify",
            Author = "jdoe"
        };
        var state = PullRequestFixtures.Watching();
        state = MonitorSession.ApplyLocalRepos(state, ImmutableDictionary<string, string>.Empty.Add("VerifyTests/Verify", @"C:\Code\Verify"), @"C:\Code");
        return MonitorSession.ApplyPullRequests(state, Fixtures.GitHub.Id, [sentBack, fromFork]);
    }

    [Test]
    public async Task ListsBothKinds()
    {
        var list = await Create(WithPullRequests()).ListPullRequests(null, Cancel.None);
        await Verify(list);
    }

    [Test]
    public async Task ARoleListsOnlyThatKind()
    {
        var tools = Create(WithPullRequests());
        var review = await tools.ListPullRequests("review", Cancel.None);
        var authored = await tools.ListPullRequests("Authored", Cancel.None);
        await Assert.That(review.PullRequests.Single().Number).IsEqualTo("1412");
        await Assert.That(authored.PullRequests.Single().Number).IsEqualTo("171");
    }

    [Test]
    public async Task AnUnknownRoleIsRefusedByName()
    {
        var tools = Create(WithPullRequests());
        var exception = await Assert.That(async () => await tools.ListPullRequests("mine", Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("review or authored");
    }

    /// <summary>
    /// Off, the list says so rather than reading as nothing waiting.
    /// </summary>
    [Test]
    public async Task NotWatchingSaysSo()
    {
        var list = await Create(Fixtures.WithBuilds()).ListPullRequests(null, Cancel.None);
        await Assert.That(list.Watching).IsFalse();
        await Assert.That(list.PullRequests).IsEmpty();
        await Assert.That(list.Problems).IsNull();
    }

    /// <summary>
    /// A connection that has not answered yet, and one whose last poll failed, are named, so an
    /// empty or short list is not read as everything there is. A connection whose service lists
    /// no pull requests is not.
    /// </summary>
    [Test]
    public async Task AConnectionThatCouldNotSayIsNamed()
    {
        var notPolled = await Create(PullRequestFixtures.Watching()).ListPullRequests(null, Cancel.None);
        await Assert.That(notPolled.Problems!).IsEquivalentTo(["GitHub: not polled yet"]);

        var failed = MonitorSession.PullRequestsFailed(WithPullRequests(), Fixtures.GitHub.Id, "502 Bad Gateway");
        var list = await Create(failed).ListPullRequests(null, Cancel.None);
        await Assert.That(list.Problems!).IsEquivalentTo(["GitHub: 502 Bad Gateway"]);
        await Assert.That(list.PullRequests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// A tray older than the verb is told apart from a refusal, since only restarting it helps.
    /// </summary>
    [Test]
    public async Task AnOlderTraySaysToRestart()
    {
        var tools = Create(WithPullRequests(), _ => _.Verb == Verb.PullRequests ? Response.Error(LocalServer.Unreadable) : null);
        var exception = await Assert.That(async () => await tools.ListPullRequests(null, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("older than this server");
    }

    [Test]
    public async Task StatusPrintsThem()
    {
        var state = WithPullRequests();
        var list = await Create(state).ListPullRequests(null, Cancel.None);
        await Verify(StatusPrinter.Render(Snapshot.Summary(state, Fixtures.Now), [], list).TrimEnd())
            .Snapshot(
                """
                6 pipelines, 1 failing, 4 running. Polled 5s ago
                  GitHub: GitHub Actions, Ok
                  Jenkins: Jenkins, Ok
                  Octopus: Octopus Deploy, Ok

                Pull requests: 1 to review, 1 yours.
                  review Verify#1412       Scrub inline guids  Passing Required                   https://github.com/VerifyTests/Verify/pull/1412
                  yours  BuildMonitor#171  Draft: Change 171   Failing ChangesRequested Conflicts https://github.com/SimonCropp/BuildMonitor/pull/171
                """);
    }
}
