using System.Text.RegularExpressions;

/// <summary>
/// The pull requests waiting on the user, from the one GraphQL request that asks for both kinds,
/// and others' in the repositories watched, from one more on its own interval.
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

    const string othersAnswer =
        """
        {"data":{
          "r0":null,
          "r1":{"pullRequests":{"nodes":[
            {"number":1500,"title":"Faster scrubbing","url":"https://github.com/VerifyTests/Verify/pull/1500","isDraft":false,"createdAt":"2026-01-01T08:00:00Z","updatedAt":"2026-01-01T09:00:00Z","reviewDecision":"REVIEW_REQUIRED","mergeable":"MERGEABLE","headRefName":"faster","baseRefName":"main","author":{"login":"octocat"},"repository":{"nameWithOwner":"VerifyTests/Verify","url":"https://github.com/VerifyTests/Verify"},"headRepository":{"nameWithOwner":"VerifyTests/Verify"},"commits":{"nodes":[{"commit":{"statusCheckRollup":{"state":"FAILURE"}}}]}},
            {"number":1412,"title":"Scrub inline guids","url":"https://github.com/VerifyTests/Verify/pull/1412","isDraft":false,"createdAt":"2025-12-29T10:00:00Z","updatedAt":"2026-01-01T09:00:00Z","reviewDecision":"CHANGES_REQUESTED","mergeable":"MERGEABLE","headRefName":"scrub-guids","baseRefName":"main","author":{"login":"jdoe"},"repository":{"nameWithOwner":"VerifyTests/Verify","url":"https://github.com/VerifyTests/Verify"},"headRepository":{"nameWithOwner":"jdoe/Verify"},"commits":{"nodes":[{"commit":{"statusCheckRollup":{"state":"FAILURE"}}}]}},
            null
          ]}}
        },
        "errors":[{"type":"NOT_FOUND","message":"Could not resolve to a Repository with the name 'SimonCropp/Gone'."}]}
        """;

    static ProviderContext Watching(FakeHttpHandler handler) =>
        ProviderTestHelpers.Context("github", handler) with
        {
            WatchedRepos =
            [
                new("SimonCropp/Gone", "https://github.com/SimonCropp/Gone", null),
                new("VerifyTests/Verify", "https://github.com/VerifyTests/Verify", null),
                new("bad\"owner/Name", "https://github.com/bad/Name", null)
            ]
        };

    /// <summary>
    /// Others' in the watched repositories, each asked under an alias of one request with the
    /// fields the searches ask for. A repository gone since its builds were listed is a null beside
    /// an error, and the rest arrive. One the user was asked to review is that, not someone else's,
    /// and a name GitHub would not have given a repository is never put in the query.
    /// </summary>
    [Test]
    public async Task OthersInTheWatchedRepositories()
    {
        var handler = new FakeHttpHandler()
            .Map("POST", graphUrl, bothKinds)
            .MapWhen("POST", graphUrl, "repository(", othersAnswer);
        var pullRequests = await ProviderTestHelpers.Provider("github").FetchPullRequests(Watching(handler), Cancel.None);
        var query = handler.Requests.Single(_ => _.Contains("repository(", StringComparison.Ordinal));
        await Verify(new
            {
                others = pullRequests
                    .Where(_ => _.Role == PullRequestRole.Other)
                    .Select(_ => $"#{_.Number} by {_.Author}, checks {_.Checks}, review {_.Review}"),
                reviews = pullRequests
                    .Where(_ => _.Role == PullRequestRole.Review)
                    .Select(_ => _.Url),
                asked = Regex.Matches(query, @"(r\d+):repository\(owner:\\u0022(.+?)\\u0022,name:\\u0022(.+?)\\u0022\)\{pullRequests\(states:OPEN,first:20")
                    .Select(_ => $"{_.Groups[1]} {_.Groups[2]}/{_.Groups[3]}")
            })
            .Snapshot(
                """
                {
                  others: [
                    #1500 by octocat, checks Failing, review Required
                  ],
                  reviews: [
                    https://github.com/VerifyTests/Verify/pull/1412
                  ],
                  asked: [
                    r0 SimonCropp/Gone,
                    r1 VerifyTests/Verify
                  ]
                }
                """);
    }

    /// <summary>
    /// Others' are asked for once in their interval, and the same ones handed back between, while
    /// the user's own are searched for every time.
    /// </summary>
    [Test]
    public async Task OthersAreListedOncePerInterval()
    {
        var handler = new FakeHttpHandler()
            .Map("POST", graphUrl, bothKinds)
            .MapWhen("POST", graphUrl, "repository(", othersAnswer);
        var context = Watching(handler);
        var provider = ProviderTestHelpers.Provider("github");
        await provider.FetchPullRequests(context, Cancel.None);
        var again = await provider.FetchPullRequests(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _.Contains("repository(", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(handler.Requests.Count(_ => _.Contains("search(", StringComparison.Ordinal))).IsEqualTo(2);
        await Assert.That(again.Count(_ => _.Role == PullRequestRole.Other)).IsEqualTo(1);
    }

    /// <summary>
    /// A listing of others that fails is logged and the poll of the user's own still answers: one
    /// failure would otherwise blank the whole list.
    /// </summary>
    [Test]
    public async Task OthersFailingLeavesTheUsersOwn()
    {
        var handler = new FakeHttpHandler()
            .Map("POST", graphUrl, bothKinds)
            .MapWhen("POST", graphUrl, "repository(", """{"errors":[{"type":"INTERNAL","message":"Something went wrong"}]}""");
        var pullRequests = await ProviderTestHelpers.Provider("github").FetchPullRequests(Watching(handler), Cancel.None);
        await Assert.That(pullRequests.Count).IsEqualTo(3);
        await Assert.That(pullRequests.Any(_ => _.Role == PullRequestRole.Other)).IsFalse();
    }

    const string othersWithIds =
        """
        {"data":{
          "r0":{"pullRequests":{"nodes":[
            {"id":"PR_kwDOA1","number":1500,"title":"Faster scrubbing","url":"https://github.com/VerifyTests/Verify/pull/1500","createdAt":"2025-12-01T10:00:00Z","updatedAt":"2026-01-01T09:00:00Z","headRefName":"faster","baseRefName":"main","author":{"login":"octocat"},"repository":{"nameWithOwner":"VerifyTests/Verify","url":"https://github.com/VerifyTests/Verify"},"commits":{"nodes":[{"commit":{"committedDate":"2025-12-02T10:00:00Z","statusCheckRollup":{"state":"FAILURE"}}}]}},
            {"id":"PR_kwDOA2","number":1501,"title":"Slower scrubbing","url":"https://github.com/VerifyTests/Verify/pull/1501","createdAt":"2025-12-01T10:00:00Z","updatedAt":"2026-01-01T09:00:00Z","headRefName":"slower","baseRefName":"main","author":{"login":"octocat"},"repository":{"nameWithOwner":"VerifyTests/Verify","url":"https://github.com/VerifyTests/Verify"},"commits":{"nodes":[{"commit":{"committedDate":"2025-12-03T10:00:00Z","statusCheckRollup":{"state":"SUCCESS"}}}]}}
          ]}}
        }}
        """;

    const string activityAnswer =
        """
        {"data":{"nodes":[
          {"id":"PR_kwDOA1","comments":{"nodes":[{"createdAt":"2025-12-05T10:00:00Z"}]},"reviews":{"nodes":[{"submittedAt":"2025-12-04T10:00:00Z"}]}},
          null
        ]},
        "errors":[{"type":"NOT_FOUND","message":"Could not resolve to a node with the global id of 'PR_kwDOA2'"}]}
        """;

    /// <summary>
    /// Others' are listed without their last comment and review, which GitHub charges as two more
    /// lists a pull request, every one of the twenty a repository asks for: about three times what
    /// the listing cost without them. Those are asked apart, by node id, and only of the ones not
    /// asked at the same updatedAt before, so a listing that finds nothing moved asks nothing more.
    /// One not answered keeps its head commit's date, and is asked again by the next listing.
    /// </summary>
    [Test]
    public async Task OthersLastCommentsAndReviewsAreAskedApart()
    {
        var handler = new FakeHttpHandler()
            .Map("POST", graphUrl, """{"data":{"review":{"nodes":[]},"authored":{"nodes":[]}}}""")
            .MapWhen("POST", graphUrl, "repository(", othersWithIds)
            .MapWhen("POST", graphUrl, "nodes(ids:", activityAnswer);
        var context = ProviderTestHelpers.Context("github", handler) with
        {
            WatchedRepos = [new("VerifyTests/Verify", "https://github.com/VerifyTests/Verify", null)]
        };
        var provider = ProviderTestHelpers.Provider("github");
        var first = await provider.FetchPullRequests(context, Cancel.None);
        var listing = handler.Requests.Single(_ => _.Contains("repository(", StringComparison.Ordinal));
        await Assert.That(listing).DoesNotContain("comments(");
        await Assert.That(listing).DoesNotContain("reviews(");
        var asked = handler.Requests.Single(_ => _.Contains("nodes(ids:", StringComparison.Ordinal));
        await Assert.That(asked).Contains("PR_kwDOA1");
        await Assert.That(asked).Contains("PR_kwDOA2");
        await Assert.That(first.Single(_ => _.Number == "1500").Modified).IsEqualTo(December(5));
        await Assert.That(first.Single(_ => _.Number == "1501").Modified).IsEqualTo(December(3));

        // As a refresh does, so the next listing is due at once.
        context.Memory.Remove(OtherPullRequests.MemoryKey);
        var second = await provider.FetchPullRequests(context, Cancel.None);
        var askedAgain = handler.Requests.Where(_ => _.Contains("nodes(ids:", StringComparison.Ordinal)).ToList();
        await Assert.That(askedAgain.Count).IsEqualTo(2);
        await Assert.That(askedAgain[1]).DoesNotContain("PR_kwDOA1");
        await Assert.That(askedAgain[1]).Contains("PR_kwDOA2");
        await Assert.That(second.Single(_ => _.Number == "1500").Modified).IsEqualTo(December(5));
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
