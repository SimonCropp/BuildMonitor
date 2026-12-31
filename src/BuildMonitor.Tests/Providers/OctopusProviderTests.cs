public class OctopusProviderTests
{
    const string server = "https://octopus.example.com";

    static FakeHttpHandler Discovery() =>
        new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", """{"Items":[{"Id":"Spaces-1","Name":"Default","IsDefault":true},{"Id":"Spaces-2","Name":"Other","IsDefault":false}]}""")
            .Get($"{server}/api/Spaces-1/projects?take=100", """{"Items":[{"Id":"Projects-1","Name":"Web","ProjectGroupId":"ProjectGroups-1","Links":{"Web":"/app#/Spaces-1/projects/web"}}]}""")
            .Get($"{server}/api/Spaces-1/projectgroups?take=100", """{"Items":[{"Id":"ProjectGroups-1","Name":"Storefront"}]}""")
            .Get($"{server}/api/Spaces-1/tasks/ServerTasks-100/details?verbose=false&tail=1", """{"Task":{"Id":"ServerTasks-100"},"Progress":{"ProgressPercentage":40,"EstimatedTimeRemaining":"00:02:15"}}""");

    static FakeHttpHandler Handler() =>
        Discovery()
            .Get(
                $"{server}/api/Spaces-1/dashboard/dynamic",
                """
                {"Items":[
                  {"ProjectId":"Projects-1","EnvironmentId":"Environments-1","DeploymentId":"Deployments-10","TaskId":"ServerTasks-100","ReleaseVersion":"1.2.3","State":"Executing","QueueTime":"2026-01-01T11:57:00Z","StartTime":"2026-01-01T11:58:00Z","IsCurrent":true},
                  {"ProjectId":"Projects-1","EnvironmentId":"Environments-2","DeploymentId":"Deployments-9","TaskId":"ServerTasks-99","ReleaseVersion":"1.2.3","State":"Failed","QueueTime":"2026-01-01T10:00:00Z","StartTime":"2026-01-01T10:00:10Z","CompletedTime":"2026-01-01T10:03:00Z","IsCurrent":true},
                  {"ProjectId":"Projects-2","EnvironmentId":"Environments-2","DeploymentId":"Deployments-8","TaskId":"ServerTasks-50","ReleaseVersion":"0.1","State":"Success"}
                ],"Environments":[{"Id":"Environments-1","Name":"Production"},{"Id":"Environments-2","Name":"Staging"}]}
                """);

    [Test]
    public async Task DiscoverAndFetch()
    {
        var handler = Handler();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Verify(new { builds, handler.Requests });
    }

    /// <summary>
    /// A key that may not list the project groups still discovers every project: the names only
    /// decide which passing rows share a group, and losing the pipelines over that would cost the
    /// rows themselves.
    /// </summary>
    [Test]
    public async Task ProjectGroupsThatCannotBeListedLeaveThePipelines()
    {
        var handler = new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", """{"Items":[{"Id":"Spaces-1","Name":"Default","IsDefault":true}]}""")
            .Get($"{server}/api/Spaces-1/projects?take=100", """{"Items":[{"Id":"Projects-1","Name":"Web","ProjectGroupId":"ProjectGroups-1"}]}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var pipelines = await ProviderTestHelpers.Provider("octopus").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Single().ProjectGroup).IsNull();
    }

    /// <summary>
    /// A project in no group, or in one the listing did not name, groups by its own name: an id on
    /// a row would group by something nobody recognises.
    /// </summary>
    [Test]
    [Arguments("""{"Id":"Projects-1","Name":"Web"}""")]
    [Arguments("""{"Id":"Projects-1","Name":"Web","ProjectGroupId":"ProjectGroups-9"}""")]
    public async Task AProjectWithNoNamedGroupCarriesNone(string project)
    {
        var handler = new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", """{"Items":[{"Id":"Spaces-1","Name":"Default","IsDefault":true}]}""")
            .Get($"{server}/api/Spaces-1/projects?take=100", $$"""{"Items":[{{project}}]}""")
            .Get($"{server}/api/Spaces-1/projectgroups?take=100", """{"Items":[{"Id":"ProjectGroups-1","Name":"Storefront"}]}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var pipelines = await ProviderTestHelpers.Provider("octopus").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Single().ProjectGroup).IsNull();
    }

    [Test]
    public async Task AnExecutingDeploymentReadsItsProgress()
    {
        var handler = Handler();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Assert.That(handler.Requests).Contains($"GET {server}/api/Spaces-1/tasks/ServerTasks-100/details?verbose=false&tail=1");
        await Assert.That(builds.Single(_ => _.Branch == "Production").Estimate!.Remaining).IsEqualTo(TimeSpan.FromSeconds(135));
    }

    [return: Json]
    static string Deployed(int environment, int deployment, string state, string queued) =>
        $$"""{"ProjectId":"Projects-1","EnvironmentId":"Environments-{{environment}}","DeploymentId":"Deployments-{{deployment}}","TaskId":"ServerTasks-{{deployment}}","ReleaseVersion":"1.{{deployment}}","State":"{{state}}","QueueTime":"{{queued}}"}""";

    /// <summary>
    /// A project deployed often to its first environments fills its five with their current and
    /// previous deployments, and production's failed one, older than all of those, is a build all
    /// the same. Counted to five alone it had none, and no row said production was broken. The
    /// previous deployments past the five are still left out.
    /// </summary>
    [Test]
    public async Task AnEnvironmentsNewestDeploymentIsKeptPastTheProjectsFive()
    {
        var handler = Discovery()
            .Get(
                $"{server}/api/Spaces-1/dashboard/dynamic",
                $$"""
                  {"Items":[
                    {{Deployed(4, 11, "Success", "2026-01-01T05:00:00Z")}},
                    {{Deployed(4, 12, "Failed", "2026-01-01T06:00:00Z")}},
                    {{Deployed(3, 13, "Success", "2026-01-01T07:00:00Z")}},
                    {{Deployed(3, 14, "Success", "2026-01-01T08:00:00Z")}},
                    {{Deployed(2, 15, "Success", "2026-01-01T09:00:00Z")}},
                    {{Deployed(2, 16, "Success", "2026-01-01T10:00:00Z")}},
                    {{Deployed(1, 17, "Success", "2026-01-01T11:00:00Z")}},
                    {{Deployed(1, 18, "Success", "2026-01-01T12:00:00Z")}}
                  ],"Environments":[{"Id":"Environments-1","Name":"Development"},{"Id":"Environments-2","Name":"Test"},{"Id":"Environments-3","Name":"Staging"},{"Id":"Environments-4","Name":"Production"}]}
                  """);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Assert.That(builds.Select(_ => $"{_.Branch} {_.RunNumber} {_.Status}"))
            .IsEquivalentTo(
            [
                "Development 1.18 Succeeded",
                "Development 1.17 Succeeded",
                "Test 1.16 Succeeded",
                "Test 1.15 Succeeded",
                "Staging 1.14 Succeeded",
                "Production 1.12 Failed"
            ]);
    }

    const string requestedFor = "d1a80549-4d1f-642e-b5d5-9eca49ca5e24";

    /// <summary>
    /// A deployment of a release a pipeline created, whose notes carry the user id of whoever it
    /// was created for and nothing that could name them.
    /// </summary>
    static FakeHttpHandler Released(string notes) =>
        Discovery()
            .Get(
                $"{server}/api/Spaces-1/dashboard/dynamic",
                """
                {"Items":[
                  {"ProjectId":"Projects-1","EnvironmentId":"Environments-1","DeploymentId":"Deployments-10","TaskId":"ServerTasks-99","ReleaseId":"Releases-5","ReleaseVersion":"1.2.3","State":"Failed","QueueTime":"2026-01-01T10:00:00Z","StartTime":"2026-01-01T10:00:10Z","CompletedTime":"2026-01-01T10:03:00Z","IsCurrent":true}
                ],"Environments":[{"Id":"Environments-1","Name":"Production"}]}
                """)
            .Get($"{server}/api/Spaces-1/releases/Releases-5", $$"""{"Id":"Releases-5","ReleaseNotes":{{JsonSerializer.Serialize(notes)}}}""");

    static ProviderContext Context(FakeHttpHandler handler, IdentityNames? identities = null) =>
        ProviderTestHelpers.Context("octopus", handler, server) with
        {
            Identities = identities ?? new()
        };

    [Test]
    public async Task ANamedIdInTheReleaseNotesNamesTheDeployment()
    {
        var identities = new IdentityNames();
        identities.Add(requestedFor, "Simon Cropp");
        var handler = Released($$"""{ "AzureDevOpsRequestedForId": "{{requestedFor}}" }""");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", Context(handler, identities));
        await Assert.That(builds.Single().Author).IsEqualTo("Simon Cropp");
    }

    /// <summary>
    /// Nothing in Octopus can name the id, so until another connection does the row names no one,
    /// as every Octopus row did before.
    /// </summary>
    [Test]
    [Arguments($$"""{ "AzureDevOpsRequestedForId": "{{requestedFor}}" }""")]
    [Arguments("""{ "AzureDevOpsRequestedForId": "" }""")]
    [Arguments("""{ "Something": "else" }""")]
    [Arguments("Deployed the thing")]
    [Arguments("{not json")]
    [Arguments("")]
    public async Task AnIdNothingHasNamedLeavesTheDeploymentUnnamed(string notes)
    {
        var handler = Released(notes);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", Context(handler));
        await Assert.That(builds.Single().Author).IsNull();
    }

    [Test]
    public async Task AReleaseIsReadOnce()
    {
        var handler = Released($$"""{ "AzureDevOpsRequestedForId": "{{requestedFor}}" }""");
        var context = Context(handler);
        await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        handler.Requests.Clear();
        await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        await Assert.That(handler.Requests.Any(_ => _.Contains("/releases/"))).IsFalse();
    }

    /// <summary>
    /// A project deleted since discovery that the dashboard answers with a 404. The space's own
    /// deployments are read instead, so the projects still there keep their builds.
    /// </summary>
    [Test]
    public async Task ADeletedProjectFallsBackToTheSpacesDeployments()
    {
        var handler = Discovery()
            .Get($"{server}/api/Spaces-1/environments/all", """[{"Id":"Environments-1","Name":"Production"}]""")
            .Get($"{server}/api/Spaces-1/deployments", """{"Items":[{"Id":"Deployments-10","ProjectId":"Projects-1","EnvironmentId":"Environments-1","TaskId":"ServerTasks-100","Links":{"Web":"/app#/Spaces-1/deployments/Deployments-10"}}]}""")
            .Get(
                $"{server}/api/Spaces-1/tasks",
                """{"Items":[{"Id":"ServerTasks-100","State":"Success","Description":"Deploy Web release 1.2.3 to Production","QueueTime":"2026-01-01T11:57:00Z","StartTime":"2026-01-01T11:58:00Z","CompletedTime":"2026-01-01T11:59:00Z"}]}""");
        var context = Context(handler);
        var provider = ProviderTestHelpers.Provider("octopus");
        var pipelines = await provider.DiscoverPipelines(context, Cancel.None);
        var deleted = pipelines[0] with { Id = "Projects-9", Name = "Gone" };
        var builds = await provider.FetchBuilds(context, [deleted, .. pipelines], 5, Cancel.None);
        await Assert.That(builds.Select(_ => _.PipelineId)).IsEquivalentTo(["Projects-1"]);
    }

    static FakeHttpHandler Limited() =>
        Discovery()
            .Get($"{server}/api/Spaces-1/dashboard/dynamic", """{"Items":[],"Environments":[],"ProjectLimit":0}""")
            .Get($"{server}/api/Spaces-1/environments/all", """[{"Id":"Environments-1","Name":"Production"},{"Id":"Environments-2","Name":"Staging"}]""")
            .Get($"{server}/api/Spaces-1/deployments?take=5", """{"Items":[{"Id":"Deployments-10","ProjectId":"Projects-1","EnvironmentId":"Environments-1","TaskId":"ServerTasks-100","Links":{"Web":"/app#/Spaces-1/deployments/Deployments-10"}}]}""")
            .Get(
                $"{server}/api/Spaces-1/tasks?take=5&name=Deploy",
                """{"Items":[{"Id":"ServerTasks-100","State":"Executing","Description":"Deploy Web release 1.2.3 to Production","QueueTime":"2026-01-01T11:57:00Z","StartTime":"2026-01-01T11:58:00Z","Links":{"Details":"/api/Spaces-1/tasks/ServerTasks-100/details{?verbose,tail,ranges}","Cancel":"/api/Spaces-1/tasks/ServerTasks-100/cancel","Rerun":"/api/Spaces-1/tasks/rerun/ServerTasks-100"}}]}""");

    [Test]
    public async Task ALimitedDashboardFallsBackToSeparateListings()
    {
        var handler = Limited();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Assert.That(builds.Single().RunNumber).IsEqualTo("1.2.3");
        // The task's templated details link is requested without its template.
        await Assert.That(handler.Requests).Contains($"GET {server}/api/Spaces-1/tasks/ServerTasks-100/details?verbose=false&tail=1");
    }

    [Test]
    public async Task ALimitedDashboardIsRememberedUntilTheProjectsAreListedAgain()
    {
        // Asked every poll, the dashboard was downloaded only to be thrown away, and the environments
        // were read again beside it.
        var handler = Limited();
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var provider = ProviderTestHelpers.Provider("octopus");
        var pipelines = await provider.DiscoverPipelines(context, Cancel.None);
        await provider.FetchBuilds(context, pipelines, 5, Cancel.None);
        await provider.FetchBuilds(context, pipelines, 5, Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/dashboard/dynamic"))).IsEqualTo(1);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/environments/all"))).IsEqualTo(1);

        await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/dashboard/dynamic"))).IsEqualTo(2);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/environments/all"))).IsEqualTo(2);
    }

    [Test]
    public async Task TasksMissingFromThePageAreFetchedTogetherFromTheirSpace()
    {
        // Each was a request of its own, and its route left out the space, which reads the default
        // space only.
        var handler = Limited()
            .Get(
                $"{server}/api/Spaces-1/deployments?take=5",
                """{"Items":[{"Id":"Deployments-10","ProjectId":"Projects-1","EnvironmentId":"Environments-1","TaskId":"ServerTasks-100"},{"Id":"Deployments-9","ProjectId":"Projects-1","EnvironmentId":"Environments-2","TaskId":"ServerTasks-99"}]}""")
            .Get($"{server}/api/Spaces-1/tasks?take=5&name=Deploy", """{"Items":[]}""")
            .Get(
                $"{server}/api/Spaces-1/tasks?ids=ServerTasks-100,ServerTasks-99&take=2",
                """{"Items":[{"Id":"ServerTasks-100","State":"Success","Description":"Deploy Web release 1.2.3 to Production"},{"Id":"ServerTasks-99","State":"Failed","Description":"Deploy Web release 1.2.2 to Staging"}]}""");
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Assert.That(builds.Select(_ => $"{_.Branch} {_.RunNumber}")).IsEquivalentTo(["Production 1.2.3", "Staging 1.2.2"]);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/tasks?ids="))).IsEqualTo(1);
    }

    [Test]
    public async Task CancelTheTaskAndNeverRetry()
    {
        var handler = Handler()
            .Map("POST", $"{server}/api/Spaces-1/tasks/ServerTasks-100/cancel", "{}");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        handler.Requests.Clear();
        await Assert.That(builds.Any(_ => _.CanRetry)).IsFalse();
        await ProviderTestHelpers.Provider("octopus").Cancel(context, builds.Single(_ => _.Branch == "Production"), Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  POST https://octopus.example.com/api/Spaces-1/tasks/ServerTasks-100/cancel
                ]
                """);
    }

    [Test]
    public async Task FetchLogReadsTheTaskLogFromItsSpace()
    {
        var handler = Handler()
            .Get($"{server}/api/Spaces-1/tasks/ServerTasks-99/raw", "Step 2 failed: exit code 1\n");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        handler.Requests.Clear();
        var log = await ProviderTestHelpers.Provider("octopus").FetchLog(context, builds.Single(_ => _.Branch == "Staging"), Cancel.None);
        await Assert.That(log).IsEqualTo("Step 2 failed: exit code 1\n");
        await Assert.That(handler.Requests.Single()).IsEqualTo($"GET {server}/api/Spaces-1/tasks/ServerTasks-99/raw");
    }

    /// <summary>
    /// From the task's own space, which the reference carries as its own part: the raw link it
    /// would otherwise be read out of is the server's where it sent one and a composed path where
    /// it did not, so its shape cannot be relied on.
    /// </summary>
    [Test]
    public async Task ListArtifactsFromTheTasksSpace()
    {
        var handler = Handler()
            .Get(
                $"{server}/api/Spaces-1/artifacts?regarding=ServerTasks-99",
                """{"Items":[{"Id":"Artifacts-1","Filename":"report.html"}],"TotalResults":1}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        handler.Requests.Clear();
        var artifacts = await ProviderTestHelpers.Provider("octopus").ListArtifacts(context, builds.Single(_ => _.Branch == "Staging"), Cancel.None);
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
                        Id: Artifacts-1,
                        Name: report.html
                      }
                    ],
                    Requests: [
                      GET {{server}}/api/Spaces-1/artifacts?regarding=ServerTasks-99
                    ]
                  }
                  """);
    }

    [Test]
    public async Task DownloadAnArtifactAsAFile()
    {
        var handler = Handler()
            .MapBytes("GET", $"{server}/api/Spaces-1/artifacts/Artifacts-1/content", "<h"u8.ToArray());
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        handler.Requests.Clear();
        handler.RequestHeaders.Clear();
        using var destination = new MemoryStream();
        var written = await ProviderTestHelpers.Provider("octopus").DownloadArtifact(
            context,
            builds.Single(_ => _.Branch == "Staging"),
            new("Artifacts-1", "report.html", null),
            destination,
            ArtifactPlan.DefaultPerFile,
            Cancel.None);
        await Assert.That(written).IsEqualTo(2);
        // As a file, because the call can also answer in JSON.
        await Assert.That(handler.RequestHeaders.Single().Accept.ToString()).IsEqualTo("application/octet-stream");
        await Assert.That(handler.Requests.Single()).IsEqualTo($"GET {server}/api/Spaces-1/artifacts/Artifacts-1/content");
    }

    [Test]
    public async Task NamedSpaceIsUsed()
    {
        var handler = new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", """{"Items":[{"Id":"Spaces-1","Name":"Default","IsDefault":true},{"Id":"Spaces-2","Name":"Other","IsDefault":false}]}""")
            .Get($"{server}/api/Spaces-2/projects?take=100", """{"Items":[]}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server, scope: ("space", "other"));
        await ProviderTestHelpers.Provider("octopus").DiscoverPipelines(context, Cancel.None);
        await Verify(handler.Requests)
            .Snapshot(
                """
                [
                  GET https://octopus.example.com/api/spaces?take=100,
                  GET https://octopus.example.com/api/Spaces-2/projects?take=100,
                  GET https://octopus.example.com/api/Spaces-2/projectgroups?take=100
                ]
                """);
    }

    [Test]
    public async Task ApiKeyHeader()
    {
        var handler = new FakeHttpHandler().Get($"{server}/api/users/me", """{"Username":"simon","DisplayName":"Simon"}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        await ProviderTestHelpers.Provider("octopus").Test(context, Cancel.None);
        // The test's own requests and those asking what the key may do alike.
        await Assert.That(handler.RequestHeaders.Select(_ => _.GetValues("X-Octopus-ApiKey").Single()).Distinct()).IsEquivalentTo(["secret"]);
    }

    const string permissions = $"{server}/api/users/Users-1/permissions?spaces=Spaces-1&includeSystem=true";

    static FakeHttpHandler Permissions(FakeHttpHandler handler, string answer) =>
        handler
            .Get($"{server}/api/users/me", """{"Id":"Users-1","Username":"simon","DisplayName":"Simon"}""")
            .Get(permissions, answer);

    [Test]
    [Arguments("""{"SpacePermissions":{"ProjectView":[{"SpaceId":"Spaces-1"}]},"SystemPermissions":["SpaceView"],"IsPermissionsComplete":true}""", nameof(BuildAccess.Watch))]
    [Arguments("""{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-2"}]},"IsPermissionsComplete":true}""", nameof(BuildAccess.Watch))]
    [Arguments("""{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToProjectIds":[],"RestrictedToEnvironmentIds":[],"RestrictedToTenantIds":[],"RestrictedToProjectGroupIds":[]}]},"IsPermissionsComplete":true}""", nameof(BuildAccess.Change))]
    // What a server really answers for a grant over the whole space: sentinel ids rather than
    // empty lists.
    [Arguments("""{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToProjectIds":["projects-all"],"RestrictedToEnvironmentIds":["environments-all"],"RestrictedToTenantIds":["tenants-all"],"RestrictedToProjectGroupIds":["projectgroups-unrelated"]}]},"IsPermissionsComplete":true}""", nameof(BuildAccess.Change))]
    [Arguments("""{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToEnvironmentIds":["Environments-2"]}]},"IsPermissionsComplete":true}""", nameof(BuildAccess.Unknown))]
    // And for one restricted to an environment: the kinds that do not restrict it still carry theirs.
    [Arguments("""{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToProjectIds":["projects-all"],"RestrictedToEnvironmentIds":["Environments-2"],"RestrictedToTenantIds":["tenants-all"],"RestrictedToProjectGroupIds":["projectgroups-unrelated"]}]},"IsPermissionsComplete":true}""", nameof(BuildAccess.Unknown))]
    [Arguments("""{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToTenantIds":["Tenants-1"]}]},"IsPermissionsComplete":true}""", nameof(BuildAccess.Unknown))]
    [Arguments("""{"SpacePermissions":{},"IsPermissionsComplete":false}""", nameof(BuildAccess.Unknown))]
    [Arguments("""{"SpacePermissions":{},"SystemPermissions":["AdministerSystem"],"IsPermissionsComplete":true}""", nameof(BuildAccess.Unknown))]
    public async Task TaskCancelInTheSpaceDecides(string answer, string expected)
    {
        var context = ProviderTestHelpers.Context("octopus", Permissions(Discovery(), answer), server);
        var access = await ProviderTestHelpers.Provider("octopus").Access(context, Cancel.None);
        await Assert.That(access.ToString()).IsEqualTo(expected);
    }

    [Test]
    [Arguments("Environments-1", true)]
    [Arguments("Environments-2", false)]
    public async Task AGrantLimitedToEnvironmentsDecidesPerDeployment(string environment, bool cancellable)
    {
        var handler = Permissions(Handler(), $$"""{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToProjectIds":["projects-all"],"RestrictedToEnvironmentIds":["{{environment}}"],"RestrictedToTenantIds":["tenants-all"],"RestrictedToProjectGroupIds":["projectgroups-unrelated"]}]},"IsPermissionsComplete":true}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        await ProviderTestHelpers.Provider("octopus").Access(context, Cancel.None);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        // The deployment to Production, Environments-1, is the one executing.
        await Assert.That(builds.Single(_ => _.Branch == "Production").CanCancel).IsEqualTo(cancellable);
    }

    /// <summary>
    /// The answer every key that may cancel anything gets. Read as ids of their own, the sentinels
    /// matched no deployment, so the row offered no cancel to anybody.
    /// </summary>
    [Test]
    public async Task AGrantOverTheWholeSpaceLeavesTheDeploymentCancellable()
    {
        var handler = Permissions(Handler(), """{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToProjectIds":["projects-all"],"RestrictedToEnvironmentIds":["environments-all"],"RestrictedToTenantIds":["tenants-all"],"RestrictedToProjectGroupIds":["projectgroups-unrelated"]}]},"IsPermissionsComplete":true}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var access = await ProviderTestHelpers.Provider("octopus").Access(context, Cancel.None);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        await Assert.That(access).IsEqualTo(BuildAccess.Change);
        await Assert.That(builds.Single(_ => _.Branch == "Production").CanCancel).IsTrue();
    }

    [Test]
    public async Task AGrantLimitedToOtherProjectsTakesCancelOffTheSeparateListings()
    {
        var handler = Permissions(Limited(), """{"SpacePermissions":{"TaskCancel":[{"SpaceId":"Spaces-1","RestrictedToProjectIds":["Projects-9"]}]},"IsPermissionsComplete":true}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        await ProviderTestHelpers.Provider("octopus").Access(context, Cancel.None);
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        await Assert.That(builds.Single().CanCancel).IsFalse();
    }

    [Test]
    public async Task TheTestSaysAKeyCanOnlyWatch()
    {
        var handler = Permissions(Discovery(), """{"SpacePermissions":{},"IsPermissionsComplete":true}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var result = await ProviderTestHelpers.Provider("octopus").Test(context, Cancel.None);
        await Assert.That(result.Describe(ProviderDescriptors.Octopus))
            .IsEqualTo("Signed in as Simon. The connection can watch builds but not change them. Octopus Deploy needs the TaskCancel permission in the space");
    }

    [return: Json]
    static string Projects(int first, int count, int total)
    {
        var projects = string.Join(',', Enumerable.Range(first, count).Select(_ => $$"""{"Id":"Projects-{{_}}","Name":"P{{_}}"}"""));
        return $$"""{"TotalResults":{{total}},"Items":[{{projects}}]}""";
    }

    /// <summary>
    /// A space past a hundred projects. Read to its first page, discovery watched the first hundred
    /// and nothing of the rest.
    /// </summary>
    [Test]
    public async Task DiscoveryReadsEveryPageOfProjects()
    {
        var handler = new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", """{"Items":[{"Id":"Spaces-1","Name":"Default","IsDefault":true}]}""")
            .Get($"{server}/api/Spaces-1/projects?take=100", Projects(1, 100, 140))
            .Get($"{server}/api/Spaces-1/projects?take=100&skip=100", Projects(101, 40, 140))
            .Get($"{server}/api/Spaces-1/projectgroups?take=100", """{"Items":[]}""");
        var pipelines = await ProviderTestHelpers.Provider("octopus").DiscoverPipelines(ProviderTestHelpers.Context("octopus", handler, server), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(140);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/projects?"))).IsEqualTo(2);
    }

    /// <summary>
    /// A server that hands back fewer than were asked for on a page that is not the last is read on
    /// to the total it reports.
    /// </summary>
    [Test]
    public async Task AShortPageIsFollowedToTheTotal()
    {
        var handler = new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", """{"Items":[{"Id":"Spaces-1","Name":"Default","IsDefault":true}]}""")
            .Get($"{server}/api/Spaces-1/projects?take=100", Projects(1, 30, 45))
            .Get($"{server}/api/Spaces-1/projects?take=100&skip=30", Projects(31, 15, 45));
        var pipelines = await ProviderTestHelpers.Provider("octopus").DiscoverPipelines(ProviderTestHelpers.Context("octopus", handler, server), Cancel.None);
        await Assert.That(pipelines.Count).IsEqualTo(45);
    }

    [Test]
    public async Task ANamedSpaceOnTheSecondPageIsFound()
    {
        var spaces = string.Join(',', Enumerable.Range(1, 100).Select(_ => $$"""{"Id":"Spaces-{{_}}","Name":"S{{_}}","IsDefault":false}"""));
        var handler = new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", $$"""{"TotalResults":101,"Items":[{{spaces}}]}""")
            .Get($"{server}/api/spaces?take=100&skip=100", """{"TotalResults":101,"Items":[{"Id":"Spaces-101","Name":"Other","IsDefault":false}]}""")
            .Get($"{server}/api/Spaces-101/projects?take=100", """{"Items":[{"Id":"Projects-1","Name":"Web"}]}""");
        var context = ProviderTestHelpers.Context("octopus", handler, server, scope: ("space", "other"));
        var pipelines = await ProviderTestHelpers.Provider("octopus").DiscoverPipelines(context, Cancel.None);
        await Assert.That(pipelines.Single().Group).IsEqualTo("Spaces-101");
    }

    [return: Json]
    static string Page(params string[] items) =>
        $$"""{"Items":[{{string.Join(',', items)}}]}""";

    static string Deployments(string project, int first, int count) =>
        string.Join(',', Enumerable.Range(first, count).Select(_ => $$"""{"Id":"Deployments-{{_}}","ProjectId":"{{project}}","EnvironmentId":"Environments-1","TaskId":"ServerTasks-{{_}}","Created":"2026-01-01T10:00:00Z"}"""));

    static string Tasks(int first, int count) =>
        string.Join(',', Enumerable.Range(first, count).Select(_ => $$"""{"Id":"ServerTasks-{{_}}","State":"Success","Description":"Deploy release 1.{{_}} to Production"}"""));

    /// <summary>
    /// Two projects over the separate listings, the first of which fills the first page of the
    /// space's deployments.
    /// </summary>
    static FakeHttpHandler Busy() =>
        new FakeHttpHandler()
            .Get($"{server}/api/spaces?take=100", """{"Items":[{"Id":"Spaces-1","Name":"Default","IsDefault":true}]}""")
            .Get($"{server}/api/Spaces-1/projects?take=100", """{"Items":[{"Id":"Projects-1","Name":"Web"},{"Id":"Projects-2","Name":"Api"}]}""")
            .Get($"{server}/api/Spaces-1/dashboard/dynamic", """{"Items":[],"Environments":[],"ProjectLimit":0}""")
            .Get($"{server}/api/Spaces-1/environments/all", """[{"Id":"Environments-1","Name":"Production"}]""")
            .Get($"{server}/api/Spaces-1/deployments?take=10", Page(Deployments("Projects-1", 1, 10)))
            .Get($"{server}/api/Spaces-1/deployments?take=100&skip=10", Page(Deployments("Projects-2", 11, 3)))
            .Get($"{server}/api/Spaces-1/tasks?take=10&name=Deploy", Page())
            // Every request for tasks by id.
            .Get($"{server}/api/Spaces-1/tasks", Page(Tasks(1, 13)));

    /// <summary>
    /// A project that deploys often fills the space's first page of deployments, and a quieter one
    /// is found on the next. One page was all that was read, shared by every project, and the
    /// quieter one showed nothing.
    /// </summary>
    [Test]
    public async Task TheSeparateListingsReadOnUntilEveryProjectHasItsShare()
    {
        var handler = Busy();
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Assert.That(builds.Count(_ => _.PipelineId == "Projects-1")).IsEqualTo(5);
        await Assert.That(builds.Count(_ => _.PipelineId == "Projects-2")).IsEqualTo(3);
    }

    [Test]
    public async Task TheSeparateListingsStopAtTheHistoryCutoff()
    {
        var handler = Busy();
        var context = ProviderTestHelpers.Context("octopus", handler, server) with
        {
            Since = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero)
        };
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", context);
        await Assert.That(builds.Count(_ => _.PipelineId == "Projects-2")).IsEqualTo(0);
        await Assert.That(handler.Requests).DoesNotContain($"GET {server}/api/Spaces-1/deployments?take=100&skip=10");
    }

    [Test]
    public async Task TheSeparateListingsStopOnceEveryProjectHasItsShare()
    {
        var handler = Busy()
            .Get($"{server}/api/Spaces-1/deployments?take=10", Page(Deployments("Projects-1", 1, 5), Deployments("Projects-2", 6, 5)));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Assert.That(builds.Count).IsEqualTo(10);
        await Assert.That(handler.Requests.Count(_ => _.Contains("/deployments?"))).IsEqualTo(1);
    }

    /// <summary>
    /// A project's five newest deployments are all to one environment, and the next on the page is
    /// its newest to another, which is kept as it is from the dashboard.
    /// </summary>
    [Test]
    public async Task TheSeparateListingsKeepAnEnvironmentsNewestPastTheProjectsShare()
    {
        const string staging = """{"Id":"Deployments-7","ProjectId":"Projects-1","EnvironmentId":"Environments-2","TaskId":"ServerTasks-7","Created":"2026-01-01T10:00:00Z"}""";
        var handler = Busy()
            .Get($"{server}/api/Spaces-1/environments/all", """[{"Id":"Environments-1","Name":"Production"},{"Id":"Environments-2","Name":"Staging"}]""")
            .Get($"{server}/api/Spaces-1/deployments?take=10", Page(Deployments("Projects-1", 1, 6), staging, Deployments("Projects-2", 8, 3)));
        var builds = await ProviderTestHelpers.DiscoverAndFetch("octopus", ProviderTestHelpers.Context("octopus", handler, server));
        await Assert.That(builds.Where(_ => _.PipelineId == "Projects-1").Select(_ => $"{_.Branch}"))
            .IsEquivalentTo(["Production", "Production", "Production", "Production", "Production", "Staging"]);
    }

    /// <summary>
    /// The tasks missing from the page are asked for fifty ids at a time, so the address stays
    /// short however many pages of deployments were read.
    /// </summary>
    [Test]
    public async Task MissingTasksAreAskedForFiftyAtATime()
    {
        var handler = Busy()
            .Get($"{server}/api/Spaces-1/deployments?take=60", Page(Deployments("Projects-1", 1, 60)))
            .Get($"{server}/api/Spaces-1/tasks?take=60&name=Deploy", Page())
            .Get($"{server}/api/Spaces-1/tasks", Page(Tasks(1, 60)));
        var context = ProviderTestHelpers.Context("octopus", handler, server);
        var provider = ProviderTestHelpers.Provider("octopus");
        var pipelines = await provider.DiscoverPipelines(context, Cancel.None);
        var builds = await provider.FetchBuilds(context, [pipelines[0]], 60, Cancel.None);
        await Assert.That(builds.Count).IsEqualTo(60);
        await Assert.That(handler.Requests.Where(_ => _.Contains("/tasks?ids=")).Select(_ => _[(_.LastIndexOf('&') + 1)..])).IsEquivalentTo(["take=50", "take=10"]);
    }
}
