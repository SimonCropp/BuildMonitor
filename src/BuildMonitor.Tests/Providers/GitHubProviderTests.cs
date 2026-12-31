public class GitHubProviderTests
{
    static FakeHttpHandler Handler() =>
        new FakeHttpHandler()
            .Get(
                "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                """
                [
                  {"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z","default_branch":"main"},
                  {"full_name":"SimonCropp/Forked","html_url":"https://github.com/SimonCropp/Forked","archived":false,"disabled":false,"fork":true,"pushed_at":"2099-01-01T00:00:00Z"},
                  {"full_name":"VerifyTests/Old","html_url":"https://github.com/VerifyTests/Old","archived":false,"disabled":false,"pushed_at":"2000-01-01T00:00:00Z"},
                  {"full_name":"VerifyTests/Archived","html_url":"https://github.com/VerifyTests/Archived","archived":true,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z"}
                ]
                """)
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows?per_page=100",
                """
                {"total_count":2,"workflows":[
                  {"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"},
                  {"id":11,"name":"Old","path":".github/workflows/old.yml","state":"disabled_manually"}
                ]}
                """)
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"total_count":4,"workflow_runs":[
                  {"id":500,"workflow_id":10,"run_number":1234,"status":"in_progress","conclusion":null,"head_branch":"main","head_sha":"0123456789abcdef","display_title":"Fix the thing","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/500","created_at":"2026-01-01T11:56:00Z","updated_at":"2026-01-01T11:57:00Z","run_started_at":"2026-01-01T11:57:00Z","actor":{"login":"SimonCropp"},"head_commit":{"message":"Fix the thing\n\nDetails"},"head_repository":{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine"},"pull_requests":[]},
                  {"id":499,"workflow_id":10,"run_number":1233,"status":"completed","conclusion":"failure","head_branch":"feature","head_sha":"fedcba9876543210","display_title":"Feature","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:30Z","actor":{"login":"SimonCropp"},"head_commit":{"message":"Feature"},"head_repository":{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine"},"pull_requests":[{"number":42}]},
                  {"id":497,"workflow_id":10,"run_number":1232,"status":"completed","conclusion":"success","head_branch":"main","head_sha":"a7fe96d","display_title":"Use main","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/497","created_at":"2026-01-01T10:30:00Z","updated_at":"2026-01-01T10:35:00Z","run_started_at":"2026-01-01T10:30:30Z","actor":{"login":"someone"},"head_commit":{"message":"Use main"},"head_repository":{"full_name":"someone/DiffEngine","html_url":"https://github.com/someone/DiffEngine"},"pull_requests":[]},
                  {"id":498,"workflow_id":11,"run_number":7,"status":"completed","conclusion":"success","head_branch":"main","head_sha":"aaa","display_title":"Old","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/498","created_at":"2026-01-01T10:00:00Z","updated_at":"2026-01-01T10:05:00Z","run_started_at":"2026-01-01T10:00:00Z","pull_requests":[]}
                ]}
                """);

    [Test]
    public async Task DiscoverAndFetch()
    {
        var handler = Handler();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler));
        await Verify(new
        {
            builds,
            handler.Requests
        });
    }

    /// <summary>
    /// Two pull requests fill Test's share of a page of four, and its run of main comes third. It
    /// was in the response already, so it is kept past the cap rather than asked for again.
    /// </summary>
    [Test]
    public async Task ARunOnTheDefaultBranchPastTheCapIsKept()
    {
        var handler = TwoWorkflows()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=4",
                $$"""
                {"workflow_runs":[
                  {{Run(604, 10, "fix-b")}},
                  {{Run(603, 10, "fix-a")}},
                  {{Run(602, 10, "main")}},
                  {{Run(601, 12, "main")}}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler), perPipeline: 2);
        await Assert.That(builds.Select(_ => $"{_.PipelineName} {_.Branch}")).IsEquivalentTo(["Test fix-b", "Test fix-a", "Test main", "Docs main"]);
        await Assert.That(handler.Requests.Any(_ => _.Contains("/actions/workflows/10/runs"))).IsFalse();
    }

    /// <summary>
    /// A page with no run of main for a workflow asks that workflow for its runs on main, which a
    /// fork's main matches too, so that one is passed over for the repository's own.
    /// </summary>
    [Test]
    public async Task ADefaultBranchRunIsAskedOfTheWorkflowWhenThePageHasNone()
    {
        var handler = OneWorkflowOfPullRequests()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows/10/runs?branch=main&per_page=5",
                $$"""
                {"workflow_runs":[
                  {{Run(598, 10, "main", "someone/DiffEngine")}},
                  {{Run(590, 10, "main")}}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler));
        await Assert.That(builds.Select(_ => $"#{_.RunNumber} {_.Branch}")).IsEquivalentTo(["#1604 fix-b", "#1603 fix-a", "#1590 main"]);
    }

    /// <summary>
    /// A workflow with no run on main, as one only pull requests trigger has, costs its request once
    /// an hour rather than each poll.
    /// </summary>
    [Test]
    public async Task AWorkflowWithNoRunOnTheDefaultBranchIsAskedOnceAnHour()
    {
        const string asked = "GET https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows/10/runs?branch=main&per_page=5";
        var handler = OneWorkflowOfPullRequests()
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows/10/runs?branch=main&per_page=5", """{"workflow_runs":[]}""");
        var context = ProviderTestHelpers.Context("github", handler);
        await ProviderTestHelpers.DiscoverAndFetch("github", context);
        await ProviderTestHelpers.DiscoverAndFetch("github", context);
        await Assert.That(handler.Requests.Count(_ => _ == asked)).IsEqualTo(1);
    }

    static FakeHttpHandler Listing(string workflows) =>
        new FakeHttpHandler()
            .Get(
                "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                """[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z","default_branch":"main"}]""")
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows?per_page=100", workflows);

    static FakeHttpHandler TwoWorkflows() =>
        Listing(
            """
            {"workflows":[
              {"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"},
              {"id":12,"name":"Docs","path":".github/workflows/docs.yml","state":"active"}
            ]}
            """);

    static FakeHttpHandler OneWorkflowOfPullRequests() =>
        Listing("""{"workflows":[{"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"}]}""")
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                $$"""
                {"workflow_runs":[
                  {{Run(604, 10, "fix-b")}},
                  {{Run(603, 10, "fix-a")}}
                ]}
                """);

    /// <summary>
    /// A finished run, numbered after its id so each reads apart, newer for a higher id.
    /// </summary>
    [return: Json]
    static string Run(long id, long workflow, string branch, string repository = "VerifyTests/DiffEngine") =>
        $$"""
          {"id":{{id}},"workflow_id":{{workflow}},"run_number":{{id + 1000}},"status":"completed","conclusion":"success","head_branch":"{{branch}}","head_sha":"sha{{id}}","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/{{id}}","created_at":"2026-01-01T{{id / 60 % 24:00}}:{{id % 60:00}}:00Z","updated_at":"2026-01-01T{{id / 60 % 24:00}}:{{id % 60:00}}:30Z","run_started_at":"2026-01-01T{{id / 60 % 24:00}}:{{id % 60:00}}:00Z","head_repository":{"full_name":"{{repository}}","html_url":"https://github.com/{{repository}}"},"pull_requests":[]}
          """;

    [Test]
    public async Task DiscoveryListsWorkflowsOnlyForARepositoryPushedSince()
    {
        // Listing every repository's workflows each discovery cost a request a repository, which the
        // secondary limit counts even as a 304.
        const string listing = "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1";
        const string workflows = "GET https://api.github.com/repos/VerifyTests/DiffEngine/actions/workflows?per_page=100";
        var handler = Handler();
        var context = ProviderTestHelpers.Context("github", handler);
        var provider = ProviderTestHelpers.Provider("github");
        await provider.DiscoverPipelines(context, Cancel.None);
        var again = await provider.DiscoverPipelines(context, Cancel.None);
        await Assert.That(again.Single().Name).IsEqualTo("Test");
        await Assert.That(handler.Requests.Count(_ => _.StartsWith(workflows, StringComparison.Ordinal))).IsEqualTo(1);

        handler.Get(listing, """[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-02T00:00:00Z"}]""");
        await provider.DiscoverPipelines(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _.StartsWith(workflows, StringComparison.Ordinal))).IsEqualTo(2);
    }

    const string openPullRequests = "https://api.github.com/search/issues?q=is:pr+is:open+author:@me+archived:false&per_page=100";

    /// <summary>
    /// The user's pull request to a repository they neither own nor reach through an organization,
    /// from their fork. Its runs are in that repository, and only those on its branch from the fork
    /// are rows, not the repository's own nor another fork's branch of the same name. The pull
    /// request to a repository the listing has already is not asked about again.
    /// </summary>
    static FakeHttpHandler PullRequestToSomeoneElse() =>
        Handler()
            .Get(
                openPullRequests,
                """
                {"total_count":2,"items":[
                  {"number":42,"repository_url":"https://api.github.com/repos/VerifyTests/DiffEngine"},
                  {"number":12,"repository_url":"https://api.github.com/repos/EvotecIT/OfficeIMO"}
                ]}
                """)
            .Get(
                "https://api.github.com/repos/EvotecIT/OfficeIMO/pulls/12",
                """{"number":12,"state":"open","head":{"ref":"fix","sha":"sha702","repo":{"full_name":"SimonCropp/OfficeIMO","html_url":"https://github.com/SimonCropp/OfficeIMO"}}}""")
            .Get(
                "https://api.github.com/repos/EvotecIT/OfficeIMO/actions/workflows?per_page=100",
                """{"workflows":[{"id":30,"name":"Tests","path":".github/workflows/tests.yml","state":"active"}]}""")
            .Get(
                "https://api.github.com/repos/EvotecIT/OfficeIMO/actions/runs?branch=fix&event=pull_request&per_page=5",
                """
                {"workflow_runs":[
                  {"id":703,"workflow_id":30,"run_number":88,"status":"completed","conclusion":"failure","head_branch":"fix","head_sha":"sha703","html_url":"https://github.com/EvotecIT/OfficeIMO/actions/runs/703","created_at":"2026-01-01T12:00:00Z","updated_at":"2026-01-01T12:05:00Z","head_repository":{"full_name":"someone/OfficeIMO","html_url":"https://github.com/someone/OfficeIMO"},"pull_requests":[]},
                  {"id":702,"workflow_id":30,"run_number":87,"status":"completed","conclusion":"failure","head_branch":"fix","head_sha":"sha702","html_url":"https://github.com/EvotecIT/OfficeIMO/actions/runs/702","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","head_repository":{"full_name":"SimonCropp/OfficeIMO","html_url":"https://github.com/SimonCropp/OfficeIMO"},"pull_requests":[]}
                ]}
                """);

    [Test]
    public async Task APullRequestToSomeoneElsesRepositoryShowsItsRuns()
    {
        var handler = PullRequestToSomeoneElse();
        var context = ProviderTestHelpers.Context("github", handler) with
        {
            Access = BuildAccess.Change
        };
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        var build = builds.Single(_ => _.RepoName == "EvotecIT/OfficeIMO");
        await Assert.That(build.PipelineName).IsEqualTo("Tests");
        await Assert.That(build.RunNumber).IsEqualTo("87");
        await Assert.That(build.Branch).IsEqualTo("SimonCropp:fix");
        await Assert.That(build.Status).IsEqualTo(BuildStatus.Failed);
        await Assert.That(build.PullRequestNumber).IsEqualTo("12");
        await Assert.That(build.PullRequestUrl).IsEqualTo("https://github.com/EvotecIT/OfficeIMO/pull/12");
        await Assert.That(build.RepoUrl).IsEqualTo("https://github.com/EvotecIT/OfficeIMO");
        await Assert.That(build.DefaultBranch).IsNull();
        await Assert.That(build.CanRetry).IsFalse();
        await Assert.That(handler.Requests.Any(_ => _.Contains("DiffEngine/pulls/42"))).IsFalse();
    }

    /// <summary>
    /// Only what a pull request of the user's brought in is marked so, not a repository the listing
    /// has already, whose builds are its own however many pull requests the user has open there.
    /// </summary>
    [Test]
    public async Task OnlyARepositoryTheListingLeavesOutIsMarkedOwnPullRequestsOnly()
    {
        var context = ProviderTestHelpers.Context("github", PullRequestToSomeoneElse());
        var provider = ProviderTestHelpers.Provider("github");
        var pipelines = await provider.DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Where(_ => _.OwnPullRequestsOnly).Select(_ => _.RepoName)).IsEquivalentTo(["EvotecIT/OfficeIMO"]);
        await Assert.That(pipelines.Where(_ => !_.OwnPullRequestsOnly).Select(_ => _.RepoName)).IsEquivalentTo(["VerifyTests/DiffEngine"]);

        var builds = await provider.FetchBuilds(context, pipelines, 5, Cancel.None);
        await Assert.That(builds.Where(_ => _.OwnPullRequestsOnly).Select(_ => _.RepoName).Distinct()).IsEquivalentTo(["EvotecIT/OfficeIMO"]);
        await Assert.That(builds.Where(_ => !_.OwnPullRequestsOnly).Select(_ => _.RepoName).Distinct()).IsEquivalentTo(["VerifyTests/DiffEngine"]);
    }

    [Test]
    public async Task AFailedSearchKeepsThePullRequestsLastFound()
    {
        var handler = PullRequestToSomeoneElse();
        var context = ProviderTestHelpers.Context("github", handler);
        var provider = ProviderTestHelpers.Provider("github");
        await provider.DiscoverPipelines(context, Cancel.None);
        handler.Map("GET", openPullRequests, "{}", HttpStatusCode.InternalServerError);
        var pipelines = await provider.DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Select(_ => _.Id)).Contains("EvotecIT/OfficeIMO/30");
    }

    /// <summary>
    /// A 403 from the search says it is out of the token's reach, not that the token is dead, so
    /// the pull requests last found are kept as for any other failure. Thrown, it put the whole
    /// connection in need of a sign in that would change nothing.
    /// </summary>
    [Test]
    public async Task AForbiddenSearchKeepsThePullRequestsLastFound()
    {
        var handler = PullRequestToSomeoneElse();
        var context = ProviderTestHelpers.Context("github", handler);
        var provider = ProviderTestHelpers.Provider("github");
        await provider.DiscoverPipelines(context, Cancel.None);
        handler.Map("GET", openPullRequests, """{"message":"Resource not accessible by integration"}""", HttpStatusCode.Forbidden);
        var pipelines = await provider.DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Select(_ => _.Id)).Contains("EvotecIT/OfficeIMO/30");
    }

    /// <summary>
    /// A pull request in an organization that keeps the token out answers with a 403. It is left
    /// out, as one gone since the search is, and the user's own repositories are still discovered.
    /// </summary>
    [Test]
    public async Task AForbiddenPullRequestIsLeftOut()
    {
        var handler = PullRequestToSomeoneElse()
            .Map(
                "GET",
                "https://api.github.com/repos/EvotecIT/OfficeIMO/pulls/12",
                """{"message":"Although you appear to have the correct authorization credentials, the `EvotecIT` organization has enabled OAuth App access restrictions"}""",
                HttpStatusCode.Forbidden);
        var pipelines = await ProviderTestHelpers.Provider("github").DiscoverPipelines(ProviderTestHelpers.Context("github", handler), Cancel.None);
        await Assert.That(pipelines.Select(_ => _.Id)).IsEquivalentTo(["VerifyTests/DiffEngine/10"]);
    }

    /// <summary>
    /// A pull request's branch never changes, so one the search says has not been updated since
    /// the last discovery is not asked for it again, and one updated since is. Each discovery, ten
    /// minutes apart, asked every one of them anew.
    /// </summary>
    [Test]
    public async Task APullRequestNotUpdatedSinceIsNotAskedAgain()
    {
        const string asked = "GET https://api.github.com/repos/EvotecIT/OfficeIMO/pulls/12";
        var handler = PullRequestToSomeoneElse()
            .Get(openPullRequests, Search("2026-01-01T10:00:00Z"));
        var context = ProviderTestHelpers.Context("github", handler);
        var provider = ProviderTestHelpers.Provider("github");
        await provider.DiscoverPipelines(context, Cancel.None);
        var again = await provider.DiscoverPipelines(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == asked)).IsEqualTo(1);
        await Assert.That(again.Select(_ => _.Id)).Contains("EvotecIT/OfficeIMO/30");

        handler.Get(openPullRequests, Search("2026-01-01T11:00:00Z"));
        await provider.DiscoverPipelines(context, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == asked)).IsEqualTo(2);
    }

    [return: Json]
    static string Search(string updated) =>
        $$"""
          {"total_count":1,"items":[
            {"number":12,"repository_url":"https://api.github.com/repos/EvotecIT/OfficeIMO","updated_at":"{{updated}}"}
          ]}
          """;

    /// <summary>
    /// A push while the listing is paged moves a repository from a later page to one already
    /// read, so it arrives twice. It is discovered once: twice, its workflows were too, and the
    /// fetch of its builds failed on the duplicate.
    /// </summary>
    [Test]
    public async Task ARepositoryListedOnTwoPagesIsDiscoveredOnce()
    {
        var full = string.Join(
            ',',
            Enumerable.Range(0, 99)
                .Select(_ => $$"""{"full_name":"SimonCropp/Old{{_}}","html_url":"https://github.com/SimonCropp/Old{{_}}","archived":false,"disabled":false,"pushed_at":"2000-01-01T00:00:00Z"}"""));
        const string diffEngine = """{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z","default_branch":"main"}""";
        var handler = Handler()
            .Get("https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1", $"[{diffEngine},{full}]")
            .Get("https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=2", $"[{diffEngine}]");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler));
        var once = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", Handler()));
        await Assert.That(builds.Select(_ => _.RunNumber)).IsEquivalentTo(once.Select(_ => _.RunNumber));
        await Assert.That(handler.Requests.Count(_ => _.EndsWith("DiffEngine/actions/workflows?per_page=100", StringComparison.Ordinal))).IsEqualTo(1);
    }

    [Test]
    public async Task AConnectionForOneOwnerDoesNotSearchForPullRequests()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/orgs/VerifyTests/repos?per_page=100&sort=pushed&type=all&page=1", "[]");
        var context = ProviderTestHelpers.Context("github", handler, scope: ("owner", "VerifyTests"));
        await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        await Assert.That(handler.Requests.Any(_ => _.Contains("search/issues"))).IsFalse();
    }

    [Test]
    public async Task AnExcludedOrgIsNeverListed()
    {
        // What an org rule buys over the poller dropping the rows afterwards: the workflow listing
        // is a request a repository, which the secondary limit counts even as a 304.
        var handler = Handler();
        var context = ProviderTestHelpers.Context("github", handler) with
        {
            Filters = [new(FilterKind.Exact, FilterTarget.Org, "VerifyTests")]
        };
        var pipelines = await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines).IsEmpty();
        await Assert.That(handler.Requests.Any(_ => _.Contains("/actions/workflows"))).IsFalse();
    }

    [Test]
    public async Task HistoryLimitIsNotSentAsCreated()
    {
        // A run keeps its created_at through a re-run, so filtering on it would hide a run from
        // before the cutoff that is still running or was re-run since.
        var handler = Handler()
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs", """{"total_count":0,"workflow_runs":[]}""");
        var context = ProviderTestHelpers.Context("github", handler)
            with
            {
                Since = new DateTimeOffset(2026, 8, 16, 0, 0, 0, TimeSpan.Zero)
            };
        await ProviderTestHelpers.DiscoverAndFetch("github", context);
        await Assert.That(handler.Requests.Any(_ => _.Contains("/actions/runs?per_page=5"))).IsTrue();
        await Assert.That(handler.Requests.Any(_ => _.Contains("/actions/runs") && _.Contains("created="))).IsFalse();
    }

    [Test]
    public async Task SkippedRunsAreLeftOut()
    {
        // A run every job skipped did nothing, and as the newest it would stand in for the last run
        // that actually built something.
        var handler = Handler()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"total_count":2,"workflow_runs":[
                  {"id":501,"workflow_id":10,"run_number":1235,"status":"completed","conclusion":"skipped","head_branch":"merge-dependabot","head_sha":"abc","display_title":"Skipped","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/501","created_at":"2026-01-01T12:00:00Z","updated_at":"2026-01-01T12:00:10Z","run_started_at":"2026-01-01T12:00:00Z","pull_requests":[]},
                  {"id":499,"workflow_id":10,"run_number":1233,"status":"completed","conclusion":"failure","head_branch":"main","head_sha":"fedcba9876543210","display_title":"Feature","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:30Z","pull_requests":[]}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler));
        await Assert.That(builds.Select(_ => _.RunNumber)).IsEquivalentTo(["1233"]);
    }

    [Test]
    public async Task ARunWhosePullRequestsAreNullIsStillShown()
    {
        // The API's schema allows null where the list of pull requests goes, and reading the first
        // of a null list failed the whole fetch.
        var handler = Handler()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"total_count":1,"workflow_runs":[
                  {"id":499,"workflow_id":10,"run_number":1233,"status":"completed","conclusion":"failure","head_branch":"main","head_sha":"fedcba9876543210","display_title":"Feature","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:30Z","pull_requests":null}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler));
        await Assert.That(builds.Select(_ => _.RunNumber)).IsEquivalentTo(["1233"]);
        await Assert.That(builds[0].PullRequestNumber).IsNull();
    }

    [Test]
    public async Task ASkippedWorkflowRunRunHidesItsBranch()
    {
        // A workflow_run run is about the run that triggered it, one pull request's, so a failure
        // merging one closed since is not main broken, and the skipped run after it hides the row.
        var handler = Handler()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"total_count":2,"workflow_runs":[
                  {"id":501,"workflow_id":10,"run_number":1235,"event":"workflow_run","status":"completed","conclusion":"skipped","head_branch":"main","head_sha":"abc","display_title":"Skipped","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/501","created_at":"2026-01-01T12:00:00Z","updated_at":"2026-01-01T12:00:10Z","run_started_at":"2026-01-01T12:00:00Z","pull_requests":[]},
                  {"id":499,"workflow_id":10,"run_number":1233,"event":"workflow_run","status":"completed","conclusion":"failure","head_branch":"main","head_sha":"fedcba9876543210","display_title":"Feature","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/499","created_at":"2026-01-01T11:00:00Z","updated_at":"2026-01-01T11:05:00Z","run_started_at":"2026-01-01T11:00:30Z","pull_requests":[]}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler));
        await Assert.That(builds).IsEmpty();
    }

    [Test]
    public async Task ARerunIsQueuedFromItsRetry()
    {
        // A re-run keeps the run's created_at, so counted from that, a run retried in the morning
        // read as queued since its first run the night before.
        var handler = Handler()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"total_count":1,"workflow_runs":[
                  {"id":499,"workflow_id":10,"run_number":1233,"run_attempt":2,"status":"queued","conclusion":null,"head_branch":"main","head_sha":"fedcba9876543210","display_title":"Feature","html_url":"https://github.com/VerifyTests/DiffEngine/actions/runs/499","created_at":"2026-01-01T01:00:00Z","updated_at":"2026-01-01T11:30:05Z","run_started_at":"2026-01-01T11:30:00Z","pull_requests":[]}
                ]}
                """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", ProviderTestHelpers.Context("github", handler));
        await Assert.That(builds.Single().Queued).IsEqualTo(new DateTimeOffset(2026, 1, 1, 11, 30, 0, TimeSpan.Zero));
    }

    [Test]
    public async Task ForksAndCollaborationsAreDiscoveredWhenAskedFor()
    {
        var handler = new FakeHttpHandler()
            .Get(
                "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,collaborator,organization_member&page=1",
                """[{"full_name":"SimonCropp/Forked","html_url":"https://github.com/SimonCropp/Forked","archived":false,"disabled":false,"fork":true,"pushed_at":"2099-01-01T00:00:00Z"}]""")
            .Get(
                "https://api.github.com/repos/SimonCropp/Forked/actions/workflows?per_page=100",
                """{"total_count":1,"workflows":[{"id":1,"name":"Test","path":".github/workflows/test.yml","state":"active"}]}""");
        var context = ProviderTestHelpers.Context("github", handler) with
        {
            ShowForksAndCollaborations = true
        };
        var pipelines = await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Single().RepoName).IsEqualTo("SimonCropp/Forked");
    }

    [Test]
    public async Task RetryOfAFailureRerunsFailedJobs()
    {
        var handler = Handler()
            .Map("POST", "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/499/rerun-failed-jobs", "", HttpStatusCode.Created);
        var context = ProviderTestHelpers.Context("github", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        handler.Requests.Clear();
        await ProviderTestHelpers.Provider("github").Retry(context, builds.Single(_ => _.RunNumber == "1233"), Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  POST https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/499/rerun-failed-jobs
                ]
                """);
    }

    [Test]
    public async Task CancelARun()
    {
        var handler = Handler()
            .Map("POST", "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/500/cancel", "", HttpStatusCode.Accepted);
        var context = ProviderTestHelpers.Context("github", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        handler.Requests.Clear();
        await ProviderTestHelpers.Provider("github").Cancel(context, builds.Single(_ => _.RunNumber == "1234"), Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  POST https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/500/cancel
                ]
                """);
    }

    [Test]
    public async Task FetchLogOfTheJobsThatFailedOrTimedOut()
    {
        var handler = Handler()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/499/jobs?filter=latest&per_page=100&page=1",
                """
                {"total_count":3,"jobs":[
                  {"id":71,"name":"build (ubuntu-latest)","conclusion":"success"},
                  {"id":72,"name":"build (windows-latest)","conclusion":"failure"},
                  {"id":73,"name":"docs","conclusion":"timed_out"}
                ]}
                """)
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/jobs/72/logs", "error CS1002: ; expected\n")
            .Get("https://api.github.com/repos/VerifyTests/DiffEngine/actions/jobs/73/logs", "The job has exceeded the maximum execution time\n");
        var context = ProviderTestHelpers.Context("github", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        handler.Requests.Clear();
        var log = await ProviderTestHelpers.Provider("github").FetchLog(context, builds.Single(_ => _.RunNumber == "1233"), Cancel.None);
        await Assert.That(log).IsEqualTo("==> build (windows-latest) <==\nerror CS1002: ; expected\n\n==> docs <==\nThe job has exceeded the maximum execution time");
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/499/jobs?filter=latest&per_page=100&page=1,
                  GET https://api.github.com/repos/VerifyTests/DiffEngine/actions/jobs/72/logs,
                  GET https://api.github.com/repos/VerifyTests/DiffEngine/actions/jobs/73/logs
                ]
                """);
    }

    [Test]
    public async Task ListArtifactsOfARun()
    {
        var handler = Handler()
            .Get(
                "https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/499/artifacts?per_page=100&page=1",
                """
                {"total_count":3,"artifacts":[
                  {"id":81,"name":"test-results","size_in_bytes":2048,"expired":false},
                  {"id":82,"name":"coverage","size_in_bytes":4096,"expired":false},
                  {"id":83,"name":"old-logs","size_in_bytes":512,"expired":true}
                ]}
                """);
        var context = ProviderTestHelpers.Context("github", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        handler.Requests.Clear();
        var artifacts = await ProviderTestHelpers.Provider("github").ListArtifacts(context, builds.Single(_ => _.RunNumber == "1233"), Cancel.None);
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
                      Id: 81,
                      Name: test-results.zip,
                      Bytes: 2048
                    },
                    {
                      Id: 82,
                      Name: coverage.zip,
                      Bytes: 4096
                    },
                    {
                      Id: 83,
                      Name: old-logs.zip,
                      Bytes: 512,
                      Unavailable: expired
                    }
                  ],
                  Requests: [
                    GET https://api.github.com/repos/VerifyTests/DiffEngine/actions/runs/499/artifacts?per_page=100&page=1
                  ]
                }
                """);
    }

    [Test]
    public async Task DownloadAnArtifact()
    {
        var handler = Handler()
            .MapBytes("GET", "https://api.github.com/repos/VerifyTests/DiffEngine/actions/artifacts/81/zip", [80, 75, 3, 4]);
        var context = ProviderTestHelpers.Context("github", handler);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        handler.Requests.Clear();
        handler.RequestHeaders.Clear();
        using var destination = new MemoryStream();
        var written = await ProviderTestHelpers.Provider("github").DownloadArtifact(
            context,
            builds.Single(_ => _.RunNumber == "1233"),
            new("81", "test-results.zip", 4),
            destination,
            ArtifactPlan.DefaultPerFile,
            Cancel.None);
        await Assert.That(written).IsEqualTo(4);
        await Assert.That(destination.ToArray()).IsEquivalentTo(new byte[]
        {
            80,
            75,
            3,
            4
        });
        // Anything, so the redirect to blob storage is not refused over a content type.
        await Assert.That(handler.RequestHeaders.Single().Accept.ToString()).IsEqualTo("*/*");
        await Assert.That(handler.Requests).IsEquivalentTo(["GET https://api.github.com/repos/VerifyTests/DiffEngine/actions/artifacts/81/zip"]);
    }

    [Test]
    public async Task OwnerScopeUsesTheOrganization()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/orgs/VerifyTests/repos?per_page=100&sort=pushed&type=all&page=1", "[]");
        var context = ProviderTestHelpers.Context("github", handler, scope: ("owner", "VerifyTests"));
        var pipelines = await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines).IsEmpty();
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://api.github.com/orgs/VerifyTests/repos?per_page=100&sort=pushed&type=all&page=1
                ]
                """);
    }

    const string noSuchOrganization = "https://api.github.com/orgs/SimonCropp/repos?per_page=100&sort=pushed&type=all&page=1";

    const string usersRepositories = "https://api.github.com/users/SimonCropp/repos?per_page=100&sort=pushed&page=1";

    const string ownRepositories = "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner&page=1";

    /// <summary>
    /// An owner that is no organization, signed in as <paramref name="login"/>.
    /// </summary>
    static FakeHttpHandler OwnedByAUser(string login) =>
        new FakeHttpHandler()
            .Map("GET", noSuchOrganization, "{}", HttpStatusCode.NotFound)
            .Get("https://api.github.com/user", $$"""{"login":"{{login}}"}""");

    [Test]
    public async Task OwnerFallsBackToAUser()
    {
        var handler = OwnedByAUser("someone")
            .Get(usersRepositories, "[]");
        var context = ProviderTestHelpers.Context("github", handler, scope: ("owner", "SimonCropp"));
        await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://api.github.com/orgs/SimonCropp/repos?per_page=100&sort=pushed&type=all&page=1,
                  GET https://api.github.com/user,
                  GET https://api.github.com/users/SimonCropp/repos?per_page=100&sort=pushed&page=1
                ]
                """);
    }

    /// <summary>
    /// A user's listing holds their public repositories only, so a connection naming the signed in
    /// user watched none of their private ones. Theirs come from their own listing, which holds
    /// both, and the name is matched without case, as GitHub matches it.
    /// </summary>
    [Test]
    public async Task AnOwnerThatIsTheSignedInUserListsTheirPrivateRepositoriesToo()
    {
        var handler = OwnedByAUser("simoncropp")
            .Get(ownRepositories, """[{"full_name":"SimonCropp/Private","html_url":"https://github.com/SimonCropp/Private","private":true,"archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z","default_branch":"main"}]""")
            .Get("https://api.github.com/repos/SimonCropp/Private/actions/workflows?per_page=100", """{"total_count":1,"workflows":[{"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"}]}""");
        var context = ProviderTestHelpers.Context("github", handler, scope: ("owner", "SimonCropp"));
        var pipelines = await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Single().RepoName).IsEqualTo("SimonCropp/Private");
        await Assert.That(handler.Requests).DoesNotContain($"GET {usersRepositories}");
    }

    /// <summary>
    /// A token that may not read its user, as an installation's may not, lists the owner's public
    /// repositories as before rather than failing discovery over a question about itself.
    /// </summary>
    [Test]
    public async Task AnOwnerIsListedPubliclyWhenTheTokenMayNotReadItsUser()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", noSuchOrganization, "{}", HttpStatusCode.NotFound)
            .Map("GET", "https://api.github.com/user", """{"message":"Resource not accessible by integration"}""", HttpStatusCode.Forbidden)
            .Get(usersRepositories, "[]");
        var context = ProviderTestHelpers.Context("github", handler, scope: ("owner", "SimonCropp"));
        await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        await Assert.That(handler.Requests[^1]).IsEqualTo($"GET {usersRepositories}");
    }

    [Test]
    public async Task EnterpriseServerUsesApiV3()
    {
        var provider = ProviderTestHelpers.Provider("github");
        var address = provider.BaseAddress(
            new()
            {
                Id = "x",
                ProviderId = "github",
                Name = "x",
                Server = "https://github.example.com"
            });
        await Assert.That(address.ToString()).IsEqualTo("https://github.example.com/api/v3/");
    }

    const string verifyRepository = "https://github.com/VerifyTests/Verify";

    static Task<BranchFate> FateOf(FakeHttpHandler handler, string branch, string? pullRequest = null, [Uri] string repository = verifyRepository, string? server = null, string? commit = null) =>
        ProviderTestHelpers.Provider("github").FateOf(ProviderTestHelpers.Context("github", handler, server), new(repository, branch, pullRequest, commit), Cancel.None);

    /// <summary>
    /// A pull request is asked for its own state, whatever built it.
    /// </summary>
    [Test]
    [Arguments("""{"number":42,"state":"open","merged_at":null}""", BranchFate.Open)]
    [Arguments("""{"number":42,"state":"closed","merged_at":"2026-01-01T10:00:00Z"}""", BranchFate.Merged)]
    [Arguments("""{"number":42,"state":"closed","merged_at":null}""", BranchFate.Closed)]
    public async Task APullRequestIsAskedForItsState(string body, BranchFate fate)
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/repos/VerifyTests/Verify/pulls/42", body);
        await Assert.That(await FateOf(handler, "feature/inline", "42")).IsEqualTo(fate);
        await Assert.That(handler.Requests).IsEquivalentTo(["GET https://api.github.com/repos/VerifyTests/Verify/pulls/42"]);
    }

    /// <summary>
    /// A pull request the credential cannot see is a 404, which says nothing about it.
    /// </summary>
    [Test]
    public async Task APullRequestItCannotSeeCannotSay() =>
        await Assert.That(await FateOf(new(), "feature/inline", "42")).IsEqualTo(BranchFate.Unknown);

    /// <summary>
    /// A fork's branch builds here only through a pull request, and a run from one names none, so
    /// the newest pull request from that branch says what became of it.
    /// </summary>
    [Test]
    public async Task AForksBranchIsAskedForTheNewestPullRequestFromIt()
    {
        var handler = new FakeHttpHandler()
            .Get(
                "https://api.github.com/repos/VerifyTests/Verify/pulls?head=someone%3Afix-1834&state=all&per_page=1",
                """[{"number":1910,"state":"closed","merged_at":"2026-01-01T10:00:00Z"}]""");
        await Assert.That(await FateOf(handler, "someone:fix-1834")).IsEqualTo(BranchFate.Merged);
    }

    [Test]
    public async Task AForksBranchNoPullRequestNamesCannotSay()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/repos/VerifyTests/Verify/pulls?head=someone%3Afix-1834&state=all&per_page=1", "[]");
        await Assert.That(await FateOf(handler, "someone:fix-1834")).IsEqualTo(BranchFate.Unknown);
    }

    /// <summary>
    /// A branch with no pull request is asked whether it is still there, slashes and all.
    /// </summary>
    [Test]
    public async Task ABranchStillThereIsOpen()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/repos/VerifyTests/Verify/branches/dependabot/nuget/Polyfill-9.1.0", """{"name":"dependabot/nuget/Polyfill-9.1.0"}""");
        await Assert.That(await FateOf(handler, "dependabot/nuget/Polyfill-9.1.0")).IsEqualTo(BranchFate.Open);
        await Assert.That(handler.Requests.Count).IsEqualTo(1);
    }

    /// <summary>
    /// A pull_request run often names no pull request, so a branch still there is asked for the
    /// newest pull request from it, which speaks for the run when its head is the commit built.
    /// </summary>
    [Test]
    [Arguments("""[{"number":6,"state":"closed","merged_at":null,"head":{"sha":"dcc6fca"}}]""", BranchFate.Closed)]
    [Arguments("""[{"number":6,"state":"closed","merged_at":"2026-01-01T10:00:00Z","head":{"sha":"dcc6fca"}}]""", BranchFate.Merged)]
    [Arguments("""[{"number":6,"state":"open","merged_at":null,"head":{"sha":"dcc6fca"}}]""", BranchFate.Open)]
    [Arguments("""[{"number":6,"state":"closed","merged_at":null,"head":{"sha":"0ld"}}]""", BranchFate.Open)]
    [Arguments("[]", BranchFate.Open)]
    public async Task ABranchStillThereIsAskedForThePullRequestThatBuiltIt(string body, BranchFate fate)
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/repos/VerifyTests/Verify/branches/refresh/package-versions", """{"name":"refresh/package-versions"}""")
            .Get("https://api.github.com/repos/VerifyTests/Verify/pulls?head=VerifyTests%3Arefresh%2Fpackage-versions&state=all&per_page=1", body);
        await Assert.That(await FateOf(handler, "refresh/package-versions", commit: "dcc6fca")).IsEqualTo(fate);
    }

    /// <summary>
    /// A release workflow's run is named for its tag, which is no branch but is still there. The
    /// listing matches every tag the name starts, so v1 lists v1.1 too.
    /// </summary>
    [Test]
    public async Task ATagOfTheNameIsATag()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/repos/VerifyTests/Verify/git/matching-refs/tags/v1", """[{"ref":"refs/tags/v1"},{"ref":"refs/tags/v1.1"}]""");
        await Assert.That(await FateOf(handler, "v1")).IsEqualTo(BranchFate.Tag);
    }

    /// <summary>
    /// Neither a branch nor a tag of the name, in a repository the credential can see, is a branch
    /// deleted. A tag that only starts with the name is another tag.
    /// </summary>
    [Test]
    public async Task NeitherBranchNorTagIsDeleted()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/repos/VerifyTests/Verify/git/matching-refs/tags/v1", """[{"ref":"refs/tags/v1.1"}]""");
        var fate = await FateOf(handler, "v1");
        await Verify(new
        {
            fate,
            requests = handler.Requests
        })
        .Snapshot(
            """
            {
              fate: Deleted,
              requests: [
                GET https://api.github.com/repos/VerifyTests/Verify/branches/v1,
                GET https://api.github.com/repos/VerifyTests/Verify/git/matching-refs/tags/v1
              ]
            }
            """);
    }

    /// <summary>
    /// A repository the credential cannot see answers the branch and the tags alike with a 404, which
    /// must not read as the branch being deleted.
    /// </summary>
    [Test]
    public async Task ARepositoryItCannotSeeCannotSay() =>
        await Assert.That(await FateOf(new(), "feature/x")).IsEqualTo(BranchFate.Unknown);

    /// <summary>
    /// An address that names no repository is not asked about at all.
    /// </summary>
    [Test]
    public async Task AnAddressThatIsNoRepositoryIsNotAsked()
    {
        var handler = new FakeHttpHandler();
        await Assert.That(await FateOf(handler, "main", repository: "https://github.com/VerifyTests")).IsEqualTo(BranchFate.Unknown);
        await Assert.That(handler.Requests).IsEmpty();
    }

    /// <summary>
    /// GoCD names a repository by the address its git material clones, .git and all.
    /// </summary>
    [Test]
    public async Task ACloneAddressIsAskedAboutItsRepository()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.github.com/repos/VerifyTests/Verify/pulls/42", """{"number":42,"state":"open"}""");
        await Assert.That(await FateOf(handler, "fix", "42", "https://github.com/VerifyTests/Verify.git")).IsEqualTo(BranchFate.Open);
    }

    /// <summary>
    /// An enterprise server's repository is asked of that server's API.
    /// </summary>
    [Test]
    public async Task AnEnterpriseRepositoryIsAskedOfItsServer()
    {
        var handler = new FakeHttpHandler()
            .Get("https://github.example.com/api/v3/repos/team/app/pulls/3", """{"number":3,"state":"open"}""");
        await Assert.That(await FateOf(handler, "fix", "3", "https://github.example.com/team/app", "https://github.example.com")).IsEqualTo(BranchFate.Open);
    }

    /// <summary>
    /// GitHub Enterprise serves its pages on its own host, which the repository listing names.
    /// Composed on github.com, a pull request's link opened a repository github.com does not have,
    /// as did a branch's wherever the run gave no head repository page to open it in.
    /// </summary>
    [Test]
    public async Task EnterpriseServerLinksAreOnItsOwnHost()
    {
        var handler = new FakeHttpHandler()
            .Get(
                "https://github.example.com/api/v3/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                """[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.example.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z","default_branch":"main"}]""")
            .Get(
                "https://github.example.com/api/v3/repos/VerifyTests/DiffEngine/actions/workflows?per_page=100",
                """{"workflows":[{"id":10,"name":"Test","path":".github/workflows/test.yml","state":"active"}]}""")
            .Get(
                "https://github.example.com/api/v3/repos/VerifyTests/DiffEngine/actions/runs?per_page=5",
                """
                {"workflow_runs":[
                  {"id":499,"workflow_id":10,"run_number":1233,"status":"completed","conclusion":"failure","head_branch":"feature","html_url":"https://github.example.com/VerifyTests/DiffEngine/actions/runs/499","head_repository":{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.example.com/VerifyTests/DiffEngine"},"pull_requests":[{"number":42}]},
                  {"id":498,"workflow_id":10,"run_number":1232,"status":"completed","conclusion":"success","head_branch":"main","html_url":"https://github.example.com/VerifyTests/DiffEngine/actions/runs/498","head_repository":{"full_name":"someone/DiffEngine"},"pull_requests":[]},
                  {"id":497,"workflow_id":10,"run_number":1231,"status":"completed","conclusion":"success","head_branch":"main","html_url":"https://github.example.com/VerifyTests/DiffEngine/actions/runs/497","pull_requests":[]}
                ]}
                """);
        var context = ProviderTestHelpers.Context("github", handler, "https://github.example.com");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        await Verify(new
        {
            pullRequest = builds.Single(_ => _.RunNumber == "1233").PullRequestUrl,
            branches = builds.Select(_ => $"{_.Branch} {_.BranchUrl}"),
            repos = builds.Select(_ => _.RepoUrl).Distinct()
        })
        .Snapshot(
            """
            {
              pullRequest: https://github.example.com/VerifyTests/DiffEngine/pull/42,
              branches: [
                feature https://github.example.com/VerifyTests/DiffEngine/tree/feature,
                someone:main https://github.example.com/someone/DiffEngine/tree/main,
                main https://github.example.com/VerifyTests/DiffEngine/tree/main
              ],
              repos: [
                https://github.example.com/VerifyTests/DiffEngine
              ]
            }
            """);
    }

    [Test]
    public async Task UnauthorizedIsAnAuthException()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"message":"Bad credentials"}""", HttpStatusCode.Unauthorized);
        var context = ProviderTestHelpers.Context("github", handler);
        var exception = await Assert.That(async () => await ProviderTestHelpers.Provider("github").Test(context, Cancel.None)).Throws<AuthException>();
        await Assert.That(exception!.Message).Contains("401");
    }

    [Test]
    public async Task ExhaustedRateLimitIsARateLimitException()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"message":"API rate limit exceeded"}""", HttpStatusCode.Forbidden, ("X-RateLimit-Remaining", "0"), ("Retry-After", "120"));
        var context = ProviderTestHelpers.Context("github", handler);
        var exception = await Assert.That(async () => await ProviderTestHelpers.Provider("github").Test(context, Cancel.None)).Throws<RateLimitException>();
        await Assert.That(exception!.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(120));
    }

    [Test]
    public async Task RecentActivityReadsTheFirstPageOfTheListing()
    {
        var handler = Handler();
        var context = ProviderTestHelpers.Context("github", handler);
        var activity = await ProviderTestHelpers.Provider("github").RecentActivity(context, [], ImmutableDictionary<string, string>.Empty, Cancel.None);
        await Assert.That(activity!["VerifyTests/DiffEngine"]).IsEqualTo("2099-01-01T00:00:00.0000000+00:00");
        await Assert.That(handler.Requests.Single()).IsEqualTo("GET https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1");
    }

    [Test]
    public async Task RecentActivitySharesTheDiscoveryETag()
    {
        const string listing = "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1";
        var handler = new FakeHttpHandler().Map("GET", listing, "[]", HttpStatusCode.OK, ("ETag", "\"repos\""));
        var context = ProviderTestHelpers.Context("github", handler);
        var provider = ProviderTestHelpers.Provider("github");
        await provider.DiscoverPipelines(context, Cancel.None);
        handler.Map("GET", listing, "", HttpStatusCode.NotModified);
        await provider.RecentActivity(context, [], ImmutableDictionary<string, string>.Empty, Cancel.None);
        await Assert.That(handler.Requests[^1]).IsEqualTo($"GET {listing}\n  If-None-Match: \"repos\"");
    }

    /// <summary>
    /// The probe reads whichever of a named owner's listings discovery settled on: another user's
    /// public one, or the signed in user's own.
    /// </summary>
    [Test]
    [Arguments("someone", usersRepositories)]
    [Arguments("SimonCropp", ownRepositories)]
    public async Task RecentActivityUsesTheUserListingOnceDiscoveryFoundIt(string login, string listing)
    {
        var handler = OwnedByAUser(login)
            .Map("GET", listing, "[]", HttpStatusCode.OK, ("ETag", "\"user\""));
        var context = ProviderTestHelpers.Context("github", handler, scope: ("owner", "SimonCropp"));
        var provider = ProviderTestHelpers.Provider("github");
        await provider.DiscoverPipelines(context, Cancel.None);
        handler.Requests.Clear();
        await provider.RecentActivity(context, [], ImmutableDictionary<string, string>.Empty, Cancel.None);
        await Assert.That(handler.Requests.Single()).StartsWith($"GET {listing}");
    }

    [Test]
    public async Task NotModifiedComesFromTheCache()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("ETag", "\"abc\""));
        var context = ProviderTestHelpers.Context("github", handler);
        var provider = ProviderTestHelpers.Provider("github");
        var first = await provider.Test(context, Cancel.None);

        handler.Map("GET", "https://api.github.com/user", "", HttpStatusCode.NotModified);
        var second = await provider.Test(context, Cancel.None);

        await Assert.That(first.Message).IsEqualTo("Signed in as simon");
        await Assert.That(second.Message).IsEqualTo("Signed in as simon");
        // Each test also asks for the token's scopes, which is never revalidated.
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://api.github.com/user,
                  GET https://api.github.com/user,
                  GET https://api.github.com/user
                  If-None-Match: "abc",
                  GET https://api.github.com/user
                ]
                """);
    }

    [Test]
    [Arguments("repo, read:org", nameof(BuildAccess.Change))]
    [Arguments("repo:status, read:org, workflow", nameof(BuildAccess.Watch))]
    [Arguments("", nameof(BuildAccess.Watch))]
    [Arguments("public_repo", nameof(BuildAccess.Unknown))]
    public async Task ATokenListingItsScopesIsJudgedByThem(string scopes, string expected)
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("X-OAuth-Scopes", scopes));
        var context = ProviderTestHelpers.Context("github", handler);
        var access = await ProviderTestHelpers.Provider("github").Access(context, Cancel.None);
        await Assert.That(access.ToString()).IsEqualTo(expected);
    }

    [Test]
    public async Task AFineGrainedTokenSaysNothing()
    {
        // A fine grained token and a GitHub App's send no scopes header.
        var handler = new FakeHttpHandler().Get("https://api.github.com/user", """{"login":"simon"}""");
        var context = ProviderTestHelpers.Context("github", handler);
        var access = await ProviderTestHelpers.Provider("github").Access(context, Cancel.None);
        await Assert.That(access).IsEqualTo(BuildAccess.Unknown);
    }

    [Test]
    [Arguments(false, BuildAccess.Change, false)]
    [Arguments(true, BuildAccess.Change, true)]
    [Arguments(false, BuildAccess.Unknown, true)]
    public async Task PushDecidesOnlyForATokenListingItsScopes(bool push, BuildAccess access, bool offered)
    {
        // Whose a fine grained token's permissions are is not documented, and it can re-run with
        // Actions write where push is false.
        var handler = Handler()
            .Get(
                "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1",
                $$$"""[{"full_name":"VerifyTests/DiffEngine","html_url":"https://github.com/VerifyTests/DiffEngine","archived":false,"disabled":false,"pushed_at":"2099-01-01T00:00:00Z","permissions":{"admin":false,"maintain":false,"push":{{{push.ToString().ToLowerInvariant()}}},"triage":false,"pull":true}}]""");
        var context = ProviderTestHelpers.Context("github", handler) with
        {
            Access = access
        };
        var builds = await ProviderTestHelpers.DiscoverAndFetch("github", context);
        await Assert.That(builds.Single(_ => _.RunNumber == "1234").CanCancel).IsEqualTo(offered);
        await Assert.That(builds.Single(_ => _.RunNumber == "1233").CanRetry).IsEqualTo(offered);
    }

    [Test]
    public async Task TheTestSaysATokenCanOnlyWatch()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("X-OAuth-Scopes", "read:org"));
        var context = ProviderTestHelpers.Context("github", handler);
        var result = await ProviderTestHelpers.Provider("github").Test(context, Cancel.None);
        await Assert.That(result.Describe(ProviderDescriptors.GitHub))
            .IsEqualTo("Signed in as simon. The connection can watch builds but not change them. GitHub Actions needs Actions read and write, or the repo scope on a classic token");
    }

    [Test]
    public async Task AFailedScopeCheckDoesNotFailTheTest()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("ETag", "\"abc\""));
        var context = ProviderTestHelpers.Context("github", handler);
        var provider = ProviderTestHelpers.Provider("github");
        await provider.Test(context, Cancel.None);
        // Revalidated, the user answers 304; the scope check, never revalidated, then fails.
        handler.Map("GET", "https://api.github.com/user", "", HttpStatusCode.NotModified);
        var result = await provider.Test(context, Cancel.None);
        await Assert.That(result.Ok).IsTrue();
        await Assert.That(result.Access).IsEqualTo(BuildAccess.Unknown);
    }
}
