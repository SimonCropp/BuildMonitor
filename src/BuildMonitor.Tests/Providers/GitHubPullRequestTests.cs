/// <summary>
/// The pull requests waiting on the user, from the one GraphQL request that asks for both kinds.
/// </summary>
public class GitHubPullRequestTests
{
    const string graphUrl = "https://api.github.com/graphql";

    const string bothKinds =
        """
        {"data":{
          "review":{"nodes":[
            {"number":1412,"title":"Scrub inline guids","url":"https://github.com/VerifyTests/Verify/pull/1412","isDraft":false,"createdAt":"2025-12-29T10:00:00Z","updatedAt":"2026-01-01T09:00:00Z","reviewDecision":"CHANGES_REQUESTED","mergeable":"MERGEABLE","headRefName":"scrub-guids","baseRefName":"main","author":{"login":"jdoe"},"repository":{"nameWithOwner":"VerifyTests/Verify","url":"https://github.com/VerifyTests/Verify"},"headRepository":{"nameWithOwner":"jdoe/Verify"},"commits":{"nodes":[{"commit":{"statusCheckRollup":{"state":"FAILURE"}}}]}},
            null,
            {}
          ]},
          "authored":{"nodes":[
            {"number":171,"title":"Pull request pane","url":"https://github.com/SimonCropp/BuildMonitor/pull/171","isDraft":true,"createdAt":"2025-12-31T10:00:00Z","updatedAt":"2026-01-01T11:00:00Z","reviewDecision":null,"mergeable":"CONFLICTING","headRefName":"pr-pane","baseRefName":"main","author":{"login":"SimonCropp"},"repository":{"nameWithOwner":"SimonCropp/BuildMonitor","url":"https://github.com/SimonCropp/BuildMonitor"},"headRepository":{"nameWithOwner":"SimonCropp/BuildMonitor"},"commits":{"nodes":[{"commit":{"statusCheckRollup":{"state":"PENDING"}}}]}},
            {"number":301,"title":"Add Lock polyfill","url":"https://github.com/SimonCropp/Polyfill/pull/301","isDraft":false,"createdAt":"2025-12-20T10:00:00Z","updatedAt":"2025-12-30T10:00:00Z","reviewDecision":"APPROVED","mergeable":"UNKNOWN","headRefName":"lock","baseRefName":"main","author":null,"repository":{"nameWithOwner":"SimonCropp/Polyfill","url":"https://github.com/SimonCropp/Polyfill"},"headRepository":null,"commits":{"nodes":[{"commit":{"statusCheckRollup":null}}]}}
          ]}
        },
        "errors":[{"type":"FORBIDDEN","message":"Although you appear to have the correct authorization credentials, the `Secret` organization has enabled OAuth App access restrictions"}]}
        """;

    /// <summary>
    /// Both kinds in one request. A null node the token may not see, and a result that is not a
    /// pull request, are left out while every other one arrives. A fork's branch names the fork; a
    /// branch of the repository itself, or of a fork since deleted, names none.
    /// </summary>
    [Test]
    public async Task FetchesBothKindsInOneRequest()
    {
        var handler = new FakeHttpHandler().Map("POST", graphUrl, bothKinds);
        var context = ProviderTestHelpers.Context("github", handler);
        var pullRequests = await ProviderTestHelpers.Provider("github").FetchPullRequests(context, Cancel.None);
        await Verify(new
        {
            pullRequests,
            handler.Requests
        });
    }

    const string dated =
        """
        {"data":{
          "review":{"nodes":[]},
          "authored":{"nodes":[
            {"number":1,"title":"Reviewed last","url":"https://github.com/SimonCropp/Polyfill/pull/1","createdAt":"2025-12-01T10:00:00Z","updatedAt":"2026-01-01T10:00:00Z","headRefName":"a","baseRefName":"main","repository":{"nameWithOwner":"SimonCropp/Polyfill","url":"https://github.com/SimonCropp/Polyfill"},"commits":{"nodes":[{"commit":{"committedDate":"2025-12-02T10:00:00Z"}}]},"comments":{"nodes":[{"createdAt":"2025-12-03T10:00:00Z"}]},"reviews":{"nodes":[{"submittedAt":"2025-12-04T10:00:00Z"}]}},
            {"number":2,"title":"Commented on last","url":"https://github.com/SimonCropp/Polyfill/pull/2","createdAt":"2025-12-01T10:00:00Z","updatedAt":"2026-01-01T10:00:00Z","headRefName":"b","baseRefName":"main","repository":{"nameWithOwner":"SimonCropp/Polyfill","url":"https://github.com/SimonCropp/Polyfill"},"commits":{"nodes":[{"commit":{"committedDate":"2025-12-02T10:00:00Z"}}]},"comments":{"nodes":[{"createdAt":"2025-12-05T10:00:00Z"}]},"reviews":{"nodes":[{"submittedAt":"2025-12-04T10:00:00Z"}]}},
            {"number":3,"title":"Pushed to last","url":"https://github.com/SimonCropp/Polyfill/pull/3","createdAt":"2025-12-01T10:00:00Z","updatedAt":"2026-01-01T10:00:00Z","headRefName":"c","baseRefName":"main","repository":{"nameWithOwner":"SimonCropp/Polyfill","url":"https://github.com/SimonCropp/Polyfill"},"commits":{"nodes":[{"commit":{"committedDate":"2025-12-06T10:00:00Z"}}]},"comments":{"nodes":[]},"reviews":{"nodes":[]}},
            {"number":4,"title":"Opened from old commits","url":"https://github.com/SimonCropp/Polyfill/pull/4","createdAt":"2025-12-01T10:00:00Z","updatedAt":"2026-01-01T10:00:00Z","headRefName":"d","baseRefName":"main","repository":{"nameWithOwner":"SimonCropp/Polyfill","url":"https://github.com/SimonCropp/Polyfill"},"commits":{"nodes":[{"commit":{"committedDate":"2025-11-01T10:00:00Z"}}]},"comments":{"nodes":[]},"reviews":{"nodes":[]}}
          ]}
        }}
        """;

    /// <summary>
    /// Modified is the latest of the head commit, the last comment and the last review, and never
    /// before the pull request was opened. GitHub's own updatedAt, later than all of them here, as a
    /// label added since would make it, is not one of them.
    /// </summary>
    [Test]
    public async Task ModifiedIsTheLatestCommitCommentOrReview()
    {
        var handler = new FakeHttpHandler().Map("POST", graphUrl, dated);
        var context = ProviderTestHelpers.Context("github", handler);
        var pullRequests = await ProviderTestHelpers.Provider("github").FetchPullRequests(context, Cancel.None);
        await Assert.That(pullRequests.Select(_ => _.Modified)).IsEquivalentTo([December(4), December(5), December(6), December(1)]);
    }

    static DateTimeOffset December(int day) =>
        new(2025, 12, day, 10, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task AConnectionNamedForAnOwnerKeepsOnlyItsPullRequests()
    {
        var handler = new FakeHttpHandler().Map("POST", graphUrl, bothKinds);
        var context = ProviderTestHelpers.Context("github", handler, scope: ("owner", "simoncropp"));
        var pullRequests = await ProviderTestHelpers.Provider("github").FetchPullRequests(context, Cancel.None);
        await Assert.That(pullRequests.Select(_ => _.RepoName)).IsEquivalentTo(["SimonCropp/BuildMonitor", "SimonCropp/Polyfill"]);
    }

    /// <summary>
    /// An enterprise server serves REST under /api/v3 and GraphQL at /api/graphql.
    /// </summary>
    [Test]
    public async Task AnEnterpriseServerIsAskedAtItsOwnGraphQL()
    {
        var handler = new FakeHttpHandler().Map("POST", "https://ghe.example.com/api/graphql", """{"data":{"review":{"nodes":[]},"authored":{"nodes":[]}}}""");
        var context = ProviderTestHelpers.Context("github", handler, server: "https://ghe.example.com");
        var pullRequests = await ProviderTestHelpers.Provider("github").FetchPullRequests(context, Cancel.None);
        await Assert.That(pullRequests).IsEmpty();
        await Assert.That(handler.Requests.Single()).StartsWith("POST https://ghe.example.com/api/graphql");
    }

    /// <summary>
    /// An answer with errors and no data at all is a failure, said in GitHub's words, rather than
    /// an empty list that would read as nothing waiting.
    /// </summary>
    [Test]
    public async Task AnAnswerWithNoDataFails()
    {
        var handler = new FakeHttpHandler().Map("POST", graphUrl, """{"errors":[{"message":"Something went wrong while executing your query."}]}""");
        var context = ProviderTestHelpers.Context("github", handler);
        var exception = await Assert.That(async () => await ProviderTestHelpers.Provider("github").FetchPullRequests(context, Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(exception!.Message).Contains("Something went wrong");
    }

    /// <summary>
    /// GraphQL says its budget is spent with a 200, so only the error's type says it is a rate
    /// limit rather than a failure.
    /// </summary>
    [Test]
    public async Task ASpentBudgetIsARateLimit()
    {
        var handler = new FakeHttpHandler().Map("POST", graphUrl, """{"data":null,"errors":[{"type":"RATE_LIMITED","message":"API rate limit exceeded"}]}""");
        var context = ProviderTestHelpers.Context("github", handler);
        await Assert.That(async () => await ProviderTestHelpers.Provider("github").FetchPullRequests(context, Cancel.None)).Throws<RateLimitException>();
    }
}
