/// <summary>
/// What was said on a GitHub pull request, from the one GraphQL request that asks for the
/// conversation, the reviews and the threads on the change together.
/// </summary>
public class GitHubPullRequestCommentsTests
{
    const string graphUrl = "https://api.github.com/graphql";

    static Task<PullRequestComments> Fetch(FakeHttpHandler handler, PullRequest? pullRequest = null) =>
        ProviderTestHelpers.Provider("github").FetchComments(
            ProviderTestHelpers.Context("github", handler),
            pullRequest ?? PullRequestFixtures.Make(1412),
            Cancel.None);

    /// <summary>
    /// The conversation and the reviews' summaries are one thread in the order they were said, and
    /// a review's verdict is kept unless it was dismissed. A review submitted with only its line
    /// comments says nothing of its own, and the user's own unsent line comments were said to
    /// nobody, so neither is there. An outdated thread has no line, so it is placed by the line it
    /// was made on. The two threads and the comment past the page are counted rather than lost.
    /// </summary>
    [Test]
    public async Task FetchesEveryKindInOneRequest()
    {
        var handler = new FakeHttpHandler().Map(
            "POST",
            graphUrl,
            """
            {"data":{"repository":{"pullRequest":{
              "comments":{"totalCount":4,"nodes":[
                {"author":{"login":"jdoe"},"createdAt":"2026-01-01T09:00:00Z","body":"Ready for another look","isMinimized":false},
                {"author":{"login":"coverage-bot"},"createdAt":"2026-01-01T07:00:00Z","body":"Coverage 81%","isMinimized":true},
                {"author":null,"createdAt":"2026-01-01T10:00:00Z","body":"Does this also cover inline guids?","isMinimized":false}
              ]},
              "reviews":{"totalCount":4,"nodes":[
                {"author":{"login":"SimonCropp"},"submittedAt":"2026-01-01T08:00:00Z","state":"CHANGES_REQUESTED","body":"Two things below","isMinimized":false},
                {"author":{"login":"SimonCropp"},"submittedAt":"2026-01-01T08:30:00Z","state":"COMMENTED","body":"","isMinimized":false},
                {"author":{"login":"octocat"},"submittedAt":"2026-01-01T09:30:00Z","state":"APPROVED","body":"Nice","isMinimized":false},
                {"author":{"login":"octocat"},"submittedAt":"2026-01-01T06:00:00Z","state":"DISMISSED","body":"Not like this","isMinimized":false}
              ]},
              "reviewThreads":{"totalCount":7,"nodes":[
                {"isResolved":false,"isOutdated":false,"path":"src/Scrubber.cs","line":42,"originalLine":40,"diffSide":"RIGHT","comments":{"totalCount":2,"nodes":[
                  {"author":{"login":"SimonCropp"},"createdAt":"2026-01-01T08:00:00Z","state":"SUBMITTED","body":"This misses upper case","isMinimized":false},
                  {"author":{"login":"jdoe"},"createdAt":"2026-01-01T08:45:00Z","state":"SUBMITTED","body":"Good catch","isMinimized":false}
                ]}},
                {"isResolved":true,"isOutdated":true,"path":"src/Guids.cs","line":null,"originalLine":7,"diffSide":"RIGHT","comments":{"totalCount":1,"nodes":[
                  {"author":{"login":"SimonCropp"},"createdAt":"2026-01-01T08:00:00Z","state":"SUBMITTED","body":"Typo","isMinimized":false}
                ]}},
                {"isResolved":false,"isOutdated":false,"path":"src/Old.cs","line":12,"originalLine":12,"diffSide":"LEFT","comments":{"totalCount":1,"nodes":[
                  {"author":{"login":"octocat"},"createdAt":"2026-01-01T08:10:00Z","state":"SUBMITTED","body":"Why remove this?","isMinimized":false}
                ]}},
                {"isResolved":false,"isOutdated":false,"path":"src/Whole.cs","line":null,"originalLine":null,"diffSide":"RIGHT","comments":{"totalCount":1,"nodes":[
                  {"author":{"login":"octocat"},"createdAt":"2026-01-01T08:20:00Z","state":"SUBMITTED","body":"Split this file","isMinimized":false}
                ]}},
                {"isResolved":false,"isOutdated":false,"path":"src/Draft.cs","line":3,"originalLine":3,"diffSide":"RIGHT","comments":{"totalCount":1,"nodes":[
                  {"author":{"login":"me"},"createdAt":"2026-01-01T11:00:00Z","state":"PENDING","body":"Not sent yet","isMinimized":false}
                ]}}
              ]}
            }}}}
            """);
        var comments = await Fetch(handler);
        await Verify(new
        {
            comments,
            handler.Requests
        });
    }

    [Test]
    public async Task NothingSaidIsNoThreads()
    {
        var handler = new FakeHttpHandler().Map(
            "POST",
            graphUrl,
            """{"data":{"repository":{"pullRequest":{"comments":{"totalCount":0,"nodes":[]},"reviews":{"totalCount":0,"nodes":[]},"reviewThreads":{"totalCount":0,"nodes":[]}}}}}""");
        var comments = await Fetch(handler);
        await Assert.That(comments.Threads).IsEmpty();
        await Assert.That(comments.NotRead).IsEqualTo(0);
    }

    /// <summary>
    /// GraphQL answers a pull request the token may not see with a 200 and a null. Taken as an
    /// answer, it would read as one nobody had commented on.
    /// </summary>
    [Test]
    public async Task OneItCannotSeeIsAnErrorRatherThanNothingSaid()
    {
        var handler = new FakeHttpHandler().Map(
            "POST",
            graphUrl,
            """{"data":{"repository":null},"errors":[{"type":"NOT_FOUND","message":"Could not resolve to a Repository with the name 'VerifyTests/Verify'."}]}""");
        var exception = await Assert.That(async () => await Fetch(handler)).Throws<HttpRequestException>();
        await Assert.That(exception!.Message).Contains("Could not resolve to a Repository");
    }

    [Test]
    public async Task ASpentBudgetIsARateLimit()
    {
        var handler = new FakeHttpHandler().Map(
            "POST",
            graphUrl,
            """{"errors":[{"type":"RATE_LIMITED","message":"API rate limit exceeded"}]}""");
        await Assert.That(async () => await Fetch(handler)).Throws<RateLimitException>();
    }

    /// <summary>
    /// The names go in the query as written, so one that could end its quotes is refused before
    /// anything is sent.
    /// </summary>
    [Test]
    [Arguments("bad\"owner/Verify", "1412")]
    [Arguments("VerifyTests", "1412")]
    [Arguments("VerifyTests/Verify", "1412){id}")]
    public async Task ANameThatCouldEndTheQueryIsRefused(string repo, string number)
    {
        var handler = new FakeHttpHandler();
        var pullRequest = PullRequestFixtures.Make(1412) with
        {
            RepoName = repo,
            Number = number
        };
        await Assert.That(async () => await Fetch(handler, pullRequest)).Throws<InvalidOperationException>();
        await Assert.That(handler.Requests).IsEmpty();
    }
}
