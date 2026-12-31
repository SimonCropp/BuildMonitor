public class TravisProviderTests
{
    static FakeHttpHandler Handler() =>
        new FakeHttpHandler()
            .Get(
                "https://api.travis-ci.com/repos?repository.active=true&limit=100&sort_by=default_branch.last_build:desc",
                """
                {"repositories":[{"id":1,"slug":"VerifyTests/DiffEngine","default_branch":{"name":"main"}}]}
                """)
            .Get(
                "https://api.travis-ci.com/repo/VerifyTests%2FDiffEngine/builds?limit=5&sort_by=id:desc&include=build.commit",
                """
                {"builds":[
                  {"id":900,"number":"120","state":"started","started_at":"2026-01-01T11:55:00Z","finished_at":null,"event_type":"push","pull_request_number":null,"branch":{"name":"main"},"commit":{"sha":"abc","message":"Fix","author":{"name":"Simon"}}},
                  {"id":899,"number":"119","state":"failed","started_at":"2026-01-01T10:00:00Z","finished_at":"2026-01-01T10:10:00Z","event_type":"pull_request","pull_request_number":7,"branch":{"name":"main"},"commit":{"sha":"def","ref":"refs/pull/7/merge","message":"Feature","author":{"name":"Simon"}}}
                ]}
                """);

    [Test]
    public async Task DiscoverAndFetch()
    {
        var handler = Handler();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("travis", ProviderTestHelpers.Context("travis", handler));
        await Verify(new { builds, handler.Requests });
    }

    /// <summary>
    /// Travis CI Enterprise builds from a GitHub Enterprise server, and the only address on it that
    /// Travis gives is each commit's compare_url. Composed on github.com, a build's repository,
    /// branch and pull request links opened repositories github.com does not have.
    /// </summary>
    [Test]
    public async Task EnterpriseLinksAreOnTheHostTheCommitNames()
    {
        var handler = new FakeHttpHandler()
            .Get(
                "https://travis.example.com/api/repos?repository.active=true&limit=100&sort_by=default_branch.last_build:desc",
                """{"repositories":[{"id":1,"slug":"team/app","default_branch":{"name":"main"}}]}""")
            .Get(
                "https://travis.example.com/api/repo/team%2Fapp/builds?limit=5&sort_by=id:desc&include=build.commit",
                """
                {"builds":[
                  {"id":900,"number":"120","state":"passed","event_type":"push","branch":{"name":"main"},"commit":{"sha":"abc","compare_url":"https://github.example.com/team/app/compare/123...abc"}},
                  {"id":899,"number":"119","state":"failed","event_type":"pull_request","pull_request_number":7,"branch":{"name":"main"},"commit":{"sha":"def","compare_url":"https://github.example.com/team/app/pull/7"}},
                  {"id":898,"number":"118","state":"failed","event_type":"push","branch":{"name":"fix"},"commit":{"sha":"fed"}}
                ]}
                """);
        var context = ProviderTestHelpers.Context("travis", handler, "https://travis.example.com/api");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("travis", context);
        await Assert.That(builds.Select(_ => $"{_.RunNumber} {_.RepoUrl} {_.BranchUrl} {_.PullRequestUrl}")).IsEquivalentTo(
        [
            "120 https://github.example.com/team/app https://github.example.com/team/app/tree/main ",
            "119 https://github.example.com/team/app  https://github.example.com/team/app/pull/7",
            // No commit address says where an Enterprise server's repository is, and a guess of
            // github.com would open another repository of the name, or none.
            "118   "
        ]);
    }

    /// <summary>
    /// travis-ci.com builds Bitbucket, GitLab and Assembla repositories too. Composed as GitHub's,
    /// their links opened another repository of the name on github.com, or none.
    /// </summary>
    [Test]
    public async Task BitbucketAndGitLabLinksAreInTheirOwnForm()
    {
        var handler = new FakeHttpHandler()
            .Get(
                "https://api.travis-ci.com/repos?repository.active=true&limit=100&sort_by=default_branch.last_build:desc",
                """
                {"repositories":[
                  {"id":1,"slug":"team/bucket","vcs_type":"BitbucketRepository"},
                  {"id":2,"slug":"team/lab","vcs_type":"GitlabRepository"},
                  {"id":3,"slug":"team/space","vcs_type":"AssemblaRepository"}
                ]}
                """)
            .Get(
                "https://api.travis-ci.com/repo/team%2Fbucket/builds?limit=5&sort_by=id:desc&include=build.commit",
                """
                {"builds":[
                  {"id":10,"number":"10","state":"passed","event_type":"push","branch":{"name":"main"},"commit":{"sha":"a"}},
                  {"id":11,"number":"11","state":"failed","event_type":"pull_request","pull_request_number":4,"branch":{"name":"main"},"commit":{"sha":"b","compare_url":"https://bitbucket.org/team/bucket/pull-requests/4"}}
                ]}
                """)
            .Get(
                "https://api.travis-ci.com/repo/team%2Flab/builds?limit=5&sort_by=id:desc&include=build.commit",
                """
                {"builds":[
                  {"id":20,"number":"20","state":"passed","event_type":"push","branch":{"name":"main"},"commit":{"sha":"c"}},
                  {"id":21,"number":"21","state":"failed","event_type":"pull_request","pull_request_number":5,"branch":{"name":"main"},"commit":{"sha":"d"}}
                ]}
                """)
            .Get(
                "https://api.travis-ci.com/repo/team%2Fspace/builds?limit=5&sort_by=id:desc&include=build.commit",
                """{"builds":[{"id":30,"number":"30","state":"passed","event_type":"push","branch":{"name":"main"},"commit":{"sha":"e","compare_url":"https://app.assembla.com/spaces/team/git/compare/1...2"}}]}""");
        var context = ProviderTestHelpers.Context("travis", handler);
        var provider = ProviderTestHelpers.Provider("travis");
        var pipelines = await provider.DiscoverPipelines(context, Cancel.None);
        await Verify(pipelines.Select(_ => _.Url))
            .Snapshot(
                """
                [
                  https://app.travis-ci.com/bitbucket/team/bucket,
                  https://app.travis-ci.com/gitlab/team/lab,
                  https://app.travis-ci.com/assembla/team/space
                ]
                """);
        var builds = await provider.FetchBuilds(context, pipelines, 5, Cancel.None);
        await Assert.That(builds.Select(_ => $"{_.RunNumber} {_.RepoUrl} {_.BranchUrl} {_.PullRequestUrl}")).IsEquivalentTo(
        [
            "10 https://bitbucket.org/team/bucket https://bitbucket.org/team/bucket/branch/main ",
            "11 https://bitbucket.org/team/bucket  https://bitbucket.org/team/bucket/pull-requests/4",
            "20 https://gitlab.com/team/lab https://gitlab.com/team/lab/-/tree/main ",
            "21 https://gitlab.com/team/lab  https://gitlab.com/team/lab/-/merge_requests/5",
            // Assembla's pages are under an id Travis does not list.
            "30   "
        ]);
    }

    const string mainBuilds = "https://api.travis-ci.com/repo/VerifyTests%2FDiffEngine/builds?limit=1&sort_by=id:desc&branch.name=main&event_type=push,api,cron&include=build.commit";

    /// <summary>
    /// A window of pull requests asks for the newest build of main by branch and by every event
    /// but a pull request's: a pull request build's branch is the one it targets, so the branch
    /// alone would keep them.
    /// </summary>
    [Test]
    public async Task PullRequestsFillingTheWindowFetchTheDefaultBranchsNewestBuild()
    {
        var handler = PullRequestsOnly()
            .Get(
                mainBuilds,
                """{"builds":[{"id":880,"number":"110","state":"passed","started_at":"2025-12-31T10:00:00Z","finished_at":"2025-12-31T10:10:00Z","event_type":"push","pull_request_number":null,"branch":{"name":"main"},"commit":{"sha":"999","message":"Release","author":{"name":"Simon"}}}]}""");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("travis", ProviderTestHelpers.Context("travis", handler));
        await Assert.That(builds.Select(_ => $"{_.RunNumber} {_.Branch}")).IsEquivalentTo(["119 pull/7", "110 main"]);
    }

    [Test]
    public async Task ARepositoryWithNoBuildOnItsDefaultBranchIsAskedOnceAnHour()
    {
        var handler = PullRequestsOnly()
            .Get(mainBuilds, """{"builds":[]}""");
        var context = ProviderTestHelpers.Context("travis", handler);
        await ProviderTestHelpers.DiscoverAndFetch("travis", context);
        await ProviderTestHelpers.DiscoverAndFetch("travis", context);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {mainBuilds}")).IsEqualTo(1);
    }

    static FakeHttpHandler PullRequestsOnly() =>
        Handler()
            .Get(
                "https://api.travis-ci.com/repo/VerifyTests%2FDiffEngine/builds?limit=5&sort_by=id:desc&include=build.commit",
                """{"builds":[{"id":899,"number":"119","state":"failed","started_at":"2026-01-01T10:00:00Z","finished_at":"2026-01-01T10:10:00Z","event_type":"pull_request","pull_request_number":7,"branch":{"name":"main"},"commit":{"sha":"def","message":"Feature","author":{"name":"Simon"}}}]}""");

    [Test]
    public async Task RecentActivityReadsTheLastStartedBuildOfEachRepository()
    {
        const string url = "https://api.travis-ci.com/repos?repository.active=true&limit=100&sort_by=current_build:desc&include=repository.last_started_build";
        var handler = new FakeHttpHandler()
            .Get(url, """{"repositories":[{"id":1,"slug":"VerifyTests/DiffEngine","last_started_build":{"id":900,"number":"120","state":"started"}},{"id":2,"slug":"VerifyTests/Empty","last_started_build":null}]}""");
        var context = ProviderTestHelpers.Context("travis", handler);
        var activity = await ProviderTestHelpers.Provider("travis").RecentActivity(context, [], ImmutableDictionary<string, string>.Empty, Cancel.None);
        await Assert.That(activity!.Count).IsEqualTo(1);
        await Assert.That(activity["VerifyTests/DiffEngine"]).IsEqualTo("900|started");
        await Assert.That(handler.Requests.Single()).IsEqualTo($"GET {url}");
    }

    [Test]
    public async Task RetryAndCancel()
    {
        var handler = Handler()
            .Map("POST", "https://api.travis-ci.com/build/899/restart", "{}", HttpStatusCode.Accepted)
            .Map("POST", "https://api.travis-ci.com/build/900/cancel", "{}", HttpStatusCode.Accepted);
        var context = ProviderTestHelpers.Context("travis", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("travis", context);
        handler.Requests.Clear();
        var provider = ProviderTestHelpers.Provider("travis");
        await provider.Retry(context, builds.Single(_ => _.RunNumber == "119"), Cancel.None);
        await provider.Cancel(context, builds.Single(_ => _.RunNumber == "120"), Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  POST https://api.travis-ci.com/build/899/restart,
                  POST https://api.travis-ci.com/build/900/cancel
                ]
                """);
    }

    [Test]
    public async Task FetchLogOfTheFailedJobsNotAllowedToFail()
    {
        var handler = Handler()
            .Get(
                "https://api.travis-ci.com/build/899/jobs",
                """{"jobs":[{"id":5001,"number":"119.1","state":"passed","allow_failure":false},{"id":5002,"number":"119.2","state":"failed","allow_failure":false},{"id":5003,"number":"119.3","state":"errored","allow_failure":true}]}""")
            .Get("https://api.travis-ci.com/job/5002/log.txt", "The command \"npm test\" exited with 1.\n");
        var context = ProviderTestHelpers.Context("travis", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("travis", context);
        handler.Requests.Clear();
        var log = await ProviderTestHelpers.Provider("travis").FetchLog(context, builds.Single(_ => _.RunNumber == "119"), Cancel.None);
        await Assert.That(log).IsEqualTo("==> Job 119.2 <==\nThe command \"npm test\" exited with 1.");
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://api.travis-ci.com/build/899/jobs,
                  GET https://api.travis-ci.com/job/5002/log.txt
                ]
                """);
    }

    [Test]
    public async Task SendsTheVersionHeaderAndTokenScheme()
    {
        var handler = new FakeHttpHandler().Get("https://api.travis-ci.com/user", """{"login":"simon"}""");
        var context = ProviderTestHelpers.Context("travis", handler);
        await ProviderTestHelpers.Provider("travis").Test(context, Cancel.None);
        var headers = handler.RequestHeaders.Single();
        await Assert.That(headers.GetValues("Travis-API-Version").Single()).IsEqualTo("3");
        await Assert.That(headers.Authorization!.ToString()).IsEqualTo("token secret");
    }

    [Test]
    public async Task ABuildsPermissionsDecideRetryAndCancel()
    {
        // They are the checks a restart or a cancel of the build meets.
        var handler = Handler()
            .Get(
                "https://api.travis-ci.com/repo/VerifyTests%2FDiffEngine/builds?limit=5&sort_by=id:desc&include=build.commit",
                """
                {"builds":[
                  {"id":900,"number":"120","state":"started","branch":{"name":"main"},"@permissions":{"read":true,"cancel":false,"restart":false,"prioritize":false}},
                  {"id":899,"number":"119","state":"failed","branch":{"name":"feature"},"@permissions":{"read":true,"cancel":true,"restart":true,"prioritize":false}},
                  {"id":898,"number":"118","state":"errored","branch":{"name":"other"},"@permissions":{"read":true,"cancel":true,"restart":false,"prioritize":false}}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("travis", ProviderTestHelpers.Context("travis", handler));
        await Assert.That(builds.Single(_ => _.RunNumber == "120").CanCancel).IsFalse();
        await Assert.That(builds.Single(_ => _.RunNumber == "119").CanRetry).IsTrue();
        await Assert.That(builds.Single(_ => _.RunNumber == "118").CanRetry).IsFalse();
    }

    const string listing = "https://api.travis-ci.com/repos?repository.active=true&limit=100&sort_by=default_branch.last_build:desc";

    [return: Json]
    static string Repositories(int first, int count, bool last)
    {
        var repositories = string.Join(',', Enumerable.Range(first, count).Select(_ => $$"""{"id":{{_}},"slug":"team/r{{_}}"}"""));
        return $$"""{"@pagination":{"limit":100,"offset":{{first}},"is_last":{{last.ToString().ToLowerInvariant()}}},"repositories":[{{repositories}}]}""";
    }

    /// <summary>
    /// An account past a hundred active repositories. Read to its first page, discovery watched the
    /// hundred built most recently and nothing of the rest.
    /// </summary>
    [Test]
    public async Task DiscoveryReadsEveryPageOfRepositories()
    {
        var handler = new FakeHttpHandler()
            .Get(listing, Repositories(0, 100, false))
            .Get($"{listing}&offset=100", Repositories(100, 40, true));
        var pipelines = await ProviderTestHelpers.Provider("travis").DiscoverPipelines(ProviderTestHelpers.Context("travis", handler), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(140);
        await Assert.That(handler.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// A full page the pagination says is the last is not followed by a request for an empty one.
    /// </summary>
    [Test]
    public async Task AFullLastPageEndsTheListing()
    {
        var handler = new FakeHttpHandler().Get(listing, Repositories(0, 100, true));
        var pipelines = await ProviderTestHelpers.Provider("travis").DiscoverPipelines(ProviderTestHelpers.Context("travis", handler), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(100);
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
    }

    [Test]
    public async Task DiscoveryStopsAtTwentyPages()
    {
        var handler = new FakeHttpHandler().Get(listing, Repositories(0, 100, false));
        for (var page = 1; page <= 20; page++)
        {
            handler.Get($"{listing}&offset={page * 100}", Repositories(page * 100, 100, false));
        }

        var pipelines = await ProviderTestHelpers.Provider("travis").DiscoverPipelines(ProviderTestHelpers.Context("travis", handler), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(2000);
        await Assert.That(handler.Requests).DoesNotContain($"GET {listing}&offset=2000");
    }

    /// <summary>
    /// A build created, queued or restarted and not yet started has no start or finish, and Travis
    /// sends no time it was asked for. With none it ordered below the run before it on its branch,
    /// which went on heading the row as though nothing were queued.
    /// </summary>
    [Test]
    [Arguments("created")]
    [Arguments("queued")]
    [Arguments("received")]
    public async Task ABuildNotYetStartedIsQueuedAtItsLastChange(string state)
    {
        var handler = Handler()
            .Get(
                "https://api.travis-ci.com/repo/VerifyTests%2FDiffEngine/builds?limit=5&sort_by=id:desc&include=build.commit",
                $$$"""
                {"builds":[
                  {"id":901,"number":"121","state":"{{{state}}}","started_at":null,"finished_at":null,"updated_at":"2026-01-01T12:00:00Z","event_type":"push","branch":{"name":"main"}},
                  {"id":900,"number":"120","state":"passed","started_at":"2026-01-01T11:55:00Z","finished_at":"2026-01-01T11:58:00Z","updated_at":"2026-01-01T11:58:00Z","event_type":"push","branch":{"name":"main"}}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("travis", ProviderTestHelpers.Context("travis", handler));
        var queued = builds.Single(_ => _.RunNumber == "121");
        await Assert.That(queued.Queued).IsEqualTo(new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero));
        await Assert.That(builds.MaxBy(_ => _.Ordering)!.RunNumber).IsEqualTo("121");
        // A started one has its start, and its last change is no time it was asked for.
        await Assert.That(builds.Single(_ => _.RunNumber == "120").Queued).IsNull();
    }
}
