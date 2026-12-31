public class GitLabProviderTests
{
    const string graph = "https://gitlab.com/api/graphql";

    const string readerListing = "https://gitlab.com/api/v4/projects?membership=true&min_access_level=20&simple=true&archived=false&order_by=last_activity_at&per_page=100";

    const string developerListing = "https://gitlab.com/api/v4/projects?membership=true&min_access_level=30&simple=true&archived=false&order_by=last_activity_at&per_page=100";

    static FakeHttpHandler Handler(FakeHttpHandler? handler = null) =>
        (handler ?? new FakeHttpHandler())
            .Get(
                readerListing,
                """[{"id":77,"path_with_namespace":"verify/diffengine","web_url":"https://gitlab.com/verify/diffengine","default_branch":"main"}]""")
            .Get(
                developerListing,
                """[{"id":77,"path_with_namespace":"verify/diffengine","web_url":"https://gitlab.com/verify/diffengine"}]""")
            .Get(
                graph,
                """
                {"data":{"projects":{"nodes":[{"id":"gid://gitlab/Project/77","pipelines":{"nodes":[
                  {"id":"gid://gitlab/Ci::Pipeline/5001","iid":"120","status":"RUNNING","ref":"main","sha":"abc123","createdAt":"2026-01-01T11:55:00Z","updatedAt":"2026-01-01T11:56:00Z","startedAt":"2026-01-01T11:55:30Z","finishedAt":null,"user":{"name":"Simon"}},
                  {"id":"gid://gitlab/Ci::Pipeline/5000","iid":"119","status":"FAILED","ref":"refs/merge-requests/9/head","sha":"def456","createdAt":"2026-01-01T10:00:00Z","updatedAt":"2026-01-01T10:08:00Z","startedAt":"2026-01-01T10:00:20Z","finishedAt":"2026-01-01T10:08:00Z","user":{"name":"Simon"},"mergeRequest":{"iid":"9","sourceBranch":"feature","sourceProject":{"fullPath":"verify/diffengine","webUrl":"https://gitlab.com/verify/diffengine"}}},
                  {"id":"gid://gitlab/Ci::Pipeline/4999","iid":"118","status":"SUCCESS","ref":"refs/merge-requests/11/head","sha":"a7fe96d","createdAt":"2026-01-01T09:00:00Z","updatedAt":"2026-01-01T09:08:00Z","startedAt":"2026-01-01T09:00:20Z","finishedAt":"2026-01-01T09:08:00Z","user":{"name":"Someone"},"mergeRequest":{"iid":"11","sourceBranch":"main","sourceProject":{"fullPath":"someone/diffengine","webUrl":"https://gitlab.com/someone/diffengine"}}}
                ]}}]}}}
                """);

    static FakeHttpHandler Rest(FakeHttpHandler handler) =>
        handler
            .Get(
                "https://gitlab.com/api/v4/projects/77/pipelines?per_page=5",
                """
                [
                  {"id":5001,"iid":120,"project_id":77,"status":"running","source":"push","ref":"main","sha":"abc123","web_url":"https://gitlab.com/verify/diffengine/-/pipelines/5001","created_at":"2026-01-01T11:55:00Z","updated_at":"2026-01-01T11:56:00Z","name":"Fix"},
                  {"id":5000,"iid":119,"project_id":77,"status":"failed","source":"merge_request_event","ref":"refs/merge-requests/9/head","sha":"def456","web_url":"https://gitlab.com/verify/diffengine/-/pipelines/5000","created_at":"2026-01-01T10:00:00Z","updated_at":"2026-01-01T10:08:00Z","name":null}
                ]
                """)
            .Get(
                "https://gitlab.com/api/v4/projects/77/pipelines/5001",
                """{"id":5001,"iid":120,"status":"running","ref":"main","sha":"abc123","web_url":"https://gitlab.com/verify/diffengine/-/pipelines/5001","created_at":"2026-01-01T11:55:00Z","updated_at":"2026-01-01T11:56:00Z","started_at":"2026-01-01T11:55:30Z","finished_at":null,"duration":null}""");

    [Test]
    public async Task DiscoverAndFetch()
    {
        var handler = Handler();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Verify(new
        {
            builds,
            handler.Requests
        });
    }

    const string mainPipelines = "https://gitlab.com/api/v4/projects/77/pipelines?per_page=1&ref=main";

    /// <summary>
    /// A window of merge requests only asks for the newest pipeline on main by its ref, which leaves
    /// out the merge request pipelines, whose ref is the merge request's.
    /// </summary>
    [Test]
    public async Task MergeRequestsFillingTheWindowFetchTheDefaultBranchsNewestPipeline()
    {
        var handler = MergeRequestsOnly()
            .Get(
                mainPipelines,
                """[{"id":4990,"iid":110,"project_id":77,"status":"success","source":"push","ref":"main","sha":"999","web_url":"https://gitlab.com/verify/diffengine/-/pipelines/4990","created_at":"2025-12-31T10:00:00Z","updated_at":"2025-12-31T10:08:00Z","name":"Release"}]""");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Select(_ => $"{_.RunNumber} {_.Branch}")).IsEquivalentTo(["119 feature", "110 main"]);
    }

    /// <summary>
    /// A default branch with no pipeline on it answers empty, and the fetches within the hour do not
    /// ask again.
    /// </summary>
    [Test]
    public async Task AProjectWithNoPipelineOnItsDefaultBranchIsAskedOnceAnHour()
    {
        var handler = MergeRequestsOnly()
            .Get(mainPipelines, "[]");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {mainPipelines}")).IsEqualTo(1);
    }

    static FakeHttpHandler MergeRequestsOnly() =>
        Handler()
            .Get(
                graph,
                """
                {"data":{"projects":{"nodes":[{"id":"gid://gitlab/Project/77","pipelines":{"nodes":[
                  {"id":"gid://gitlab/Ci::Pipeline/5000","iid":"119","status":"FAILED","ref":"refs/merge-requests/9/head","sha":"def456","createdAt":"2026-01-01T10:00:00Z","updatedAt":"2026-01-01T10:08:00Z","startedAt":"2026-01-01T10:00:20Z","finishedAt":"2026-01-01T10:08:00Z","user":{"name":"Simon"},"mergeRequest":{"iid":"9","sourceBranch":"feature","sourceProject":{"fullPath":"verify/diffengine","webUrl":"https://gitlab.com/verify/diffengine"}}}
                ]}}]}}}
                """);

    [Test]
    public async Task HistoryLimitIsSentAsUpdatedAfter()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("gitlab", handler)
            with
            {
                Since = new DateTimeOffset(2026, 8, 16, 0, 0, 0, TimeSpan.Zero)
            };
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(handler.Requests.Any(_ => _.Contains("updatedAfter") && _.Contains("2026-08-16T00"))).IsTrue();
    }

    [Test]
    public async Task GraphQLErrorsFallBackToRest()
    {
        var handler = Rest(Handler().Get(graph, """{"errors":[{"message":"Field 'startedAt' doesn't exist on type 'Pipeline'"}]}"""));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Select(_ => _.RunNumber)).IsEquivalentTo(["120", "119"]);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/pipelines?per_page=5"))).IsEqualTo(1);
    }

    [Test]
    public async Task AGraphQLAnswerThatIsAWebPageFallsBackToRest()
    {
        var handler = Rest(Handler().MapHtml("GET", graph, "<html>GitLab</html>"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Select(_ => _.RunNumber)).IsEquivalentTo(["120", "119"]);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/pipelines?per_page=5"))).IsEqualTo(1);
    }

    /// <summary>
    /// A server that refuses the query outright, as a GitLab without one of its fields does every
    /// time, is not asked again for an hour.
    /// </summary>
    [Test]
    public async Task GraphQLThatRefusedTheQueryIsNotAskedAgainForAnHour()
    {
        var handler = Rest(Handler().Get(graph, """{"errors":[{"message":"Field 'startedAt' doesn't exist on type 'Pipeline'"}]}"""));
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(handler.Requests.Count(_ => _.StartsWith($"GET {graph}", StringComparison.Ordinal))).IsEqualTo(1);
    }

    /// <summary>
    /// A query that ran and failed on the way, as one that timed out does, says nothing about the
    /// server. Taken for one without GraphQL, it sent the connection to REST for an hour.
    /// </summary>
    [Test]
    [Arguments("""{"data":null,"errors":[{"message":"Timeout on Query.projects","path":["projects"]}]}""")]
    [Arguments("""{"data":{"projects":{"nodes":[{"id":"gid://gitlab/Project/77","pipelines":null}]}},"errors":[{"message":"Timeout on Project.pipelines","path":["projects","nodes",0,"pipelines"]}]}""")]
    public async Task AGraphQLQueryThatRanIntoAnErrorFallsBackForThatPollOnly(string answer)
    {
        var handler = Rest(Handler().Get(graph, answer));
        var context = ProviderTestHelpers.Context("gitlab", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(builds.Select(_ => _.RunNumber)).IsEquivalentTo(["120", "119"]);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(handler.Requests.Count(_ => _.StartsWith($"GET {graph}", StringComparison.Ordinal))).IsEqualTo(2);
    }

    /// <summary>
    /// A GraphQL request that gets no answer fails the poll, as a REST one would, and the next
    /// asks GraphQL again. Taken for a server without GraphQL, one dropped connection sent the
    /// whole connection to REST for an hour.
    /// </summary>
    [Test]
    public async Task AGraphQLRequestThatGetsNoAnswerFailsThePollAndIsAskedAgain()
    {
        var handler = new GraphUnanswered();
        Rest(Handler(handler));
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await Assert.That(async () => await ProviderTestHelpers.DiscoverAndFetch("gitlab", context)).Throws<HttpRequestException>();
        handler.Down = false;
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        // The fork's branch, which only GraphQL names.
        await Assert.That(builds.Select(_ => _.Branch)).Contains("someone:main");
        await Assert.That(handler.Requests.Count(_ => _.Contains("/pipelines?per_page=5"))).IsEqualTo(0);
    }

    /// <summary>
    /// GraphQL requests that get no answer while <see cref="Down"/>, as a dropped connection gives
    /// none; the rest are canned.
    /// </summary>
    sealed class GraphUnanswered : FakeHttpHandler
    {
        public bool Down { get; set; } = true;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancel)
        {
            if (Down &&
                request.RequestUri!.ToString().StartsWith(graph, StringComparison.Ordinal))
            {
                throw new HttpRequestException(HttpRequestError.ConnectionError, "No connection could be made because the target machine actively refused it");
            }

            return base.SendAsync(request, cancel);
        }
    }

    const string refused = """{"errors":[{"message":"Field 'startedAt' doesn't exist on type 'Pipeline'"}]}""";

    const string mergeRequest = "https://gitlab.com/api/v4/projects/77/merge_requests/9";

    /// <summary>
    /// Over REST a merge request pipeline is shown on its source branch, as GraphQL shows it, by
    /// asking the merge request once. Shown as merge-requests/n, a connection that went from one
    /// to the other moved the row to another branch, and back again an hour later.
    /// </summary>
    [Test]
    public async Task AMergeRequestPipelineOverRestIsShownOnItsSourceBranch()
    {
        var handler = Rest(Handler().Get(graph, refused))
            .Get(mergeRequest, """{"iid":9,"state":"opened","source_branch":"feature","source_project_id":77}""");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        var build = (await ProviderTestHelpers.DiscoverAndFetch("gitlab", context)).Single(_ => _.RunNumber == "119");
        await Assert.That(build.Branch).IsEqualTo("feature");
        await Assert.That(build.BranchUrl).IsEqualTo("https://gitlab.com/verify/diffengine/-/tree/feature");
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {mergeRequest}")).IsEqualTo(1);
    }

    [Test]
    public async Task AMergeRequestFromAForkOverRestIsShownUnderTheForksNamespace()
    {
        var handler = Rest(Handler().Get(graph, refused))
            .Get(mergeRequest, """{"iid":9,"state":"opened","source_branch":"feature","source_project_id":88}""")
            .Get("https://gitlab.com/api/v4/projects/88", """{"id":88,"path_with_namespace":"someone/diffengine","web_url":"https://gitlab.com/someone/diffengine"}""");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        var build = builds.Single(_ => _.RunNumber == "119");
        await Assert.That(build.Branch).IsEqualTo("someone:feature");
        await Assert.That(build.BranchUrl).IsEqualTo("https://gitlab.com/someone/diffengine/-/tree/feature");
    }

    /// <summary>
    /// A merge request that cannot be read is shown as its own ref, as GraphQL shows one from a
    /// fork the token cannot see, and is not asked about again.
    /// </summary>
    [Test]
    public async Task AMergeRequestThatCannotBeReadOverRestIsShownAsItsRef()
    {
        var handler = Rest(Handler().Get(graph, refused));
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(builds.Single(_ => _.RunNumber == "119").Branch).IsEqualTo("merge-requests/9");
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {mergeRequest}")).IsEqualTo(1);
    }

    /// <summary>
    /// What GraphQL named a merge request's branch is kept for REST, which asks nothing more.
    /// </summary>
    [Test]
    public async Task AMergeRequestGraphQLNamedKeepsItsBranchOverRest()
    {
        var handler = Rest(Handler());
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        context.Memory.Set(GitLabProvider.graphFailed, DateTimeOffset.UtcNow);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(builds.Single(_ => _.RunNumber == "119").Branch).IsEqualTo("feature");
        await Assert.That(handler.Requests).DoesNotContain($"GET {mergeRequest}");
    }

    static DateTimeOffset retried = new(2026, 1, 1, 11, 30, 0, TimeSpan.Zero);

    /// <summary>
    /// A pipeline going again after it finished keeps its first run's created_at and started_at, so
    /// counted from those, one retried in the morning read as running since the night before.
    /// </summary>
    [Test]
    [Arguments("RUNNING")]
    [Arguments("WAITING_FOR_RESOURCE")]
    public async Task APipelineRetriedAfterItFinishedCountsFromTheRetry(string status)
    {
        var handler = Handler()
            .Get(
                graph,
                """
                {"data":{"projects":{"nodes":[{"id":"gid://gitlab/Project/77","pipelines":{"nodes":[
                  {"id":"gid://gitlab/Ci::Pipeline/5002","iid":"121","status":"STATUS","ref":"main","sha":"abc123","createdAt":"2026-01-01T01:00:00Z","updatedAt":"2026-01-01T11:30:00Z","startedAt":"2026-01-01T01:00:20Z","finishedAt":"2026-01-01T01:08:00Z","user":{"name":"Simon"}}
                ]}}]}}}
                """.Replace("STATUS", status));
        var build = (await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler))).Single();
        await Assert.That(build.Queued).IsEqualTo(retried);
        await Assert.That(build.Started).IsEqualTo(retried);
    }

    /// <summary>
    /// Over REST the finish that gives a retried pipeline away is only on its detail, which a live
    /// pipeline is asked for anyway.
    /// </summary>
    [Test]
    public async Task APipelineRetriedAfterItFinishedCountsFromTheRetryOverRest()
    {
        var handler = Handler()
            .Get(graph, """{"errors":[{"message":"Field 'startedAt' doesn't exist on type 'Pipeline'"}]}""")
            .Get(
                "https://gitlab.com/api/v4/projects/77/pipelines?per_page=5",
                """[{"id":5002,"iid":121,"project_id":77,"status":"running","source":"push","ref":"main","sha":"abc123","web_url":"https://gitlab.com/verify/diffengine/-/pipelines/5002","created_at":"2026-01-01T01:00:00Z","updated_at":"2026-01-01T11:30:00Z","name":"Fix"}]""")
            .Get(
                "https://gitlab.com/api/v4/projects/77/pipelines/5002",
                """{"id":5002,"iid":121,"status":"running","ref":"main","sha":"abc123","web_url":"https://gitlab.com/verify/diffengine/-/pipelines/5002","created_at":"2026-01-01T01:00:00Z","updated_at":"2026-01-01T11:30:00Z","started_at":"2026-01-01T01:00:20Z","finished_at":"2026-01-01T01:08:00Z","duration":480}""");
        var build = (await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler))).Single();
        await Assert.That(build.Queued).IsEqualTo(retried);
        await Assert.That(build.Started).IsEqualTo(retried);
    }

    [Test]
    public async Task AProjectLeftOutOfTheGraphQLAnswerIsFetchedOverRest()
    {
        var handler = Rest(Handler().Get(graph, """{"data":{"projects":{"nodes":[]}}}"""));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Count).IsEqualTo(2);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/pipelines?per_page=5"))).IsEqualTo(1);
    }

    [Test]
    public async Task ANullListOfProjectsIsFetchedOverRest()
    {
        // The schema allows null where a connection's nodes go, which covers no project.
        var handler = Rest(Handler().Get(graph, """{"data":{"projects":{"nodes":null}}}"""));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Count).IsEqualTo(2);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/pipelines?per_page=5"))).IsEqualTo(1);
    }

    [Test]
    public async Task AProjectWhoseListOfPipelinesIsNullHasNoneAndIsNotAskedAgainOverRest()
    {
        var handler = Handler()
            .Get(graph, """{"data":{"projects":{"nodes":[{"id":"gid://gitlab/Project/77","pipelines":{"nodes":null}}]}}}""")
            .Get(mainPipelines, "[]");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds).IsEmpty();
        await Assert.That(handler.Requests.Count(_ => _.Contains("/pipelines?per_page=5"))).IsEqualTo(0);
    }

    [Test]
    public async Task ProjectsAreAskedForFiftyAtATime()
    {
        var pipelines = Enumerable.Range(1, 51)
            .Select(_ => new Pipeline(_.ToString(), $"verify/p{_}", $"verify/p{_}", null, $"https://gitlab.com/verify/p{_}/-/pipelines"))
            .ToList();
        var nodes = string.Join(',', pipelines.Select(_ => $$$"""{"id":"gid://gitlab/Project/{{{_.Id}}}","pipelines":{"nodes":[]}}"""));
        var handler = new FakeHttpHandler().Get(graph, $$$$"""{"data":{"projects":{"nodes":[{{{{nodes}}}}]}}}""");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.Provider("gitlab").FetchBuilds(context, pipelines, 5, Cancel.None);
        await Assert.That(handler.Requests.Count).IsEqualTo(2);
        await Assert.That(handler.Requests.All(_ => _.StartsWith($"GET {graph}?query=", StringComparison.Ordinal))).IsTrue();
    }

    [Test]
    public async Task GraphQLThatFailedIsNotAskedAgainForAnHour()
    {
        // Asked every poll, a server without GraphQL paid a failed request before the REST ones.
        var handler = Rest(Handler().MapHtml("GET", graph, "<html>GitLab</html>"));
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(builds.Select(_ => _.RunNumber)).IsEquivalentTo(["120", "119"]);
        await Assert.That(handler.Requests.Count(_ => _.StartsWith($"GET {graph}", StringComparison.Ordinal))).IsEqualTo(1);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/pipelines?per_page=5"))).IsEqualTo(2);
    }

    [Test]
    public async Task ProjectsAreAskedForInIdOrder()
    {
        // In discovery order, most recently active first, a rediscovery that reordered the projects
        // changed the request's URL and lost the ETag cached for it.
        var pipelines = new[]
            {
                "9",
                "10",
                "2"
            }
            .Select(_ => new Pipeline(_, $"verify/p{_}", $"verify/p{_}", null, $"https://gitlab.com/verify/p{_}/-/pipelines"))
            .ToList();
        var nodes = string.Join(',', pipelines.Select(_ => $$$"""{"id":"gid://gitlab/Project/{{{_.Id}}}","pipelines":{"nodes":[]}}"""));
        var handler = new FakeHttpHandler().Get(graph, $$$$"""{"data":{"projects":{"nodes":[{{{{nodes}}}}]}}}""");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.Provider("gitlab").FetchBuilds(context, pipelines, 5, Cancel.None);
        await Assert.That(Uri.UnescapeDataString(handler.Requests.Single())).Contains("""ids:["gid://gitlab/Project/2","gid://gitlab/Project/9","gid://gitlab/Project/10"]""");
    }

    const string forbidden = """{"message":"403 Forbidden"}""";

    /// <summary>
    /// Project 78 beside the listed 77, with CI/CD turned off: the listing names it all the same,
    /// and its pipelines are refused whatever the user's role.
    /// </summary>
    static FakeHttpHandler WithCiTurnedOff(FakeHttpHandler handler) =>
        handler
            .Get(
                readerListing,
                """[{"id":77,"path_with_namespace":"verify/diffengine","web_url":"https://gitlab.com/verify/diffengine","default_branch":"main"},{"id":78,"path_with_namespace":"verify/docs","web_url":"https://gitlab.com/verify/docs","default_branch":"main"}]""")
            .Map("GET", "https://gitlab.com/api/v4/projects/78/pipelines", forbidden, HttpStatusCode.Forbidden);

    /// <summary>
    /// One project refusing its pipelines failed the fetch of every project, as the connection is
    /// one group, and showed it as needing a sign in. It has no builds, the rest are fetched, and its
    /// default branch is not asked for only to be refused again.
    /// </summary>
    [Test]
    public async Task AProjectThatRefusesItsPipelinesLeavesTheRestFetched()
    {
        var handler = WithCiTurnedOff(Rest(Handler().Get(graph, """{"data":{"projects":{"nodes":[]}}}""")));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Select(_ => $"{_.RepoName} {_.RunNumber}")).IsEquivalentTo(["verify/diffengine 120", "verify/diffengine 119"]);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/projects/78/pipelines"))).IsEqualTo(1);
    }

    /// <summary>
    /// GraphQL answers for a project with CI/CD turned off, with no pipelines, and then its default
    /// branch is asked for over REST and refused. That is none on the branch, not asked again within
    /// the hour, rather than the poll failing.
    /// </summary>
    [Test]
    public async Task AProjectGraphQLAnsweredForThatRefusesItsDefaultBranchIsAskedOnceAnHour()
    {
        var handler = WithCiTurnedOff(Handler())
            .Get(
                graph,
                """{"data":{"projects":{"nodes":[{"id":"gid://gitlab/Project/77","pipelines":{"nodes":[{"id":"gid://gitlab/Ci::Pipeline/5001","iid":"120","status":"SUCCESS","ref":"main","sha":"abc123","createdAt":"2026-01-01T11:55:00Z","updatedAt":"2026-01-01T11:56:00Z","startedAt":"2026-01-01T11:55:30Z","finishedAt":"2026-01-01T11:56:00Z","user":{"name":"Simon"}}]}},{"id":"gid://gitlab/Project/78","pipelines":null}]}}}""");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(builds.Select(_ => $"{_.RepoName} {_.RunNumber}")).IsEquivalentTo(["verify/diffengine 120"]);
        await Assert.That(handler.Requests.Count(_ => _ == "GET https://gitlab.com/api/v4/projects/78/pipelines?per_page=1&ref=main")).IsEqualTo(1);
    }

    /// <summary>
    /// Every project refusing, with none answered for, is the token's refusal rather than a
    /// project's, and is still thrown, so the connection asks for the sign in that would fix it.
    /// </summary>
    [Test]
    public async Task EveryProjectRefusingIsThrown()
    {
        var handler = Handler()
            .Get(graph, """{"data":{"projects":{"nodes":[]}}}""")
            .Map("GET", "https://gitlab.com/api/v4/projects/77/pipelines", forbidden, HttpStatusCode.Forbidden);
        var context = ProviderTestHelpers.Context("gitlab", handler);
        var exception = await Assert.That(async () => await ProviderTestHelpers.DiscoverAndFetch("gitlab", context)).Throws<AuthException>();
        await Assert.That(exception!.Status).IsEqualTo(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task RetryAndCancel()
    {
        var handler = Handler()
            .Map("POST", "https://gitlab.com/api/v4/projects/77/pipelines/5000/retry", "{}", HttpStatusCode.Created)
            .Map("POST", "https://gitlab.com/api/v4/projects/77/pipelines/5001/cancel", "{}");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        handler.Requests.Clear();
        var provider = ProviderTestHelpers.Provider("gitlab");
        await provider.Retry(context, builds.Single(_ => _.RunNumber == "119"), Cancel.None);
        await provider.Cancel(context, builds.Single(_ => _.RunNumber == "120"), Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  POST https://gitlab.com/api/v4/projects/77/pipelines/5000/retry,
                  POST https://gitlab.com/api/v4/projects/77/pipelines/5001/cancel
                ]
                """);
    }

    [Test]
    public async Task FetchLogLeavesOutJobsAllowedToFail()
    {
        var handler = Handler()
            .Get(
                "https://gitlab.com/api/v4/projects/77/pipelines/5000/jobs?scope[]=failed&per_page=100",
                """
                [
                  {"id":903,"name":"lint","stage":"test","status":"failed","allow_failure":true},
                  {"id":902,"name":"unit","stage":"test","status":"failed","allow_failure":false}
                ]
                """)
            .Get("https://gitlab.com/api/v4/projects/77/jobs/902/trace", "1 test failed\n");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        handler.Requests.Clear();
        var log = await ProviderTestHelpers.Provider("gitlab").FetchLog(context, builds.Single(_ => _.RunNumber == "119"), Cancel.None);
        await Assert.That(log).IsEqualTo("==> test / unit <==\n1 test failed");
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://gitlab.com/api/v4/projects/77/pipelines/5000/jobs?scope[]=failed&per_page=100,
                  GET https://gitlab.com/api/v4/projects/77/jobs/902/trace
                ]
                """);
    }

    /// <summary>
    /// The archives come from the same job listing the log reads, so a pipeline's artifacts cost
    /// one request and their sizes come free with it.
    /// </summary>
    [Test]
    public async Task ListArtifactsComesFromTheJobListing()
    {
        var handler = Handler()
            .Get(
                "https://gitlab.com/api/v4/projects/77/pipelines/5000/jobs?scope[]=failed&per_page=100",
                """
                [
                  {"id":903,"name":"lint","stage":"test","allow_failure":true,"artifacts_file":{"filename":"artifacts.zip","size":11}},
                  {"id":902,"name":"unit","stage":"test","allow_failure":false,"artifacts_file":{"filename":"artifacts.zip","size":2048}},
                  {"id":904,"name":"old","stage":"test","allow_failure":false,"artifacts_file":{"filename":"artifacts.zip","size":99},"artifacts_expire_at":"2020-01-01T00:00:00Z"},
                  {"id":905,"name":"nothing","stage":"test","allow_failure":false}
                ]
                """);
        var context = ProviderTestHelpers.Context("gitlab", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        handler.Requests.Clear();
        var artifacts = await ProviderTestHelpers.Provider("gitlab").ListArtifacts(context, builds.Single(_ => _.RunNumber == "119"), Cancel.None);
        await Verify(new
            {
                artifacts,
                handler.Requests
            })
            .Snapshot(
                """
                {
                  artifacts: [
                    {
                      Id: 902,
                      Name: unit-artifacts.zip,
                      Bytes: 2048
                    },
                    {
                      Id: 904,
                      Name: old-artifacts.zip,
                      Bytes: 99,
                      Unavailable: expired
                    }
                  ],
                  Requests: [
                    GET https://gitlab.com/api/v4/projects/77/pipelines/5000/jobs?scope[]=failed&per_page=100
                  ]
                }
                """);
    }

    [Test]
    public async Task DownloadAnArtifact()
    {
        var handler = Handler()
            .MapBytes("GET", "https://gitlab.com/api/v4/projects/77/jobs/902/artifacts", [80, 75, 5, 6]);
        var context = ProviderTestHelpers.Context("gitlab", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        handler.Requests.Clear();
        using var destination = new MemoryStream();
        var written = await ProviderTestHelpers.Provider("gitlab").DownloadArtifact(
            context,
            builds.Single(_ => _.RunNumber == "119"),
            new("902", "unit-artifacts.zip", 4),
            destination,
            ArtifactPlan.DefaultPerFile,
            Cancel.None);
        await Assert.That(written).IsEqualTo(4);
        await Assert.That(handler.Requests.Single()).IsEqualTo("GET https://gitlab.com/api/v4/projects/77/jobs/902/artifacts");
    }

    [Test]
    public async Task GroupScopeAndSelfHosted()
    {
        var handler = new FakeHttpHandler()
            .Get("https://gitlab.example.com/api/v4/groups/verify/projects?include_subgroups=true&min_access_level=20&simple=true&archived=false&order_by=last_activity_at&per_page=100", "[]")
            .Get("https://gitlab.example.com/api/v4/groups/verify/projects?include_subgroups=true&min_access_level=30&simple=true&archived=false&order_by=last_activity_at&per_page=100", "[]");
        var context = ProviderTestHelpers.Context("gitlab", handler, "https://gitlab.example.com/", scope: ("group", "verify"));
        await ProviderTestHelpers.Provider("gitlab").DiscoverPipelines(context, Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://gitlab.example.com/api/v4/groups/verify/projects?include_subgroups=true&min_access_level=20&simple=true&archived=false&order_by=last_activity_at&per_page=100,
                  GET https://gitlab.example.com/api/v4/groups/verify/projects?include_subgroups=true&min_access_level=30&simple=true&archived=false&order_by=last_activity_at&per_page=100
                ]
                """);
    }

    [Test]
    public async Task TokenGoesInThePrivateTokenHeader()
    {
        var handler = Signed();
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.Provider("gitlab").Test(context, Cancel.None);
        // The test's own requests and those asking what the token may do alike.
        await Assert.That(handler.RequestHeaders.Select(_ => _.GetValues("PRIVATE-TOKEN").Single()).Distinct()).IsEquivalentTo(["secret"]);
    }

    [Test]
    [Arguments(AuthMethod.Browser)]
    [Arguments(AuthMethod.Device)]
    public async Task ASignInsTokenGoesInTheAuthorizationHeader(AuthMethod method)
    {
        // GitLab finds an OAuth token only as a Bearer token, and looks for an access token in
        // PRIVATE-TOKEN, so a sign in's token there was refused on every request.
        var handler = Signed();
        var context = ProviderTestHelpers.Context("gitlab", handler, auth: method);
        await ProviderTestHelpers.Provider("gitlab").Test(context, Cancel.None);
        await Assert.That(handler.RequestHeaders.Select(_ => _.Authorization?.ToString() ?? "none").Distinct()).IsEquivalentTo(["Bearer secret"]);
        await Assert.That(handler.RequestHeaders.Any(_ => _.Contains("PRIVATE-TOKEN"))).IsFalse();
    }

    /// <summary>
    /// The user, and the listing a test reads to find whether the token may list projects.
    /// </summary>
    static FakeHttpHandler Signed() =>
        new FakeHttpHandler()
            .Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""")
            .Get(readerListing, "[]");

    static FakeHttpHandler Token(string token) =>
        Signed().Get("https://gitlab.com/api/v4/personal_access_tokens/self", token);

    [Test]
    [Arguments("""{"scopes":["api","read_user"],"granular":false}""", nameof(BuildAccess.Change))]
    [Arguments("""{"scopes":["read_api"]}""", nameof(BuildAccess.Watch))]
    [Arguments("""{"scopes":["read_user"]}""", nameof(BuildAccess.Unknown))]
    [Arguments("""{"scopes":[],"granular":true}""", nameof(BuildAccess.Unknown))]
    public async Task AnAccessTokenIsJudgedByItsScopes(string token, string expected)
    {
        var context = ProviderTestHelpers.Context("gitlab", Token(token));
        var access = await ProviderTestHelpers.Provider("gitlab").Access(context, Cancel.None);
        await Assert.That(access.ToString()).IsEqualTo(expected);
    }

    [Test]
    [Arguments("""{"resource_owner_id":1,"scope":["read_api","api"],"expires_in":7200,"application":{"uid":"app"},"created_at":1767268800}""", nameof(BuildAccess.Change))]
    [Arguments("""{"resource_owner_id":1,"scope":["read_api"],"expires_in":7200,"application":{"uid":"app"},"created_at":1767268800}""", nameof(BuildAccess.Watch))]
    [Arguments("""{"resource_owner_id":1,"scope":["read_user"],"expires_in":7200,"application":{"uid":"app"},"created_at":1767268800}""", nameof(BuildAccess.Unknown))]
    public async Task ASignInsTokenIsJudgedByItsTokenInfo(string info, string expected)
    {
        // personal_access_tokens/self refuses an OAuth token.
        var handler = new FakeHttpHandler()
            .Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""")
            .Get("https://gitlab.com/oauth/token/info", info);
        var context = ProviderTestHelpers.Context("gitlab", handler, auth: AuthMethod.Device);
        var access = await ProviderTestHelpers.Provider("gitlab").Access(context, Cancel.None);
        await Assert.That(access.ToString()).IsEqualTo(expected);
        await Verify(handler.Requests)
            .IgnoreParametersForVerified()
            .Snapshot(
                """
                [
                  GET https://gitlab.com/api/v4/user,
                  GET https://gitlab.com/oauth/token/info
                ]
                """);
    }

    [Test]
    public async Task TokenInfoIsAskedForUnderTheServersPath()
    {
        // GitLab served under a relative URL root serves its OAuth routes under it too.
        var handler = new FakeHttpHandler()
            .Get("https://example.com/gitlab/api/v4/user", """{"username":"simon"}""")
            .Get("https://example.com/gitlab/oauth/token/info", """{"scope":["api"]}""");
        var context = ProviderTestHelpers.Context("gitlab", handler, "https://example.com/gitlab", auth: AuthMethod.Browser);
        var access = await ProviderTestHelpers.Provider("gitlab").Access(context, Cancel.None);
        await Assert.That(access).IsEqualTo(BuildAccess.Change);
    }

    [Test]
    public async Task TheTestSaysASignInCanChangeBuilds()
    {
        var handler = Signed().Get("https://gitlab.com/oauth/token/info", """{"scope":["read_api","api"]}""");
        var context = ProviderTestHelpers.Context("gitlab", handler, auth: AuthMethod.Device);
        var result = await ProviderTestHelpers.Provider("gitlab").Test(context, Cancel.None);
        await Assert.That(result.Describe(ProviderDescriptors.GitLab)).IsEqualTo("Signed in as simon. The connection can watch and change builds");
    }

    [Test]
    public async Task AGitLabWithoutTheTokenRouteSaysNothing()
    {
        var handler = new FakeHttpHandler().Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""");
        var access = await ProviderTestHelpers.Provider("gitlab").Access(ProviderTestHelpers.Context("gitlab", handler), Cancel.None);
        await Assert.That(access).IsEqualTo(BuildAccess.Unknown);
    }

    [Test]
    public async Task TheTestSaysATokenCanOnlyWatch()
    {
        var context = ProviderTestHelpers.Context("gitlab", Token("""{"scopes":["read_api"]}"""));
        var result = await ProviderTestHelpers.Provider("gitlab").Test(context, Cancel.None);
        await Assert.That(result.Describe(ProviderDescriptors.GitLab))
            .IsEqualTo("Signed in as simon. The connection can watch builds but not change them. GitLab CI needs the api scope");
    }

    [Test]
    public async Task TheTestFailsATokenThatMayNotListProjects()
    {
        // read_user alone reads the user, and then every poll was refused.
        var handler = new FakeHttpHandler()
            .Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""")
            .Map("GET", readerListing, """{"error":"insufficient_scope","error_description":"The request requires higher privileges than provided by the access token.","scope":"api read_api"}""", HttpStatusCode.Forbidden);
        var result = await ProviderTestHelpers.Provider("gitlab").Test(ProviderTestHelpers.Context("gitlab", handler), Cancel.None);
        await Assert.That(result.Ok).IsFalse();
        await Assert.That(result.Describe(ProviderDescriptors.GitLab))
            .IsEqualTo("Signed in as simon, but the token may not list projects. It needs the read_api scope to watch builds, or api to also retry and cancel them");
    }

    [Test]
    public async Task AProjectWhereTheUserIsOnlyAReporterOffersNoRetryOrCancel()
    {
        var handler = Handler().Get(developerListing, "[]");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Count).IsEqualTo(3);
        await Assert.That(builds.Any(_ => _.CanRetry || _.CanCancel)).IsFalse();
    }

    [return: Json]
    static string Projects(int first, int count)
    {
        var projects = Enumerable.Range(first, count).Select(_ => $$"""{"id":{{_}},"path_with_namespace":"verify/p{{_}}","web_url":"https://gitlab.com/verify/p{{_}}"}""");
        return $"[{string.Join(',', projects)}]";
    }

    /// <summary>
    /// A project the user may change that the listing at Developer has on its second page, as one
    /// does past its hundredth. Read to its first page, it took the project for read only.
    /// </summary>
    [Test]
    public async Task AProjectOnALaterPageAtDeveloperIsNotReadOnly()
    {
        var handler = Handler()
            .Get(developerListing, Projects(1000, 100))
            .Get($"{developerListing}&page=2", """[{"id":77,"path_with_namespace":"verify/diffengine","web_url":"https://gitlab.com/verify/diffengine"}]""");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Single(_ => _.RunNumber == "119").CanRetry).IsTrue();
        await Assert.That(builds.Single(_ => _.RunNumber == "120").CanCancel).IsTrue();
        await Assert.That(handler.Requests).DoesNotContain($"GET {developerListing}&page=3");
    }

    /// <summary>
    /// A listing at Developer cut at its last page read can leave out a project the first listing
    /// has, so then none are read only.
    /// </summary>
    [Test]
    public async Task ADeveloperListingCutShortTakesNothingAway()
    {
        var handler = Handler().Get(developerListing, Projects(1000, 100));
        for (var page = 2; page <= 20; page++)
        {
            handler.Get($"{developerListing}&page={page}", Projects(1000 + (page - 1) * 100, 100));
        }

        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", ProviderTestHelpers.Context("gitlab", handler));
        await Assert.That(builds.Single(_ => _.RunNumber == "119").CanRetry).IsTrue();
        await Assert.That(handler.Requests).DoesNotContain($"GET {developerListing}&page=21");
    }

    /// <summary>
    /// A membership past a hundred projects. Read to its first page, discovery watched the hundred
    /// most recently active and nothing of the rest.
    /// </summary>
    [Test]
    public async Task DiscoveryReadsEveryPageOfProjects()
    {
        var handler = new FakeHttpHandler()
            .Get(readerListing, Projects(1000, 100))
            .Get($"{readerListing}&page=2", Projects(1100, 40))
            .Get(developerListing, "[]");
        var pipelines = await ProviderTestHelpers.Provider("gitlab").DiscoverPipelines(ProviderTestHelpers.Context("gitlab", handler), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(140);
        await Assert.That(handler.Requests).DoesNotContain($"GET {readerListing}&page=3");
    }

    [Test]
    public async Task AProjectListedOnTwoPagesIsDiscoveredOnce()
    {
        // Activity between two requests moves a project down a page.
        var handler = new FakeHttpHandler()
            .Get(readerListing, Projects(1000, 100))
            .Get($"{readerListing}&page=2", Projects(1099, 2))
            .Get(developerListing, "[]");
        var pipelines = await ProviderTestHelpers.Provider("gitlab").DiscoverPipelines(ProviderTestHelpers.Context("gitlab", handler), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(101);
    }

    [Test]
    public async Task DiscoveryStopsAtTwentyPages()
    {
        var handler = new FakeHttpHandler().Get(developerListing, "[]");
        handler.Get(readerListing, Projects(1000, 100));
        for (var page = 2; page <= 21; page++)
        {
            handler.Get($"{readerListing}&page={page}", Projects(1000 + (page - 1) * 100, 100));
        }

        var pipelines = await ProviderTestHelpers.Provider("gitlab").DiscoverPipelines(ProviderTestHelpers.Context("gitlab", handler), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(2000);
        await Assert.That(handler.Requests).DoesNotContain($"GET {readerListing}&page=21");
    }

    [Test]
    public async Task AnAdministratorIsNotNarrowedByRole()
    {
        var handler = Handler()
            .Get("https://gitlab.com/api/v4/user", """{"username":"root","is_admin":true}""")
            .Get(developerListing, "[]");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.Provider("gitlab").Access(context, Cancel.None);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(builds.Single(_ => _.RunNumber == "119").CanRetry).IsTrue();
        await Assert.That(handler.Requests).DoesNotContain($"GET {developerListing}");
    }

    [Test]
    public async Task AConnectionThatCanOnlyWatchIsNotListedAtDeveloper()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("gitlab", handler)
            with
            {
                Access = BuildAccess.Watch
            };
        await ProviderTestHelpers.Provider("gitlab").DiscoverPipelines(context, Cancel.None);
        await Assert.That(handler.Requests).DoesNotContain($"GET {developerListing}");
    }

    static Task<BranchFate> FateOf(FakeHttpHandler handler, string branch, string? mergeRequest = null, [Uri] string repository = "https://gitlab.com/group/sub/project", string? server = null) =>
        ProviderTestHelpers.Provider("gitlab").FateOf(ProviderTestHelpers.Context("gitlab", handler, server), new(repository, branch, mergeRequest), Cancel.None);

    const string project = "https://gitlab.com/api/v4/projects/group%2Fsub%2Fproject";

    /// <summary>
    /// A merge request is asked for its state, by the project's whole path.
    /// </summary>
    [Test]
    [Arguments("opened", BranchFate.Open)]
    [Arguments("locked", BranchFate.Open)]
    [Arguments("merged", BranchFate.Merged)]
    [Arguments("closed", BranchFate.Closed)]
    public async Task AMergeRequestIsAskedForItsState(string state, BranchFate fate)
    {
        var handler = new FakeHttpHandler()
            .Get($"{project}/merge_requests/7", $$"""{"iid":7,"state":"{{state}}"}""");
        await Assert.That(await FateOf(handler, "someone:fix", "7")).IsEqualTo(fate);
    }

    /// <summary>
    /// A branch is asked for with its slashes escaped, which GitLab wants of a branch name.
    /// </summary>
    [Test]
    public async Task ABranchStillThereIsOpen()
    {
        var handler = new FakeHttpHandler()
            .Get($"{project}/repository/branches/feature%2Fx", """{"name":"feature/x"}""");
        await Assert.That(await FateOf(handler, "feature/x")).IsEqualTo(BranchFate.Open);
    }

    [Test]
    public async Task ATagOfTheNameIsATag()
    {
        var handler = new FakeHttpHandler()
            .Get($"{project}/repository/tags/v1.0", """{"name":"v1.0"}""");
        await Assert.That(await FateOf(handler, "v1.0")).IsEqualTo(BranchFate.Tag);
    }

    /// <summary>
    /// GitLab answers a project the token cannot see with the same 404 as a missing branch, so the
    /// project is asked for before the branch is taken as deleted.
    /// </summary>
    [Test]
    public async Task NeitherBranchNorTagInAProjectItCanSeeIsDeleted()
    {
        var handler = new FakeHttpHandler()
            .Get(project, """{"id":3,"path_with_namespace":"group/sub/project"}""");
        await Assert.That(await FateOf(handler, "feature/x")).IsEqualTo(BranchFate.Deleted);
        await Assert.That(await FateOf(new(), "feature/x")).IsEqualTo(BranchFate.Unknown);
    }

    /// <summary>
    /// A server in a subdirectory has its projects there too, and is asked by the path under it.
    /// </summary>
    [Test]
    public async Task AServerInASubdirectoryIsAskedByThePathUnderIt()
    {
        var handler = new FakeHttpHandler()
            .Get("https://example.com/gitlab/api/v4/projects/group%2Fproject/merge_requests/3", """{"iid":3,"state":"merged"}""");
        await Assert.That(await FateOf(handler, "fix", "3", "https://example.com/gitlab/group/project", "https://example.com/gitlab")).IsEqualTo(BranchFate.Merged);
    }

    [Test]
    public async Task AFailedListingAtDeveloperKeepsWhatTheLastOneFound()
    {
        var handler = Handler().Get(developerListing, "[]");
        var context = ProviderTestHelpers.Context("gitlab", handler);
        await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        handler.Map("GET", developerListing, "boom", HttpStatusCode.InternalServerError);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("gitlab", context);
        await Assert.That(builds.Single(_ => _.RunNumber == "119").CanRetry).IsFalse();
    }
}
