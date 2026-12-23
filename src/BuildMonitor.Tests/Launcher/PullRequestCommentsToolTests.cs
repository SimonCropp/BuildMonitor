/// <summary>
/// get_pull_request_comments against an in-process tray, whose GitHub answers with one open thread
/// and one resolved.
/// </summary>
public class PullRequestCommentsToolTests
{
    const string url = "https://github.com/VerifyTests/Verify/pull/1412";

    const string answer =
        """
        {"data":{"repository":{"pullRequest":{
          "comments":{"totalCount":1,"nodes":[{"author":{"login":"jdoe"},"createdAt":"2026-01-01T09:00:00Z","body":"Ready for another look","isMinimized":false}]},
          "reviews":{"totalCount":1,"nodes":[{"author":{"login":"SimonCropp"},"submittedAt":"2026-01-01T08:00:00Z","state":"CHANGES_REQUESTED","body":"Two things below","isMinimized":false}]},
          "reviewThreads":{"totalCount":2,"nodes":[
            {"isResolved":false,"isOutdated":true,"path":"src/Scrubber.cs","line":null,"originalLine":40,"diffSide":"LEFT","comments":{"totalCount":1,"nodes":[{"author":{"login":"SimonCropp"},"createdAt":"2026-01-01T08:00:00Z","state":"SUBMITTED","body":"This misses upper case","isMinimized":false}]}},
            {"isResolved":true,"isOutdated":false,"path":"src/Guids.cs","line":7,"originalLine":7,"diffSide":"RIGHT","comments":{"totalCount":1,"nodes":[{"author":{"login":"SimonCropp"},"createdAt":"2026-01-01T08:00:00Z","state":"SUBMITTED","body":"Typo","isMinimized":false}]}}
          ]}
        }}}}
        """;

    static FakeHttpHandler GitHub() =>
        new FakeHttpHandler().Map("POST", "https://api.github.com/graphql", answer);

    static MonitorTools Create(SessionState state, FakeHttpHandler? http = null, Func<Message, Response?>? answer = null)
    {
        var host = new SessionHost(state);
        var poller = new Poller(host, new MemorySecretStore(), new(), http ?? GitHub());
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

    [Test]
    public async Task ReadsWhatIsStillOpen() =>
        await Verify(await Create(PullRequestFixtures.WithPullRequests()).GetPullRequestComments(url, false, Cancel.None));

    [Test]
    public async Task TheResolvedAreThereWhenAskedFor()
    {
        var comments = await Create(PullRequestFixtures.WithPullRequests()).GetPullRequestComments(url, true, Cancel.None);
        await Assert.That(comments.Threads.Select(_ => _.File)).IsEquivalentTo([null, "src/Scrubber.cs", "src/Guids.cs"]);
        await Assert.That(comments.ResolvedLeftOut).IsEqualTo(0);
    }

    /// <summary>
    /// A person may give the address in another case, or as the browser had it.
    /// </summary>
    [Test]
    [Arguments("https://github.com/verifytests/verify/pull/1412")]
    [Arguments(" https://github.com/VerifyTests/Verify/pull/1412/ ")]
    public async Task TheAddressNeedNotBeExact(string given)
    {
        var comments = await Create(PullRequestFixtures.WithPullRequests()).GetPullRequestComments(given, false, Cancel.None);
        await Assert.That(comments.Threads.Count).IsEqualTo(2);
    }

    /// <summary>
    /// Refused pointing at the list, and without asking the host about an address nobody listed.
    /// </summary>
    [Test]
    [Arguments("https://github.com/VerifyTests/Verify/pull/9")]
    [Arguments("https://evil.example/VerifyTests/Verify/pull/1412")]
    [Arguments("")]
    public async Task OneNotHeldIsRefused(string given)
    {
        var http = GitHub();
        var tools = Create(PullRequestFixtures.WithPullRequests(), http);
        var exception = await Assert.That(async () => await tools.GetPullRequestComments(given, false, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("list_pull_requests");
        await Assert.That(http.Requests).IsEmpty();
    }

    /// <summary>
    /// Told apart from one not held: pointed at the list, an assistant would find it empty.
    /// </summary>
    [Test]
    public async Task TurnedOffSaysSo()
    {
        var tools = Create(Fixtures.WithBuilds());
        var exception = await Assert.That(async () => await tools.GetPullRequestComments(url, false, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("turned pull requests off");
    }

    /// <summary>
    /// Deferred is put off, not hidden, as a deferred build is still there for get_build.
    /// </summary>
    [Test]
    public async Task OneTheUserDeferredIsStillRead()
    {
        var state = PullRequestFixtures.WithPullRequests();
        var pullRequest = state.PullRequests.Single(_ => _.Url == url);
        state = MonitorSession.DeferPullRequest(state, pullRequest, 3, Fixtures.Now);
        await Assert.That(PullRequestList.Shown(state).Any(_ => _.Url == url)).IsFalse();

        var comments = await Create(state).GetPullRequestComments(url, false, Cancel.None);
        await Assert.That(comments.Threads.Count).IsEqualTo(2);
    }

    /// <summary>
    /// A repository the filters leave out is hidden, and its pull requests with it.
    /// </summary>
    [Test]
    public async Task OneInAnExcludedRepositoryIsRefused()
    {
        var state = PullRequestFixtures.WithPullRequests();
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            Filters = [new(FilterKind.Exact, FilterTarget.Repo, "VerifyTests/Verify")]
        });
        await Assert.That(async () => await Create(state).GetPullRequestComments(url, false, Cancel.None)).Throws<InvalidOperationException>();
    }

    /// <summary>
    /// The tray asks the host before it answers, so the wait is that of a call to a service. At the
    /// default, which is for what the tray already holds, a slow GitHub read as a tray that did not
    /// answer.
    /// </summary>
    [Test]
    public async Task ItWaitsAsLongAsACallToTheServiceMayTake() =>
        await Assert.That(ProtocolClient.Limit(Verb.PullRequestComments)).IsEqualTo(ProtocolClient.Limit(Verb.Retry));

    /// <summary>
    /// A tray older than the verb is told apart from a refusal, since only restarting it helps.
    /// </summary>
    [Test]
    public async Task AnOlderTraySaysToRestart()
    {
        var tools = Create(PullRequestFixtures.WithPullRequests(), answer: _ => Response.Error(LocalServer.Unreadable));
        var exception = await Assert.That(async () => await tools.GetPullRequestComments(url, false, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("older than this server");
    }
}
