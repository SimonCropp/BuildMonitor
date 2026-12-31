public class AzureDevOpsProviderTests
{
    const string organization = "https://dev.azure.com/contoso";

    const string builds = $"{organization}/Web/_apis/build/builds?definitions=1,2&maxBuildsPerDefinition=5&queryOrder=queueTimeDescending&properties=TriggeredBy&api-version=7.1";

    static FakeHttpHandler Handler() =>
        new FakeHttpHandler()
            .Get(
                $"{organization}/_apis/projects?api-version=7.1&$top=100",
                """{"count":1,"value":[{"id":"p1","name":"Web"}]}""")
            .Get(
                $"{organization}/Web/_apis/pipelines?api-version=7.1",
                """{"count":2,"value":[{"id":1,"name":"CI","folder":"\\","_links":{"web":{"href":"https://dev.azure.com/contoso/Web/_build?definitionId=1"}}},{"id":2,"name":"Nightly","folder":"\\ops"}]}""")
            .Get(
                builds,
                """
                {"count":3,"value":[
                  {"id":301,"buildNumber":"20260101.3","status":"inProgress","result":null,"queueTime":"2026-01-01T11:50:00Z","startTime":"2026-01-01T11:51:00Z","sourceBranch":"refs/heads/main","sourceVersion":"abc123","reason":"individualCI","requestedFor":{"displayName":"Simon"},"definition":{"id":1,"name":"CI"},"repository":{"id":"r1","type":"TfsGit","name":"Web"},"triggerInfo":{"ci.message":"Fix"},"_links":{"web":{"href":"https://dev.azure.com/contoso/Web/_build/results?buildId=301"}}},
                  {"id":300,"buildNumber":"20260101.2","status":"completed","result":"failed","queueTime":"2026-01-01T10:50:00Z","startTime":"2026-01-01T10:51:00Z","finishTime":"2026-01-01T10:59:00Z","sourceBranch":"refs/pull/55/merge","sourceVersion":"def456","reason":"pullRequest","requestedFor":{"displayName":"Simon"},"definition":{"id":1,"name":"CI"},"repository":{"id":"VerifyTests/DiffEngine","type":"GitHub","name":"VerifyTests/DiffEngine"},"parameters":"{\"system.pullRequest.pullRequestNumber\":\"55\",\"system.pullRequest.sourceBranch\":\"feature\",\"system.pullRequest.targetBranch\":\"main\",\"system.pullRequest.isFork\":\"False\"}","triggerInfo":{"pr.sourceBranch":"feature","pr.number":"55","pr.isFork":"False"},"_links":{"web":{"href":"https://dev.azure.com/contoso/Web/_build/results?buildId=300"}}},
                  {"id":299,"buildNumber":"20260101.1","status":"completed","result":"succeeded","queueTime":"2026-01-01T10:40:00Z","startTime":"2026-01-01T10:41:00Z","finishTime":"2026-01-01T10:49:00Z","sourceBranch":"refs/pull/57/merge","sourceVersion":"a7fe96d","reason":"pullRequest","requestedFor":{"displayName":"Someone"},"definition":{"id":1,"name":"CI"},"repository":{"id":"VerifyTests/DiffEngine","type":"GitHub","name":"VerifyTests/DiffEngine"},"parameters":"{\"system.pullRequest.pullRequestNumber\":\"57\",\"system.pullRequest.sourceBranch\":\"main\",\"system.pullRequest.targetBranch\":\"main\",\"system.pullRequest.isFork\":\"True\"}","triggerInfo":{"pr.sourceBranch":"main","pr.number":"57","pr.isFork":"True"},"_links":{"web":{"href":"https://dev.azure.com/contoso/Web/_build/results?buildId=299"}}},
                  {"id":290,"buildNumber":"20251231.1","status":"completed","result":"succeeded","queueTime":"2025-12-31T01:00:00Z","startTime":"2025-12-31T01:01:00Z","finishTime":"2025-12-31T01:30:00Z","sourceBranch":"refs/heads/main","sourceVersion":"111","definition":{"id":2,"name":"Nightly"},"repository":{"id":"r1","type":"TfsGit","name":"Web"}}
                ]}
                """)
            // Nightly builds Web, an Azure Repos repository, and has no pull request build to say
            // which branch is its own, so the project's repositories are listed for it.
            .Get(
                $"{organization}/Web/_apis/git/repositories?api-version=7.1",
                """{"count":1,"value":[{"id":"r1","name":"Web","defaultBranch":"refs/heads/main","project":{"id":"p1","name":"Web"}}]}""");

    [Test]
    public async Task DiscoverAndFetch()
    {
        var handler = Handler();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso")));
        await Verify(new
        {
            builds,
            handler.Requests
        });
    }

    /// <summary>
    /// A folder stays out of the name unless another definition in the project has the same one,
    /// and is carried either way for the hover.
    /// </summary>
    [Test]
    public async Task AFolderNamesOnlyThePipelinesItTellsApart()
    {
        var handler = new FakeHttpHandler()
            .Get(
                $"{organization}/Web/_apis/pipelines?api-version=7.1",
                """{"count":4,"value":[{"id":1,"name":"CI","folder":"\\"},{"id":2,"name":"UI - Security","folder":"\\Security"},{"id":3,"name":"Nightly","folder":"\\Team"},{"id":4,"name":"nightly","folder":"\\Ops\\Jobs"}]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: [("organization", "contoso"), ("project", "Web")]);
        var pipelines = await ProviderTestHelpers.Provider("azure-devops").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Select(_ => $"{_.Name} ({_.Folder})"))
            .IsEquivalentTo(["CI ()", "UI - Security (Security)", "Team\\Nightly (Team)", "Ops\\Jobs\\nightly (Ops\\Jobs)"]);
    }

    const string mainBuilds =$"{organization}/Web/_apis/build/builds?definitions=1&branchName=refs%2Fheads%2Fmain&maxBuildsPerDefinition=1&queryOrder=queueTimeDescending&properties=TriggeredBy&api-version=7.1";

    /// <summary>
    /// CI's window is all pull requests, which target main, so its newest build of main is asked
    /// for by that ref, which leaves out the pull request builds targeting it.
    /// </summary>
    [Test]
    public async Task PullRequestsFillingTheWindowFetchTheDefaultBranchsNewestBuild()
    {
        var handler = PullRequestsOnly()
            .Get(
                mainBuilds,
                """{"count":1,"value":[{"id":280,"buildNumber":"20251230.1","status":"completed","result":"succeeded","queueTime":"2025-12-30T10:00:00Z","startTime":"2025-12-30T10:01:00Z","finishTime":"2025-12-30T10:09:00Z","sourceBranch":"refs/heads/main","sourceVersion":"999","definition":{"id":1,"name":"CI"},"repository":{"id":"VerifyTests/DiffEngine","type":"GitHub","name":"VerifyTests/DiffEngine"}}]}""");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso")));
        await Assert.That(builds.Where(_ => _.PipelineId == "Web/1").Select(_ => $"{_.RunNumber} {_.Branch} (default {_.DefaultBranch})"))
            .IsEquivalentTo(["20260101.2 feature (default main)", "20251230.1 main (default main)"]);
    }

    /// <summary>
    /// A default branch with no build on it answers empty, and the fetches within the hour do not
    /// ask again.
    /// </summary>
    [Test]
    public async Task ADefinitionWithNoBuildOnItsDefaultBranchIsAskedOnceAnHour()
    {
        var handler = PullRequestsOnly()
            .Get(mainBuilds, """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {mainBuilds}")).IsEqualTo(1);
    }

    static FakeHttpHandler PullRequestsOnly() =>
        Handler()
            .Get(
                builds,
                """
                {"count":1,"value":[
                  {"id":300,"buildNumber":"20260101.2","status":"completed","result":"failed","queueTime":"2026-01-01T10:50:00Z","startTime":"2026-01-01T10:51:00Z","finishTime":"2026-01-01T10:59:00Z","sourceBranch":"refs/pull/55/merge","sourceVersion":"def456","reason":"pullRequest","definition":{"id":1,"name":"CI"},"repository":{"id":"VerifyTests/DiffEngine","type":"GitHub","name":"VerifyTests/DiffEngine"},"parameters":"{\"system.pullRequest.sourceBranch\":\"feature\",\"system.pullRequest.targetBranch\":\"main\",\"system.pullRequest.isFork\":\"False\"}"}
                ]}
                """);

    const string portal = $"{organization}/Portal";

    const string portalRepositories = $"{portal}/_apis/git/repositories?api-version=7.1";

    const string azureRepos = """{"id":"8b1e2f40-6a4c-4d3e-9a51-2f0c7e1d9b11","type":"TfsGit","name":"PortalUI"}""";

    /// <summary>
    /// A project with one definition, whose window is <paramref name="runs"/>, newest first, and
    /// whose Azure Repos repository's default branch is master.
    /// </summary>
    static FakeHttpHandler Portal([Json] params string[] runs) =>
        new FakeHttpHandler()
            .Get(
                $"{portal}/_apis/pipelines?api-version=7.1",
                """{"count":1,"value":[{"id":7,"name":"PortalUI","folder":"\\"}]}""")
            .Get(
                $"{portal}/_apis/build/builds?definitions=7&maxBuildsPerDefinition=5&queryOrder=queueTimeDescending&properties=TriggeredBy&api-version=7.1",
                $$"""{"count":{{runs.Length}},"value":[{{string.Join(',', runs)}}]}""")
            .Get(
                portalRepositories,
                """{"count":2,"value":[{"id":"8b1e2f40-6a4c-4d3e-9a51-2f0c7e1d9b11","name":"PortalUI","defaultBranch":"refs/heads/master","project":{"id":"p2","name":"Portal"}},{"id":"0d9c4b7a-1e2f-4a3b-8c5d-6e7f8a9b0c1d","name":"Empty","project":{"id":"p2","name":"Portal"}}]}""");

    /// <summary>
    /// A build of a push, as the Individual CI trigger queues one.
    /// </summary>
    [return: Json]
    static string Push(int id, string result, string queued, string branch, string repository = azureRepos) =>
        $$"""{"id":{{id}},"buildNumber":"1.0.{{id}}","status":"completed","result":"{{result}}","queueTime":"{{queued}}","startTime":"{{queued}}","finishTime":"{{queued}}","sourceBranch":"refs/heads/{{branch}}","reason":"individualCI","definition":{"id":7,"name":"PortalUI"},"repository":{{repository}}}""";

    /// <summary>
    /// A definition that has only ever built pushes: master built and passed, then two pushes to a
    /// feature branch failed.
    /// </summary>
    [return: Json]
    static string[] PushesOnly(string repository = azureRepos) =>
    [
        Push(5370, "failed", "2026-12-20T03:10:00Z", "fix/1234-outcome-stage", repository),
        Push(5369, "failed", "2026-12-20T02:10:00Z", "fix/1234-outcome-stage", repository),
        Push(5368, "succeeded", "2026-12-19T23:00:00Z", "master", repository)
    ];

    static ProviderContext InPortal(FakeHttpHandler handler) =>
        ProviderTestHelpers.Context("azure-devops", handler, scope: [("organization", "contoso"), ("project", "Portal")]);

    /// <summary>
    /// A build of a tag pushed, whose source branch is the tag's whole ref.
    /// </summary>
    [return: Json]
    static string Tagged(int id, string result, string queued, string tag) =>
        Push(id, result, queued, tag).Replace($"refs/heads/{tag}", $"refs/tags/{tag}");

    /// <summary>
    /// A tag's build is named by the tag, as a branch's is by the branch, and links to the tag,
    /// which Azure Repos opens as version GT. Named by its whole ref, what became of it was asked for
    /// as heads/refs/tags/v1.0 and tags/refs/tags/v1.0, neither of which is there, and a tag's
    /// failed build lost its row as a deleted branch's.
    /// </summary>
    [Test]
    public async Task ATagsBuildIsNamedByTheTagAndAskedForAsOne()
    {
        const string refs = $"{portal}/_apis/git/repositories/PortalUI/refs";
        var handler = Portal([Tagged(5371, "failed", "2026-12-20T04:10:00Z", "v1.0"), ..PushesOnly()])
            .Get($"{refs}?filter=heads/v1.0&api-version=7.1", """{"value":[],"count":0}""")
            .Get($"{refs}?filter=tags/v1.0&api-version=7.1", """{"value":[{"name":"refs/tags/v1.0"}],"count":1}""");
        var context = InPortal(handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        var build = builds.Single(_ => _.RunNumber == "1.0.5371");
        await Assert.That(build.Branch).IsEqualTo("v1.0");
        await Assert.That(build.BranchUrl).IsEqualTo($"{portal}/_git/PortalUI?version=GTv1.0");
        var fate = await ProviderTestHelpers.Provider("azure-devops").FateOf(context, new(build.RepoUrl!, build.Branch!, build.PullRequestNumber), Cancel.None);
        await Assert.That(fate).IsEqualTo(BranchFate.Tag);
    }

    /// <summary>
    /// With no pull request build to say which branch is its own, a definition on an Azure Repos
    /// repository takes the repository's default branch. Its row is master's newest run, and the
    /// failing feature branch is a lane of its own rather than the pipeline failing.
    /// </summary>
    [Test]
    public async Task ADefinitionWithNoPullRequestBuildTakesItsRepositorysDefaultBranch()
    {
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", InPortal(Portal(PushesOnly())));
        await Assert.That(builds.Select(_ => $"{_.RunNumber} {_.Branch} (default {_.DefaultBranch})"))
            .IsEquivalentTo(
            [
                "1.0.5370 fix/1234-outcome-stage (default master)",
                "1.0.5369 fix/1234-outcome-stage (default master)",
                "1.0.5368 master (default master)"
            ]);
        var pipeline = BuildSelection.Select(builds, true, [], _ => true).Single();
        await Assert.That($"{pipeline.Head!.RunNumber} {pipeline.Head.Status}").IsEqualTo("1.0.5368 Succeeded");
        await Assert.That(pipeline.Lanes.Select(_ => $"{_.RunNumber} {_.Branch} {_.Status}"))
            .IsEquivalentTo(["1.0.5370 fix/1234-outcome-stage Failed"]);
    }

    /// <summary>
    /// The listing is remembered for an hour, so the next poll's fetch takes the branch from it
    /// rather than asking again.
    /// </summary>
    [Test]
    public async Task TheRepositoriesAreListedOnceAnHour()
    {
        var handler = Portal(PushesOnly());
        var context = InPortal(handler);
        await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(builds.All(_ => _.DefaultBranch == "master")).IsTrue();
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {portalRepositories}")).IsEqualTo(1);
    }

    /// <summary>
    /// A token without Code (Read) is refused the listing. The builds still arrive, the row is the
    /// newest run as it was before the listing was asked for, and the refusal is not asked again
    /// within the hour.
    /// </summary>
    [Test]
    public async Task ARefusedListingLeavesTheNewestRunAsTheRow()
    {
        var handler = Portal(PushesOnly())
            .Map(
                "GET",
                portalRepositories,
                """{"message":"TF400813: The user is not authorized to access this resource."}""",
                HttpStatusCode.Unauthorized);
        var context = InPortal(handler);
        await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(builds.All(_ => _.DefaultBranch is null)).IsTrue();
        await Assert.That(BuildSelection.Select(builds, true, [], _ => true).Single().Head!.RunNumber).IsEqualTo("1.0.5370");
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {portalRepositories}")).IsEqualTo(1);
    }

    /// <summary>
    /// A GitHub-backed definition's repository keeps the default branch it had when the pipeline
    /// was made, so it is not asked for, and the row stays the newest run.
    /// </summary>
    [Test]
    public async Task AGitHubDefinitionIsNotGivenItsRepositorysDefaultBranch()
    {
        var handler = Portal(PushesOnly("""{"id":"contoso/PortalUI","type":"GitHub","name":"contoso/PortalUI"}"""));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", InPortal(handler));
        await Assert.That(builds.All(_ => _.DefaultBranch is null)).IsTrue();
        await Assert.That(handler.Requests.Any(_ => _.Contains("_apis/git/repositories"))).IsFalse();
    }

    /// <summary>
    /// A pull request build is the witness first: a team whose pull requests target develop works
    /// on develop, whatever the repository's default branch, which is not even asked for.
    /// </summary>
    [Test]
    public async Task APullRequestBuildOutranksTheRepositorysDefaultBranch()
    {
        var pullRequest = $$"""{"id":5371,"buildNumber":"1.0.5371","status":"completed","result":"succeeded","queueTime":"2026-12-20T04:00:00Z","sourceBranch":"refs/pull/12/merge","reason":"pullRequest","definition":{"id":7,"name":"PortalUI"},"repository":{{azureRepos}},"parameters":"{\"system.pullRequest.sourceBranch\":\"refs/heads/feature\",\"system.pullRequest.targetBranch\":\"refs/heads/develop\"}"}""";
        var handler = Portal(
            pullRequest,
            Push(5370, "failed", "2026-12-20T03:10:00Z", "develop"),
            Push(5368, "succeeded", "2026-12-19T23:00:00Z", "master"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", InPortal(handler));
        await Assert.That(builds.All(_ => _.DefaultBranch == "develop")).IsTrue();
        await Assert.That(BuildSelection.Select(builds, true, [], _ => true).Single().Head!.RunNumber).IsEqualTo("1.0.5370");
        await Assert.That(handler.Requests.Any(_ => _.Contains("_apis/git/repositories"))).IsFalse();
    }

    [Test]
    public async Task AnExcludedProjectIsNeverListed()
    {
        // A project's definitions are a request of its own, so an excluded one is dropped before it
        // is paid for rather than after the poller has the pipelines.
        var handler = Handler();
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso")) with
        {
            Filters = [new(FilterKind.Exact, FilterTarget.Repo, "Web")]
        };
        var pipelines = await ProviderTestHelpers.Provider("azure-devops").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines).IsEmpty();
        await Assert.That(handler.Requests.Any(_ => _.Contains("_apis/pipelines"))).IsFalse();
    }

    [Test]
    public async Task HistoryLimitIsNotSentAsMinTime()
    {
        // minTime filters on queue time, so it would hide a build queued before the cutoff that is still running.
        var handler = Handler()
            .Get($"{organization}/Web/_apis/build/builds", """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"))
            with
            {
                Since = new DateTimeOffset(2026, 8, 16, 0, 0, 0, TimeSpan.Zero)
            };
        await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(handler.Requests.Any(_ => _.Contains("_apis/build/builds?definitions="))).IsTrue();
        await Assert.That(handler.Requests.Any(_ => _.Contains("_apis/build/builds?definitions=") && _.Contains("minTime"))).IsFalse();
    }

    /// <summary>
    /// One build queued by a service account, as an end to end suite is, carrying the property
    /// that names whoever the run is really for.
    /// </summary>
    static FakeHttpHandler Triggered(string properties) =>
        Handler()
            .Get(
                builds,
                $$"""
                  {"count":1,"value":[
                    {"id":301,"buildNumber":"20260101.3","status":"completed","result":"failed","queueTime":"2026-01-01T11:50:00Z","startTime":"2026-01-01T11:51:00Z","finishTime":"2026-01-01T11:59:00Z","sourceBranch":"refs/heads/main","requestedFor":{"displayName":"Build Service"},"definition":{"id":1,"name":"CI"},"properties":{{properties}}}
                  ]}
                  """);

    [Test]
    [Arguments("""{"TriggeredBy":{"$type":"System.String","$value":"Ada Lovelace"}}""")]
    [Arguments("""{"TriggeredBy":"Ada Lovelace"}""")]
    public async Task TriggeredByNamesTheAuthor(string properties)
    {
        var handler = Triggered(properties);
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var fetched = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(fetched.Single().Author).IsEqualTo("Ada Lovelace");
    }

    /// <summary>
    /// The property holds a name. An id is not one: shown, it would fill the author column with a
    /// guid that names nobody, so the row goes on naming whoever queued the build.
    /// </summary>
    [Test]
    public async Task AnIdInTriggeredByNamesTheRequester()
    {
        var handler = Triggered("""{"TriggeredBy":"e9d8e877-ffad-6366-81bf-b5db2947d44c"}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var fetched = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(fetched.Single().Author).IsEqualTo("Build Service");
    }

    /// <summary>
    /// The name of the property is whatever the pipeline that wrote it called it, so its case is
    /// not held against it.
    /// </summary>
    [Test]
    public async Task TheNameOfThePropertyIsMatchedWithoutCase()
    {
        var handler = Triggered("""{"triggeredby":"Ada Lovelace"}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var fetched = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(fetched.Single().Author).IsEqualTo("Ada Lovelace");
    }

    /// <summary>
    /// A property collection is whatever the service sends, and a shape that was not an object of
    /// strings failed the whole project's fetch, taking every row of it off the screen.
    /// </summary>
    [Test]
    [Arguments("{}")]
    [Arguments("[]")]
    [Arguments("null")]
    [Arguments("\"\"")]
    [Arguments("""{"TriggeredBy":null}""")]
    [Arguments("""{"TriggeredBy":123}""")]
    [Arguments("""{"TriggeredBy":["e9d8e877-ffad-6366-81bf-b5db2947d44c"]}""")]
    [Arguments("""{"TriggeredBy":{"$type":"System.Int32","$value":5}}""")]
    [Arguments("""{"TriggeredBy":"   "}""")]
    public async Task APropertyCollectionOfAnyShapeNamesTheRequester(string properties)
    {
        var handler = Triggered(properties);
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var fetched = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(fetched.Single().Author).IsEqualTo("Build Service");
    }

    /// <summary>
    /// The variables a build was queued with are JSON a pipeline wrote into a string, so nothing
    /// says they parse, or that the one wanted is text. Such a build is still fetched, and its
    /// branch comes from the trigger instead.
    /// </summary>
    [Test]
    [Arguments("\"\"")]
    [Arguments("\"not json\"")]
    [Arguments("\"[]\"")]
    [Arguments("\"{\\\"system.pullRequest.sourceBranch\\\":5}\"")]
    [Arguments("\"{\\\"system.pullRequest.sourceBranch\\\":\"")]
    [Arguments("null")]
    [Arguments("12")]
    [Arguments("""{"system.pullRequest.sourceBranch":"other"}""")]
    public async Task ParametersOfAnyShapeLeaveTheBranchToTheTrigger(string parameters)
    {
        var handler = Handler()
            .Get(
                builds,
                $$$"""
                  {"count":1,"value":[
                    {"id":300,"buildNumber":"20260101.2","status":"completed","result":"failed","queueTime":"2026-01-01T10:50:00Z","startTime":"2026-01-01T10:51:00Z","finishTime":"2026-01-01T10:59:00Z","sourceBranch":"refs/pull/55/merge","reason":"pullRequest","definition":{"id":1,"name":"CI"},"parameters":{{{parameters}}},"triggerInfo":{"pr.sourceBranch":"feature","pr.number":"55","pr.isFork":"False"}}
                  ]}
                  """);
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var fetched = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        await Assert.That(fetched.Single().Branch).IsEqualTo("feature");
    }

    static PollGroup Web() =>
        new("Web", [new("Web/1", "CI", "Web", "Web", "https://dev.azure.com/contoso/Web"), new("Web/2", "Nightly", "Web", "Web", "https://dev.azure.com/contoso/Web")]);

    [Test]
    public async Task TheFirstProbeAsksForTheNewestBuild()
    {
        var handler = new FakeHttpHandler()
            .Get($"{organization}/Web/_apis/build/builds", """{"count":1,"value":[{"id":301,"queueTime":"2026-01-01T11:50:00Z","definition":{"id":1}}]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var activity = await ProviderTestHelpers.Provider("azure-devops").RecentActivity(context, [Web()], ImmutableDictionary<string, string>.Empty, Cancel.None);
        await Assert.That(activity!["Web"]).IsEqualTo("2026-01-01T11:50:00.0000000+00:00");
        await Assert.That(handler.Requests.Single()).IsEqualTo($"GET {organization}/Web/_apis/build/builds?definitions=1,2&$top=1&queryOrder=queueTimeDescending&api-version=7.1");
    }

    [Test]
    public async Task ALaterProbeAsksOnlyForBuildsQueuedSince()
    {
        const string seen = "2026-01-01T11:50:00.0000000+00:00";
        var handler = new FakeHttpHandler()
            .Get($"{organization}/Web/_apis/build/builds", """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var activity = await ProviderTestHelpers.Provider("azure-devops").RecentActivity(context, [Web()], ImmutableDictionary<string, string>.Empty.Add("Web", seen), Cancel.None);
        await Assert.That(activity!["Web"]).IsEqualTo(seen);
        await Assert.That(handler.Requests.Single()).Contains("&minTime=2026-01-01T11");
    }

    [Test]
    public async Task ABuildQueuedSinceMovesTheToken()
    {
        var handler = new FakeHttpHandler()
            .Get($"{organization}/Web/_apis/build/builds", """{"count":1,"value":[{"id":302,"queueTime":"2026-01-01T11:58:00Z","definition":{"id":2}}]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var activity = await ProviderTestHelpers.Provider("azure-devops").RecentActivity(context, [Web()], ImmutableDictionary<string, string>.Empty.Add("Web", "2026-01-01T11:50:00.0000000+00:00"), Cancel.None);
        await Assert.That(activity!["Web"]).IsEqualTo("2026-01-01T11:58:00.0000000+00:00");
    }

    [Test]
    public async Task RetryAndCancel()
    {
        var handler = Handler()
            .Map("PATCH", $"{organization}/Web/_apis/build/builds/300?retry=true&api-version=7.1", "{}")
            .Map("PATCH", $"{organization}/Web/_apis/build/builds/301?api-version=7.1", "{}");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        handler.Requests.Clear();
        var provider = ProviderTestHelpers.Provider("azure-devops");
        await provider.Retry(context, builds.Single(_ => _.RunNumber == "20260101.2"), Cancel.None);
        await provider.Cancel(context, builds.Single(_ => _.RunNumber == "20260101.3"), Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  PATCH https://dev.azure.com/contoso/Web/_apis/build/builds/300?retry=true&api-version=7.1
                  {},
                  PATCH https://dev.azure.com/contoso/Web/_apis/build/builds/301?api-version=7.1
                  {"status":"cancelling"}
                ]
                """);
    }

    /// <summary>
    /// Azure DevOps documents no verb for its Run next, only the queue position as a field of the
    /// build that Update Build will take, so this pins the shape of the patch rather than a route.
    /// <para>
    /// On a handler of its own rather than the shared one: every other test here reads the same
    /// three builds, and a fourth in the list would move the fetch snapshot for the sake of one
    /// call.
    /// </para>
    /// </summary>
    [Test]
    public async Task RunNextMovesAQueuedBuildToTheFrontOfTheQueue()
    {
        var handler = Queued()
            .Map("PATCH", $"{organization}/Web/_apis/build/builds/302?api-version=7.1", "{}");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        handler.Requests.Clear();
        await ProviderTestHelpers.Provider("azure-devops").RunNext(context, builds.Single(_ => _.Status == BuildStatus.Queued), Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  PATCH https://dev.azure.com/contoso/Web/_apis/build/builds/302?api-version=7.1
                  {"queuePosition":1}
                ]
                """);
    }

    /// <summary>
    /// One build, waiting: notStarted is what Azure DevOps calls a run that has been queued and has
    /// not been given an agent.
    /// </summary>
    static FakeHttpHandler Queued() =>
        new FakeHttpHandler()
            .Get(
                $"{organization}/_apis/projects?api-version=7.1&$top=100",
                """{"count":1,"value":[{"id":"p1","name":"Web"}]}""")
            .Get(
                $"{organization}/Web/_apis/pipelines?api-version=7.1",
                """{"count":1,"value":[{"id":1,"name":"CI","folder":"\\"}]}""")
            .Get(
                $"{organization}/Web/_apis/build/builds",
                """
                {"count":1,"value":[
                  {"id":302,"buildNumber":"20260101.4","status":"notStarted","result":null,"queueTime":"2026-01-01T11:58:00Z","sourceBranch":"refs/heads/main","definition":{"id":1,"name":"CI"},"repository":{"id":"r1","type":"TfsGit","name":"Web"}}
                ]}
                """);

    [Test]
    public async Task FetchLogOfTheFailedTasksAsText()
    {
        var handler = Handler()
            .Get(
                $"{organization}/Web/_apis/build/builds/300/timeline?api-version=7.1",
                """
                {"records":[
                  {"id":"t2","parentId":"j1","type":"Task","name":"Test","result":"failed","log":{"id":5}},
                  {"id":"j1","parentId":"p1","type":"Job","name":"Build","result":"failed","log":{"id":3}},
                  {"id":"t1","parentId":"j1","type":"Task","name":"Checkout","result":"succeeded","log":{"id":4}},
                  {"id":"p1","type":"Phase","name":"Build","result":"failed"}
                ]}
                """)
            .Get($"{organization}/Web/_apis/build/builds/300/logs/5?api-version=7.1", "##[error]1 test failed\n");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        handler.Requests.Clear();
        var log = await ProviderTestHelpers.Provider("azure-devops").FetchLog(context, builds.Single(_ => _.RunNumber == "20260101.2"), Cancel.None);
        await Assert.That(log).IsEqualTo("==> Build / Test <==\n##[error]1 test failed");
        await Verify(new
        {
            accept = handler.RequestHeaders[^1].Accept.ToString(),
            requests = handler.Requests
        })
        .Snapshot(
            """
            {
              accept: text/plain,
              requests: [
                GET https://dev.azure.com/contoso/Web/_apis/build/builds/300/timeline?api-version=7.1,
                GET https://dev.azure.com/contoso/Web/_apis/build/builds/300/logs/5?api-version=7.1
              ]
            }
            """);
    }

    /// <summary>
    /// The size sits in a property the documented schema does not mention, so an artifact whose
    /// resource does not carry it is listed with no size rather than with a zero one.
    /// </summary>
    [Test]
    public async Task ListArtifactsReadsTheUndocumentedSize()
    {
        var handler = Handler()
            .Get(
                $"{organization}/Web/_apis/build/builds/300/artifacts?api-version=7.1",
                """
                {"count":2,"value":[
                  {"id":1,"name":"drop","resource":{"type":"Container","properties":{"artifactsize":"2048"}}},
                  {"id":2,"name":"logs","resource":{"type":"PipelineArtifact","properties":{}}}
                ]}
                """);
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        handler.Requests.Clear();
        var artifacts = await ProviderTestHelpers.Provider("azure-devops").ListArtifacts(context, builds.Single(_ => _.RunNumber == "20260101.2"), Cancel.None);
        await Verify(new
            {
                artifacts,
                handler.Requests
            })
            .Snapshot(
                $$"""
                  {
                    artifacts: [
                      {
                        Id: drop,
                        Name: drop.zip,
                        Bytes: 2048
                      },
                      {
                        Id: logs,
                        Name: logs.zip
                      }
                    ],
                    Requests: [
                      GET {{organization}}/Web/_apis/build/builds/300/artifacts?api-version=7.1
                    ]
                  }
                  """);
    }

    /// <summary>
    /// Through the connection's own address rather than the resource's downloadUrl, which points
    /// at a separate artifacts host where the handler drops the credential.
    /// </summary>
    [Test]
    public async Task DownloadAnArtifactAsAZip()
    {
        var handler = Handler()
            .MapBytes("GET", $"{organization}/Web/_apis/build/builds/300/artifacts?artifactName=drop&$format=zip&api-version=7.1", [.. "PK"u8]);
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        handler.Requests.Clear();
        using var destination = new MemoryStream();
        var written = await ProviderTestHelpers.Provider("azure-devops").DownloadArtifact(
            context,
            builds.Single(_ => _.RunNumber == "20260101.2"),
            new("drop", "drop.zip", 2),
            destination,
            ArtifactPlan.DefaultPerFile,
            Cancel.None);
        await Assert.That(written).IsEqualTo(2);
        await Assert.That(handler.Requests.Single()).IsEqualTo($"GET {organization}/Web/_apis/build/builds/300/artifacts?artifactName=drop&$format=zip&api-version=7.1");
    }

    [Test]
    public async Task AJobThatFailedWithNoFailedTaskGivesItsOwnLog()
    {
        var handler = Handler()
            .Get(
                $"{organization}/Web/_apis/build/builds/300/timeline?api-version=7.1",
                """{"records":[{"id":"j1","type":"Job","name":"Build","result":"failed","log":{"id":3}}]}""")
            .Get($"{organization}/Web/_apis/build/builds/300/logs/3?api-version=7.1", "The agent was lost\n");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        var log = await ProviderTestHelpers.Provider("azure-devops").FetchLog(context, builds.Single(_ => _.RunNumber == "20260101.2"), Cancel.None);
        await Assert.That(log).IsEqualTo("==> Build <==\nThe agent was lost");
    }

    /// <summary>
    /// A build that partially succeeded failed no task: the tasks that failed were allowed to, and
    /// are marked as succeeded with issues. Read for failed ones alone, its log was empty.
    /// </summary>
    [Test]
    public async Task APartiallySucceededBuildGivesTheLogsOfItsTasksWithIssues()
    {
        var handler = Handler()
            .Get(
                $"{organization}/Web/_apis/build/builds/300/timeline?api-version=7.1",
                """
                {"records":[
                  {"id":"t2","parentId":"j1","type":"Task","name":"Lint","result":"succeededWithIssues","log":{"id":5}},
                  {"id":"j1","parentId":"p1","type":"Job","name":"Build","result":"succeededWithIssues","log":{"id":3}},
                  {"id":"t1","parentId":"j1","type":"Task","name":"Checkout","result":"succeeded","log":{"id":4}},
                  {"id":"p1","type":"Phase","name":"Build","result":"succeededWithIssues"}
                ]}
                """)
            .Get($"{organization}/Web/_apis/build/builds/300/logs/5?api-version=7.1", "##[error]3 lint errors\n");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        var log = await ProviderTestHelpers.Provider("azure-devops").FetchLog(context, builds.Single(_ => _.RunNumber == "20260101.2"), Cancel.None);
        await Assert.That(log).IsEqualTo("==> Build / Lint <==\n##[error]3 lint errors");
    }

    /// <summary>
    /// Where a task failed, one that only has issues is not what failed the build, and is left out.
    /// </summary>
    [Test]
    public async Task AFailedTaskLeavesOutTheTasksWithIssues()
    {
        var handler = Handler()
            .Get(
                $"{organization}/Web/_apis/build/builds/300/timeline?api-version=7.1",
                """
                {"records":[
                  {"id":"t2","parentId":"j1","type":"Task","name":"Lint","result":"succeededWithIssues","log":{"id":5}},
                  {"id":"t3","parentId":"j1","type":"Task","name":"Test","result":"failed","log":{"id":6}},
                  {"id":"j1","type":"Job","name":"Build","result":"failed","log":{"id":3}}
                ]}
                """)
            .Get($"{organization}/Web/_apis/build/builds/300/logs/6?api-version=7.1", "##[error]1 test failed\n");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("azure-devops", context);
        var log = await ProviderTestHelpers.Provider("azure-devops").FetchLog(context, builds.Single(_ => _.RunNumber == "20260101.2"), Cancel.None);
        await Assert.That(log).IsEqualTo("==> Build / Test <==\n##[error]1 test failed");
    }

    const string projects = $"{organization}/_apis/projects?api-version=7.1&$top=100";

    [return: Json]
    static string Projects(int first, int count)
    {
        var listed = string.Join(',', Enumerable.Range(first, count).Select(_ => $$"""{"id":"p{{_}}","name":"P{{_}}"}"""));
        return $$"""{"count":{{count}},"value":[{{listed}}]}""";
    }

    /// <summary>
    /// An organization past a hundred projects. Read to its first page, discovery watched the first
    /// hundred and nothing of the rest.
    /// </summary>
    [Test]
    public async Task DiscoveryReadsEveryPageOfProjects()
    {
        var handler = new FakeHttpHandler()
            .Get(projects, Projects(1, 100))
            .Get($"{projects}&$skip=100", Projects(101, 40));
        for (var project = 1; project <= 140; project++)
        {
            handler.Get($"{organization}/P{project}/_apis/pipelines?api-version=7.1", $$"""{"count":1,"value":[{"id":{{project}},"name":"CI"}]}""");
        }

        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var pipelines = await ProviderTestHelpers.Provider("azure-devops").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(140);
        await Assert.That(handler.Requests).DoesNotContain($"GET {projects}&$skip=200");
    }

    [Test]
    public async Task TheTestCountsEveryPageOfProjects()
    {
        var handler = new FakeHttpHandler()
            .Get(projects, Projects(1, 100))
            .Get($"{projects}&$skip=100", Projects(101, 40));
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        var result = await ProviderTestHelpers.Provider("azure-devops").Test(context, Cancel.None);
        await Assert.That(result.Message).IsEqualTo("140 projects");
    }

    [Test]
    public async Task ProjectScopeSkipsProjectDiscovery()
    {
        var handler = new FakeHttpHandler()
            .Get($"{organization}/Web/_apis/pipelines?api-version=7.1", """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: [("organization", "contoso"), ("project", "Web")]);
        await ProviderTestHelpers.Provider("azure-devops").DiscoverPipelines(context, Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://dev.azure.com/contoso/Web/_apis/pipelines?api-version=7.1
                ]
                """);
    }

    [Test]
    public async Task PatUsesBasicWithEmptyUser()
    {
        var handler = new FakeHttpHandler().Get($"{organization}/_apis/projects?api-version=7.1&$top=100", """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso"));
        await ProviderTestHelpers.Provider("azure-devops").Test(context, Cancel.None);
        var expected = Convert.ToBase64String(":secret"u8.ToArray());
        await Assert.That(handler.RequestHeaders.Single().Authorization!.ToString()).IsEqualTo($"Basic {expected}");
    }

    [Test]
    [Arguments(AuthMethod.Browser)]
    [Arguments(AuthMethod.Device)]
    public async Task ASignInsTokenIsABearerToken(AuthMethod method)
    {
        // The way Microsoft's REST samples send a Microsoft Entra token.
        var handler = new FakeHttpHandler().Get($"{organization}/_apis/projects?api-version=7.1&$top=100", """{"count":0,"value":[]}""");
        var context = ProviderTestHelpers.Context("azure-devops", handler, auth: method, scope: ("organization", "contoso"));
        await ProviderTestHelpers.Provider("azure-devops").Test(context, Cancel.None);
        await Assert.That(handler.RequestHeaders.Single().Authorization!.ToString()).IsEqualTo("Bearer secret");
    }

    // With spaces, as the handler records a request: its Uri written out, which unescapes them.
    const string gitRepository = "https://dev.azure.com/contoso/Verify Tests/_apis/git/repositories/Diff Engine";

    /// <summary>
    /// An Azure Repos repository's address as the rows link it, with a space in each name.
    /// </summary>
    static Task<BranchFate> FateOf(FakeHttpHandler handler, string branch, string? pullRequest = null, [Uri] string repository = "https://dev.azure.com/contoso/Verify%20Tests/_git/Diff%20Engine") =>
        ProviderTestHelpers.Provider("azure-devops").FateOf(ProviderTestHelpers.Context("azure-devops", handler, scope: ("organization", "contoso")), new(repository, branch, pullRequest), Cancel.None);

    /// <summary>
    /// A pull request is asked for its status: completed is merged, abandoned closed.
    /// </summary>
    [Test]
    [Arguments("active", BranchFate.Open)]
    [Arguments("completed", BranchFate.Merged)]
    [Arguments("abandoned", BranchFate.Closed)]
    public async Task APullRequestIsAskedForItsStatus(string status, BranchFate fate)
    {
        var handler = new FakeHttpHandler()
            .Get($"{gitRepository}/pullrequests/31?api-version=7.1", $$"""{"pullRequestId":31,"status":"{{status}}"}""");
        await Assert.That(await FateOf(handler, "feature/x", "31")).IsEqualTo(fate);
    }

    /// <summary>
    /// The refs filter matches every ref that starts with it, so only the branch's own ref says it
    /// is still there.
    /// </summary>
    [Test]
    public async Task ABranchStillThereIsOpen()
    {
        var handler = new FakeHttpHandler()
            .Get($"{gitRepository}/refs?filter=heads/feature/x&api-version=7.1", """{"value":[{"name":"refs/heads/feature/x"},{"name":"refs/heads/feature/x-2"}],"count":2}""");
        await Assert.That(await FateOf(handler, "feature/x")).IsEqualTo(BranchFate.Open);
    }

    [Test]
    public async Task ATagOfTheNameIsATag()
    {
        var handler = new FakeHttpHandler()
            .Get($"{gitRepository}/refs?filter=heads/v1.0&api-version=7.1", """{"value":[],"count":0}""")
            .Get($"{gitRepository}/refs?filter=tags/v1.0&api-version=7.1", """{"value":[{"name":"refs/tags/v1.0"}],"count":1}""");
        await Assert.That(await FateOf(handler, "v1.0")).IsEqualTo(BranchFate.Tag);
    }

    /// <summary>
    /// No ref of the name, where another only starts with it, is a branch deleted; a repository the
    /// token cannot see is a 404, which says nothing.
    /// </summary>
    [Test]
    public async Task NoRefOfTheNameIsDeleted()
    {
        var handler = new FakeHttpHandler()
            .Get($"{gitRepository}/refs?filter=heads/fix&api-version=7.1", """{"value":[{"name":"refs/heads/fix-2"}],"count":1}""")
            .Get($"{gitRepository}/refs?filter=tags/fix&api-version=7.1", """{"value":[],"count":0}""");
        await Assert.That(await FateOf(handler, "fix")).IsEqualTo(BranchFate.Deleted);
        await Assert.That(await FateOf(new(), "fix")).IsEqualTo(BranchFate.Unknown);
    }

    /// <summary>
    /// A repository of another organization is not under this connection, and a GitHub repository
    /// is not asked here at all.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/fabrikam/Verify/_git/DiffEngine")]
    [Arguments("https://github.com/VerifyTests/DiffEngine")]
    public async Task ARepositoryElsewhereIsNotAsked([Uri] string repository)
    {
        var handler = new FakeHttpHandler();
        await Assert.That(await FateOf(handler, "fix", repository: repository)).IsEqualTo(BranchFate.Unknown);
        await Assert.That(handler.Requests).IsEmpty();
    }
}
