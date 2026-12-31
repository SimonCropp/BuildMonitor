/// <summary>
/// The pull requests waiting on the user, from the two searches and each pull request's policy
/// evaluations and threads, the threads read again only once a push, a vote or ten minutes says
/// what was read last may no longer stand.
/// </summary>
public class AzureDevOpsPullRequestTests
{
    const string organization = "https://dev.azure.com/contoso";

    const string connectionData = $"{organization}/_apis/connectionData";

    const string reviewSearch = $"{organization}/_apis/git/pullrequests?searchCriteria.status=active&$top=100&api-version=7.1&searchCriteria.reviewerId=me";

    const string authoredSearch = $"{organization}/_apis/git/pullrequests?searchCriteria.status=active&$top=100&api-version=7.1&searchCriteria.creatorId=me";

    const string me = """{"authenticatedUser":{"id":"me","providerDisplayName":"Simon"}}""";

    const string webRepository = """{"id":"r1","name":"Web","project":{"id":"p1","name":"Web"}}""";

    static string Evaluations(int id) =>
        $"{organization}/Web/_apis/policy/evaluations?artifactId=vstfs%3A%2F%2F%2FCodeReview%2FCodeReviewId%2Fp1%2F{id}&api-version=7.1-preview.1";

    static string Threads(int id) =>
        $"{organization}/Web/_apis/git/repositories/r1/pullRequests/{id}/threads?api-version=7.1";

    /// <summary>
    /// The user's own two, with the head of the pane's branch and the vote on the polyfill as
    /// given, so a test can push to one or vote on the other between polls.
    /// </summary>
    [return: Json]
    static string Authored(string paneHead = "a20", int lockVote = -5) =>
        $$"""
        {"count":2,"value":[
          {"pullRequestId":20,"status":"active","title":"Pull request pane","isDraft":true,"mergeStatus":"conflicts","sourceRefName":"refs/heads/pr-pane","targetRefName":"refs/heads/main","creationDate":"2025-12-31T10:00:00Z","createdBy":{"id":"me","displayName":"Simon"},"repository":{{webRepository}},"reviewers":[{"id":"me","vote":0},{"id":"other","vote":5}],"lastMergeSourceCommit":{"commitId":"{{paneHead}}"},"forkSource":{"name":"refs/heads/pr-pane","repository":{"id":"r9","name":"Web-fork","project":{"id":"p2","name":"Forks"} } } },
          {"pullRequestId":21,"status":"active","title":"Add Lock polyfill","isDraft":false,"mergeStatus":"queued","sourceRefName":"refs/heads/lock","targetRefName":"refs/heads/main","creationDate":"2025-12-20T10:00:00Z","createdBy":{"id":"me","displayName":"Simon"},"repository":{{webRepository}},"reviewers":[{"id":"other","vote":{{lockVote}},"isRequired":true}],"lastMergeSourceCommit":{"commitId":"a21"} }
        ]}
        """;

    static FakeHttpHandler Handler() =>
        new FakeHttpHandler()
            .Get(connectionData, me)
            .Get(
                reviewSearch,
                $$$"""
                {"count":4,"value":[
                  {"pullRequestId":12,"status":"active","title":"Scrub inline guids","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/scrub-guids","targetRefName":"refs/heads/main","creationDate":"2025-12-29T10:00:00Z","createdBy":{"id":"jd","displayName":"Jane Doe"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0,"isRequired":false},{"id":"other","vote":10}],"lastMergeSourceCommit":{"commitId":"a12"} },
                  {"pullRequestId":13,"status":"active","title":"Already approved","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/approved","targetRefName":"refs/heads/main","creationDate":"2025-12-29T10:00:00Z","createdBy":{"id":"jd","displayName":"Jane Doe"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":10}]},
                  {"pullRequestId":14,"status":"active","title":"Declined","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/declined","targetRefName":"refs/heads/main","creationDate":"2025-12-29T10:00:00Z","createdBy":{"id":"jd","displayName":"Jane Doe"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0,"hasDeclined":true}]},
                  {"pullRequestId":20,"status":"active","title":"Pull request pane","isDraft":true,"mergeStatus":"conflicts","sourceRefName":"refs/heads/pr-pane","targetRefName":"refs/heads/main","creationDate":"2025-12-31T10:00:00Z","createdBy":{"id":"me","displayName":"Simon"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0}]}
                ]}
                """)
            .Get(authoredSearch, Authored())
            .Get(
                Evaluations(12),
                """
                {"count":3,"value":[
                  {"status":"rejected","configuration":{"type":{"id":"0609b952-1397-4640-95ec-e00a01b2c241","displayName":"Build"}}},
                  {"status":"approved","configuration":{"type":{"id":"cbdc66da-9728-4af8-aada-9a5a32e4a226","displayName":"Status"}}},
                  {"status":"running","configuration":{"type":{"id":"fa4e907d-c16b-4a4c-9dfa-4906e5d171dd","displayName":"Minimum number of reviewers"}}}
                ]}
                """)
            .Get(Threads(12), """{"count":0,"value":[]}""")
            .Get(
                Evaluations(20),
                """
                {"count":2,"value":[
                  {"status":"running","configuration":{"type":{"id":"0609b952-1397-4640-95ec-e00a01b2c241","displayName":"Build"}}},
                  {"status":"approved","configuration":{"type":{"id":"cbdc66da-9728-4af8-aada-9a5a32e4a226","displayName":"Status"}}}
                ]}
                """)
            .Get(
                Threads(20),
                """
                {"count":4,"value":[
                  {"id":1,"publishedDate":"2026-01-01T09:00:00Z","lastUpdatedDate":"2026-01-01T09:00:00Z","properties":{"CodeReviewThreadType":{"$type":"System.String","$value":"RefUpdate"}},"comments":[{"commentType":"system"}]},
                  {"id":2,"publishedDate":"2026-01-01T10:00:00Z","lastUpdatedDate":"2026-01-01T12:00:00Z","comments":[{"commentType":"text"},{"commentType":"text"}]},
                  {"id":3,"publishedDate":"2026-01-01T13:00:00Z","lastUpdatedDate":"2026-01-01T13:00:00Z","properties":{"CodeReviewThreadType":{"$type":"System.String","$value":"VoteUpdate"}},"comments":[{"commentType":"system"}]},
                  {"id":4,"publishedDate":"2026-01-02T10:00:00Z","lastUpdatedDate":"2026-01-02T10:00:00Z","properties":{"CodeReviewThreadType":{"$type":"System.String","$value":"ReviewersUpdate"}},"comments":[{"commentType":"system"}]}
                ]}
                """)
            .Get(Threads(21), """{"count":0,"value":[]}""");

    /// <summary>
    /// A review the user voted on or declined is not waiting on them, and their own pull request is
    /// listed once, as theirs, though they are also a reviewer of it. Checks come from the build
    /// and status policies, the review from the votes and the reviewer policies, and a pull
    /// request whose evaluations are gone still shows, with none. A fork's branch names the fork.
    /// </summary>
    [Test]
    public async Task FetchesBothKinds()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var pullRequests = await ProviderTestHelpers.Provider("azure-devops").FetchPullRequests(context, Cancel.None);
        await Verify(new
        {
            pullRequests,
            handler.Requests
        });
    }

    /// <summary>
    /// Modified counts the push, the comment thread's last reply and the vote, and not the
    /// reviewer added after them, which moves only updated.
    /// </summary>
    [Test]
    public async Task ModifiedIsTheLatestPushCommentOrVote()
    {
        var context = ProviderTestHelpers.Context("azure-devops", Handler(), scope: ("organization", "contoso"));
        var pullRequests = await ProviderTestHelpers.Provider("azure-devops").FetchPullRequests(context, Cancel.None);
        var pane = pullRequests.Single(_ => _.Number == "20");
        await Assert.That(pane.Modified).IsEqualTo(new(2026, 1, 1, 13, 0, 0, TimeSpan.Zero));
        await Assert.That(pane.Updated).IsEqualTo(new(2026, 1, 2, 10, 0, 0, TimeSpan.Zero));
    }

    /// <summary>
    /// Who the credential is for is asked once per connection, not every poll.
    /// </summary>
    [Test]
    public async Task TheUserIsAskedForOnce()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var provider = ProviderTestHelpers.Provider("azure-devops");
        await provider.FetchPullRequests(context, Cancel.None);
        await provider.FetchPullRequests(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {connectionData}")).IsEqualTo(1);
    }

    /// <summary>
    /// With nothing pushed or voted since, the threads read on the last poll still stand: only the
    /// policy evaluations, which a finishing build changes without a push, are asked for again,
    /// and the dates the threads gave are kept.
    /// </summary>
    [Test]
    public async Task ThreadsAreReusedWhileNothingMoves()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var provider = ProviderTestHelpers.Provider("azure-devops");
        await provider.FetchPullRequests(context, Cancel.None);
        var pullRequests = await provider.FetchPullRequests(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/threads?", StringComparison.Ordinal))).IsEqualTo(3);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {Evaluations(20)}")).IsEqualTo(2);
        var pane = pullRequests.Single(_ => _.Number == "20");
        await Assert.That(pane.Modified).IsEqualTo(new(2026, 1, 1, 13, 0, 0, TimeSpan.Zero));
        await Assert.That(pane.Updated).IsEqualTo(new(2026, 1, 2, 10, 0, 0, TimeSpan.Zero));
    }

    /// <summary>
    /// A push moves the head of the branch the list shows, so that pull request's threads are read
    /// again, and only that one's.
    /// </summary>
    [Test]
    public async Task APushReadsTheThreadsAgain()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var provider = ProviderTestHelpers.Provider("azure-devops");
        await provider.FetchPullRequests(context, Cancel.None);
        handler.Get(authoredSearch, Authored(paneHead: "b20"));
        await provider.FetchPullRequests(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {Threads(20)}")).IsEqualTo(2);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {Threads(21)}")).IsEqualTo(1);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {Threads(12)}")).IsEqualTo(1);
    }

    /// <summary>
    /// A vote shows in the list as the reviewer's vote, so that pull request's threads are read
    /// again, and only that one's.
    /// </summary>
    [Test]
    public async Task AVoteReadsTheThreadsAgain()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var provider = ProviderTestHelpers.Provider("azure-devops");
        await provider.FetchPullRequests(context, Cancel.None);
        handler.Get(authoredSearch, Authored(lockVote: 10));
        await provider.FetchPullRequests(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {Threads(21)}")).IsEqualTo(2);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {Threads(20)}")).IsEqualTo(1);
    }

    /// <summary>
    /// A comment shows nowhere in the list, so threads read ten minutes ago are read again whatever
    /// the list shows; and what it shows changing is read again at once.
    /// </summary>
    [Test]
    public async Task ThreadsHoldForTenMinutesUntilAPushOrVote()
    {
        var asked = new DateTimeOffset(2026, 1, 1, 9, 0, 0, TimeSpan.Zero);
        var activity = new AzureDevOpsActivity("a20|me:0", asked, asked, asked);
        await Assert.That(activity.Holds("a20|me:0", asked.AddMinutes(9))).IsTrue();
        await Assert.That(activity.Holds("a20|me:0", asked.AddMinutes(10))).IsFalse();
        await Assert.That(activity.Holds("b20|me:0", asked)).IsFalse();
        await Assert.That(activity.Holds("a20|me:10", asked)).IsFalse();
    }

    /// <summary>
    /// A connection scoped to one project searches that project rather than the organization.
    /// </summary>
    [Test]
    public async Task AProjectConnectionSearchesItsProject()
    {
        var handler = new FakeHttpHandler()
            .Get(connectionData, me)
            .Get($"{organization}/Web/_apis/git/pullrequests?searchCriteria.status=active&$top=100&api-version=7.1&searchCriteria.reviewerId=me", """{"count":0,"value":[]}""")
            .Get($"{organization}/Web/_apis/git/pullrequests?searchCriteria.status=active&$top=100&api-version=7.1&searchCriteria.creatorId=me", """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: [("organization", "contoso"), ("project", "Web")]);
        var pullRequests = await ProviderTestHelpers.Provider("azure-devops").FetchPullRequests(context, Cancel.None);
        await Assert.That(pullRequests).IsEmpty();
        await Assert.That(handler.Requests.Skip(1).All(_ => _.StartsWith($"GET {organization}/Web/_apis/git/pullrequests"))).IsTrue();
    }

    /// <summary>
    /// With no user to search for, an empty list would read as nothing waiting, so it fails.
    /// </summary>
    [Test]
    public async Task NoUserFails()
    {
        var handler = new FakeHttpHandler().Get(connectionData, """{"authenticatedUser":null}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        await Assert.That(async () => await ProviderTestHelpers.Provider("azure-devops").FetchPullRequests(context, Cancel.None)).Throws<HttpRequestException>();
    }

    const string projectListing = $"{organization}/Web/_apis/git/pullrequests?searchCriteria.status=active&$top=100&api-version=7.1";

    const string docsRepository = """{"id":"r2","name":"Docs","project":{"id":"p1","name":"Web"}}""";

    /// <summary>
    /// Others' in the watched repositories: one listing of the project they are in, kept to the
    /// repositories watched, and nothing asked of each. One asked of the user, and the user's own,
    /// are those rather than someone else's; one in a repository nobody watches is left out; and
    /// a repository on GitHub that a definition builds is not this connection's to list.
    /// </summary>
    [Test]
    public async Task OthersInTheWatchedRepositories()
    {
        var handler = Handler()
            .Get(
                projectListing,
                $$$"""
                {"count":4,"value":[
                  {"pullRequestId":30,"status":"active","title":"Faster startup","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/startup","targetRefName":"refs/heads/main","creationDate":"2026-01-01T08:00:00Z","createdBy":{"id":"ana","displayName":"Ana"},"repository":{{{webRepository}}},"reviewers":[{"id":"other","vote":-10}],"lastMergeSourceCommit":{"commitId":"a30"} },
                  {"pullRequestId":31,"status":"active","title":"Typo","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/typo","targetRefName":"refs/heads/main","creationDate":"2026-01-01T08:00:00Z","createdBy":{"id":"ana","displayName":"Ana"},"repository":{{{docsRepository}}},"reviewers":[]},
                  {"pullRequestId":12,"status":"active","title":"Scrub inline guids","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/scrub-guids","targetRefName":"refs/heads/main","creationDate":"2025-12-29T10:00:00Z","createdBy":{"id":"jd","displayName":"Jane Doe"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0}]},
                  {"pullRequestId":21,"status":"active","title":"Add Lock polyfill","isDraft":false,"mergeStatus":"queued","sourceRefName":"refs/heads/lock","targetRefName":"refs/heads/main","creationDate":"2025-12-20T10:00:00Z","createdBy":{"id":"me","displayName":"Simon"},"repository":{{{webRepository}}},"reviewers":[]}
                ]}
                """);
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso")) with
        {
            WatchedRepos =
            [
                new("Web", $"{organization}/Web/_git/Web", "Web"),
                new("Polyfill", "https://github.com/SimonCropp/Polyfill", "Web")
            ]
        };
        var pullRequests = await ProviderTestHelpers.Provider("azure-devops").FetchPullRequests(context, Cancel.None);
        await Verify(new
        {
            others = pullRequests.Where(_ => _.Role == PullRequestRole.Other),
            mine = pullRequests.Where(_ => _.Role != PullRequestRole.Other).Select(_ => $"{_.Role} {_.Number}"),
            handler.Requests
        });
    }

    /// <summary>
    /// Another's pull request in a watched repository, with its head and its reviewers as given.
    /// </summary>
    [return: Json]
    static string Others(string head = "a30", string reviewers = """{"id":"other","vote":0}""") =>
        $$"""
        {"count":1,"value":[
          {"pullRequestId":30,"status":"active","title":"Faster startup","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/startup","targetRefName":"refs/heads/main","creationDate":"2026-01-01T08:00:00Z","createdBy":{"id":"ana","displayName":"Ana"},"repository":{{webRepository}},"reviewers":[{{reviewers}}],"lastMergeSourceCommit":{"commitId":"{{head}}"} }
        ]}
        """;

    static ProviderContext Watching(FakeHttpHandler handler) =>
        ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso")) with
        {
            WatchedRepos =
            [
                new("Web", $"{organization}/Web/_git/Web", "Web")
            ]
        };

    static async Task<PullRequest> Other(ProviderContext context)
    {
        // As the slower interval others are listed on would have run out.
        context.Memory.Remove(OtherPullRequests.MemoryKey);
        var pullRequests = await ProviderTestHelpers.Provider("azure-devops").FetchPullRequests(context, Cancel.None);
        return pullRequests.Single(_ => _.Number == "30");
    }

    static DateTimeOffset opened = new(2026, 1, 1, 8, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Another's pull request whose head or votes moved since the last listing is dated to when that
    /// listing saw it. Dated to when it was opened, whatever happened since, a deferral of one never
    /// ended early.
    /// </summary>
    [Test]
    [Arguments("a31", """{"id":"other","vote":0}""")]
    [Arguments("a30", """{"id":"other","vote":-5}""")]
    [Arguments("a30", """{"id":"other","vote":0,"hasDeclined":true}""")]
    public async Task AnotherPullRequestIsModifiedWhenItsHeadOrAVoteMoves(string head, string reviewers)
    {
        var handler = Handler().Get(projectListing, Others());
        var context = Watching(handler);
        var first = await Other(context);
        await Assert.That(first.Modified).IsEqualTo(opened);
        await Assert.That(first.Updated).IsEqualTo(opened);

        var before = DateTimeOffset.UtcNow;
        handler.Get(projectListing, Others(head, reviewers));
        var moved = await Other(context);
        await Assert.That(moved.Modified).IsGreaterThanOrEqualTo(before);
        await Assert.That(moved.Updated).IsEqualTo(moved.Modified);

        // Seen again with nothing moved since, it keeps the date it was given.
        var again = await Other(context);
        await Assert.That(again.Modified).IsEqualTo(moved.Modified);
    }

    /// <summary>
    /// A reviewer added who has not voted has done nothing to the pull request, as the user's own
    /// pull requests' dates leave out the thread Azure DevOps writes for one.
    /// </summary>
    [Test]
    public async Task AReviewerAddedToAnotherPullRequestDoesNotModifyIt()
    {
        var handler = Handler().Get(projectListing, Others());
        var context = Watching(handler);
        await Other(context);
        handler.Get(projectListing, Others(reviewers: """{"id":"other","vote":0},{"id":"jd","vote":0}"""));
        var added = await Other(context);
        await Assert.That(added.Modified).IsEqualTo(opened);
    }

    /// <summary>
    /// Another credential is asked again who it is for. The poller discovers at once with one, and
    /// remembered for as long as the poller ran, the id of the user signed out went on listing that
    /// user's pull requests under the one signed in.
    /// </summary>
    [Test]
    public async Task TheUserIsAskedForAgainOnceThePipelinesAreDiscovered()
    {
        var handler = Handler().Get($"{organization}/_apis/projects?api-version=7.1&$top=100", """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var provider = ProviderTestHelpers.Provider("azure-devops");
        await provider.FetchPullRequests(context, Cancel.None);
        await provider.DiscoverPipelines(context, Cancel.None);
        await provider.FetchPullRequests(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {connectionData}")).IsEqualTo(2);
    }
}
