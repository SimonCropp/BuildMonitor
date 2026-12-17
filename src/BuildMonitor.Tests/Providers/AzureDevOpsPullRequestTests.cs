/// <summary>
/// The pull requests waiting on the user, from the two searches and each pull request's policy
/// evaluations and threads.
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

    static FakeHttpHandler Handler() =>
        new FakeHttpHandler()
            .Get(connectionData, me)
            .Get(
                reviewSearch,
                $$$"""
                {"count":4,"value":[
                  {"pullRequestId":12,"status":"active","title":"Scrub inline guids","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/scrub-guids","targetRefName":"refs/heads/main","creationDate":"2025-12-29T10:00:00Z","createdBy":{"id":"jd","displayName":"Jane Doe"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0,"isRequired":false},{"id":"other","vote":10}]},
                  {"pullRequestId":13,"status":"active","title":"Already approved","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/approved","targetRefName":"refs/heads/main","creationDate":"2025-12-29T10:00:00Z","createdBy":{"id":"jd","displayName":"Jane Doe"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":10}]},
                  {"pullRequestId":14,"status":"active","title":"Declined","isDraft":false,"mergeStatus":"succeeded","sourceRefName":"refs/heads/declined","targetRefName":"refs/heads/main","creationDate":"2025-12-29T10:00:00Z","createdBy":{"id":"jd","displayName":"Jane Doe"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0,"hasDeclined":true}]},
                  {"pullRequestId":20,"status":"active","title":"Pull request pane","isDraft":true,"mergeStatus":"conflicts","sourceRefName":"refs/heads/pr-pane","targetRefName":"refs/heads/main","creationDate":"2025-12-31T10:00:00Z","createdBy":{"id":"me","displayName":"Simon"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0}]}
                ]}
                """)
            .Get(
                authoredSearch,
                $$$"""
                {"count":2,"value":[
                  {"pullRequestId":20,"status":"active","title":"Pull request pane","isDraft":true,"mergeStatus":"conflicts","sourceRefName":"refs/heads/pr-pane","targetRefName":"refs/heads/main","creationDate":"2025-12-31T10:00:00Z","createdBy":{"id":"me","displayName":"Simon"},"repository":{{{webRepository}}},"reviewers":[{"id":"me","vote":0},{"id":"other","vote":5}],"forkSource":{"name":"refs/heads/pr-pane","repository":{"id":"r9","name":"Web-fork","project":{"id":"p2","name":"Forks"} } } },
                  {"pullRequestId":21,"status":"active","title":"Add Lock polyfill","isDraft":false,"mergeStatus":"queued","sourceRefName":"refs/heads/lock","targetRefName":"refs/heads/main","creationDate":"2025-12-20T10:00:00Z","createdBy":{"id":"me","displayName":"Simon"},"repository":{{{webRepository}}},"reviewers":[{"id":"other","vote":-5,"isRequired":true}]}
                ]}
                """)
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
        await Assert.That(pane.Modified).IsEqualTo(new DateTimeOffset(2026, 1, 1, 13, 0, 0, TimeSpan.Zero));
        await Assert.That(pane.Updated).IsEqualTo(new DateTimeOffset(2026, 1, 2, 10, 0, 0, TimeSpan.Zero));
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
}
