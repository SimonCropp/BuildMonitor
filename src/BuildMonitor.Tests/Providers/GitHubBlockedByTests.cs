/// <summary>
/// An organization that has not approved the app is not named by anything the connection polls: its
/// repositories only leave the listing. A pull request of the user's from a branch of the repository
/// itself is what gets it asked about, and then GitHub refuses to say whether the user is a member.
/// The answers here are those GitHub gave for a real one.
/// </summary>
public class GitHubBlockedByTests
{
    const string repository = "https://api.github.com/repos/WebScry/Scry";
    const string listing = "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1";

    const string membership = "https://api.github.com/user/memberships/orgs/WebScry";
    const string refusal = """{"message":"Although you appear to have the correct authorization credentials, the `WebScry` organization has enabled OAuth App access restrictions, meaning that data access to third-parties is limited.","status":"403"}""";

    static FakeHttpHandler Handler(string headRepository = "WebScry/Scry", string push = "true") =>
        new FakeHttpHandler()
            .Get(listing, "[]")
            .Get(
                "https://api.github.com/search/issues?q=is:pr+is:open+author:@me+archived:false&per_page=100",
                """{"total_count":1,"items":[{"number":16,"repository_url":"https://api.github.com/repos/WebScry/Scry","updated_at":"2026-01-01T10:00:00Z"}]}""")
            .Get(
                $"{repository}/pulls/16",
                $$$$"""{"number":16,"state":"open","head":{"ref":"fix","sha":"sha","repo":{"full_name":"{{{{headRepository}}}}","html_url":"https://github.com/{{{{headRepository}}}}"}}}""")
            .Get(
                $"{repository}/actions/workflows?per_page=100",
                """{"workflows":[{"id":30,"name":"Build","path":".github/workflows/build.yml","state":"active"}]}""")
            .Map("GET", membership, refusal, HttpStatusCode.Forbidden)
            .Get(repository, Repository(push));

    [return: Json]
    static string Repository(string push) =>
        $$$"""{"full_name":"WebScry/Scry","html_url":"https://github.com/WebScry/Scry","pushed_at":"2099-01-01T00:00:00Z","default_branch":"main","owner":{"login":"WebScry","type":"Organization"},"permissions":{"pull":true,"push":{{{push}}}}}""";

    static ProviderContext Context(FakeHttpHandler handler, AuthMethod auth = AuthMethod.Device, BuildAccess access = BuildAccess.Change) =>
        ProviderTestHelpers.Context("github", handler, auth: auth) with
        {
            Access = access
        };

    static async Task<ImmutableArray<string>> Discover(ProviderContext context)
    {
        var provider = ProviderTestHelpers.Provider("github");
        await provider.DiscoverPipelines(context, Cancel.None);
        return provider.BlockedBy(context);
    }

    [Test]
    [Arguments(AuthMethod.Device)]
    [Arguments(AuthMethod.Browser)]
    public async Task AnOrganizationTheUserReachesAndTheSignInDoesNotIsFound(AuthMethod auth) =>
        await Assert.That(await Discover(Context(Handler(), auth))).IsEquivalentTo(["WebScry"]);

    /// <summary>
    /// GitHub refuses the same way for an organization that is nothing to do with the user, so one
    /// they can no longer push to, having left it with a pull request still open, is not reported.
    /// </summary>
    [Test]
    public async Task ARepositoryTheUserCanNoLongerPushToIsNot() =>
        await Assert.That(await Discover(Context(Handler(push: "false")))).IsEmpty();

    /// <summary>
    /// A repository the user only collaborates on is left out of the listing too, and so is another
    /// user's. Neither owner is an organization they are in, which GitHub answers with a 404.
    /// </summary>
    [Test]
    public async Task ARepositoryOnlyCollaboratedOnIsNot()
    {
        var handler = Handler().Map("GET", membership, """{"message":"Not Found"}""", HttpStatusCode.NotFound);
        await Assert.That(await Discover(Context(handler))).IsEmpty();
    }

    /// <summary>
    /// Let in, but with the repository not in the listing yet: nothing is in the way of it.
    /// </summary>
    [Test]
    public async Task AnOrganizationThatAnswersIsNot()
    {
        var handler = Handler().Get(membership, """{"state":"active","role":"admin","organization":{"login":"WebScry"}}""");
        await Assert.That(await Discover(Context(handler))).IsEmpty();
    }

    /// <summary>
    /// The usual pull request to an open source project, which nobody has kept the user out of.
    /// Not asked about, so contributing to a dozen projects costs no requests.
    /// </summary>
    [Test]
    public async Task APullRequestFromAForkSaysNothing()
    {
        var handler = Handler(headRepository: "SimonCropp/Scry");
        await Assert.That(await Discover(Context(handler))).IsEmpty();
        await Assert.That(handler.Requests).DoesNotContain($"GET {membership}");
    }

    /// <summary>
    /// A pasted token has no approval to wait for, and one without the repo scope may not ask.
    /// </summary>
    [Test]
    [Arguments(AuthMethod.Token, BuildAccess.Change)]
    [Arguments(AuthMethod.Device, BuildAccess.Watch)]
    [Arguments(AuthMethod.Device, BuildAccess.Unknown)]
    public async Task OnlyASignInWithTheRepoScopeAsks(AuthMethod auth, BuildAccess access)
    {
        var handler = Handler();
        await Assert.That(await Discover(Context(handler, auth, access))).IsEmpty();
        await Assert.That(handler.Requests).DoesNotContain($"GET {membership}");
    }

    /// <summary>
    /// Excluding the organization is how a user whose owner will not approve it is rid of the warning.
    /// </summary>
    [Test]
    public async Task AnExcludedOrganizationIsNotReported()
    {
        var context = Context(Handler()) with
        {
            Filters = [new(FilterKind.Exact, FilterTarget.Org, "WebScry")]
        };
        await Assert.That(await Discover(context)).IsEmpty();
    }

    [Test]
    public async Task OnceGrantedItIsNoLongerReported()
    {
        var handler = Handler();
        var context = Context(handler);
        await Assert.That(await Discover(context)).IsEquivalentTo(["WebScry"]);
        handler.Get(listing, $"[{Repository("true")}]");
        await Assert.That(await Discover(context)).IsEmpty();
    }

    /// <summary>
    /// One failed request neither fails discovery nor takes the warning down until the next.
    /// </summary>
    [Test]
    [Arguments(membership)]
    [Arguments(repository)]
    public async Task AFailedAskKeepsTheLastAnswer(string failing)
    {
        var handler = Handler();
        var context = Context(handler);
        await Discover(context);
        handler.Map("GET", failing, """{"message":"no"}""", HttpStatusCode.InternalServerError);
        await Assert.That(await Discover(context)).IsEquivalentTo(["WebScry"]);
    }

    [Test]
    public async Task AnOrganizationNeverAskedSuccessfullyIsNotReported()
    {
        var handler = Handler();
        handler.Map("GET", membership, """{"message":"no"}""", HttpStatusCode.InternalServerError);
        await Assert.That(await Discover(Context(handler))).IsEmpty();
    }

    /// <summary>
    /// Granting access is done on GitHub, so nothing here hears of it. A refresh reads the listing
    /// again rather than leaving the warning up until the next discovery, ten minutes on; one with
    /// nothing blocked does not, as listing costs the most of any poll.
    /// </summary>
    [Test]
    public async Task ARefreshOnceGrantedClearsTheWarning()
    {
        var connection = Fixtures.GitHub with
        {
            Auth = AuthMethod.Device
        };
        var host = new SessionHost(SessionState.Start(new()
        {
            Connections = [connection],
            ShowPullRequests = false,
            ShowCodeAlerts = false
        }));
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(connection.Id), "token");
        var handler = Handler()
            .Get($"{repository}/actions/runs?branch=fix&event=pull_request&per_page=5", """{"workflow_runs":[]}""")
            .Get($"{repository}/actions/runs?per_page=5", """{"workflow_runs":[]}""")
            .Get($"{repository}/actions/workflows/30/runs?branch=main&per_page=5", """{"workflow_runs":[]}""");
        handler.Map("GET", "https://api.github.com/user", """{"login":"SimonCropp"}""", HttpStatusCode.OK, ("X-OAuth-Scopes", "repo"));
        var poller = new ConnectionPoller(connection.Id, host, secrets, new(), handler, null, () => Fixtures.Now);

        await poller.PollOnce(Cancel.None);
        await Assert.That(host.State.Connection(connection.Id)!.Health).IsEqualTo(ConnectionHealth.Ok);
        await Assert.That(host.State.Connection(connection.Id)!.BlockedBy).IsEquivalentTo(["WebScry"]);

        handler.Get(listing, $"[{Repository("true")}]");
        await poller.PollOnce(Cancel.None);
        await Assert.That(host.State.Connection(connection.Id)!.BlockedBy).IsEmpty();
        await Assert.That(host.State.Connection(connection.Id)!.Pipelines.Single().OwnPullRequestsOnly).IsFalse();

        var listed = handler.Requests.Count(_ => _ == $"GET {listing}");
        await poller.PollOnce(Cancel.None);
        await Assert.That(handler.Requests.Count(_ => _ == $"GET {listing}")).IsEqualTo(listed);
    }
}
