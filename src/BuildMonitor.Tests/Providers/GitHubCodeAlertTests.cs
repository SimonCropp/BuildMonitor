/// <summary>
/// The open code scanning alerts of the repositories discovery watches: an organization's in one
/// request where GitHub lets the user ask it, and a repository at a time everywhere else.
/// </summary>
public class GitHubCodeAlertTests
{
    const string listing = "https://api.github.com/user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member&page=1";

    const string organizationAlerts = "https://api.github.com/orgs/VerifyTests/code-scanning/alerts?state=open&per_page=100&page=1";

    // GitHub's own words for each refusal.
    const string notFound = """{"message":"Not Found","status":"404"}""";
    const string noAnalysis = """{"message":"no analysis found","status":"404"}""";
    const string notAuthorized = """{"message":"You are not authorized to read code scanning alerts.","status":"403"}""";

    static string AlertsOf(string repo, int page = 1) =>
        $"https://api.github.com/repos/{repo}/code-scanning/alerts?state=open&per_page=100&page={page}";

    [return: Json]
    static string Repo(string name, string ownerType, bool push = true, string pushed = "2099-01-01T00:00:00Z")
    {
        var owner = name.Split('/')[0];
        return $$$"""{"full_name":"{{{name}}}","html_url":"https://github.com/{{{name}}}","archived":false,"disabled":false,"pushed_at":"{{{pushed}}}","owner":{"login":"{{{owner}}}","type":"{{{ownerType}}}"},"permissions":{"push":{{{(push ? "true" : "false")}}}}}""";
    }

    [return: Json]
    static string Alert(string repo, int number, [Json] string rule = """{"id":"cs/a-rule","description":"A rule","severity":"warning"}""", bool named = false)
    {
        var repository = named ? $$""","repository":{"full_name":"{{repo}}","html_url":"https://github.com/{{repo}}"}""" : "";
        return $$$"""{"number":{{{number}}},"created_at":"2025-12-29T10:00:00Z","html_url":"https://github.com/{{{repo}}}/security/code-scanning/{{{number}}}","state":"open","rule":{{{rule}}},"tool":{"name":"CodeQL"},"most_recent_instance":{"ref":"refs/heads/main","message":{"text":"What was found."},"location":{"path":"src/File.cs","start_line":{{{number}}}}}{{{repository}}}}""";
    }

    static async Task<(ProviderContext Context, FakeHttpHandler Handler)> Discovered([Json] params string[] repos)
    {
        var handler = new FakeHttpHandler().Get(listing, $"[{string.Join(',', repos)}]");
        foreach (var repo in repos)
        {
            var name = repo.Split('"')[3];
            handler.Get($"https://api.github.com/repos/{name}/actions/workflows?per_page=100", """{"total_count":0,"workflows":[]}""");
        }

        var context = ProviderTestHelpers.Context("github", handler);
        await ProviderTestHelpers.Provider("github").DiscoverPipelines(context, Cancel.None);
        handler.Requests.Clear();
        return (context, handler);
    }

    static Task<IReadOnlyList<CodeAlert>> Fetch(ProviderContext context) =>
        ProviderTestHelpers.Provider("github").FetchCodeAlerts(context, Cancel.None);

    static List<string> Asked(FakeHttpHandler handler) =>
        [.. handler.Requests.Select(_ => _.Split('\n')[0]).Order(StringComparer.Ordinal)];

    /// <summary>
    /// An organization's repositories are asked for together, and a user's each on its own. An
    /// alert of a repository the builds list does not watch, which the organization's listing holds
    /// all the same, is left out.
    /// </summary>
    [Test]
    public async Task AnOrganizationIsOneRequestAndAUsersRepositoriesOneEach()
    {
        var (context, handler) = await Discovered(
            Repo("VerifyTests/Verify", "Organization"),
            Repo("VerifyTests/DiffEngine", "Organization"),
            Repo("SimonCropp/Polyfill", "User"));
        handler
            .Get(
                organizationAlerts,
                $"""
                 [
                   {Alert("VerifyTests/Verify", 4, """{"id":"cs/sql-injection","description":"SQL query built from\nuser-controlled sources","severity":"error","security_severity_level":"high"}""", named: true)},
                   {Alert("VerifyTests/Archived", 1, named: true)}
                 ]
                 """)
            .Get(
                AlertsOf("SimonCropp/Polyfill"),
                """[{"number":12,"created_at":"2025-12-30T10:00:00Z","html_url":"https://github.com/SimonCropp/Polyfill/security/code-scanning/12","rule":{"id":"PinnedDependenciesID","description":null,"severity":null},"tool":{"name":"Scorecard"},"most_recent_instance":{"message":{"text":" "},"location":null}}]""");

        var alerts = await Fetch(context);

        await Verify(new
        {
            alerts,
            requests = Asked(handler)
        });
    }

    /// <summary>
    /// A member who is not an owner is refused the organization's listing with a 404, which taken
    /// for no alerts would hide every one of an organization the user can still read a repository at
    /// a time.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.NotFound, notFound)]
    [Arguments(HttpStatusCode.Forbidden, notAuthorized)]
    public async Task ARefusedOrganizationIsAskedByRepository(HttpStatusCode status, string body)
    {
        var (context, handler) = await Discovered(
            Repo("VerifyTests/Verify", "Organization"),
            Repo("VerifyTests/DiffEngine", "Organization"));
        handler
            .Map("GET", organizationAlerts, body, status)
            .Get(AlertsOf("VerifyTests/Verify"), $"[{Alert("VerifyTests/Verify", 4)}]")
            .Get(AlertsOf("VerifyTests/DiffEngine"), "[]");

        var alerts = await Fetch(context);

        await Assert.That(alerts.Single().Url).IsEqualTo("https://github.com/VerifyTests/Verify/security/code-scanning/4");
        await Assert.That(alerts.Single().RepoName).IsEqualTo("VerifyTests/Verify");
        await Assert.That(handler.Requests.Count).IsEqualTo(3);
    }

    /// <summary>
    /// No scanning set up, and one the user may not read, are not faults to report: they add
    /// nothing, and the rest are listed. One the user cannot write to would be refused, so it is not
    /// asked.
    /// </summary>
    [Test]
    public async Task ARepositoryThatCannotAnswerAddsNothing()
    {
        var (context, handler) = await Discovered(
            Repo("SimonCropp/Polyfill", "User"),
            Repo("SimonCropp/Unscanned", "User"),
            Repo("SimonCropp/Private", "User"),
            Repo("someone/Theirs", "User", push: false));
        handler
            .Get(AlertsOf("SimonCropp/Polyfill"), $"[{Alert("SimonCropp/Polyfill", 1)}]")
            .Map("GET", AlertsOf("SimonCropp/Unscanned"), noAnalysis, HttpStatusCode.NotFound)
            .Map("GET", AlertsOf("SimonCropp/Private"), notAuthorized, HttpStatusCode.Forbidden);

        var alerts = await Fetch(context);

        await Assert.That(alerts.Select(_ => _.RepoName)).IsEquivalentTo(["SimonCropp/Polyfill"]);
        await Assert.That(Asked(handler).Any(_ => _.Contains("someone/Theirs", StringComparison.Ordinal))).IsFalse();
    }

    /// <summary>
    /// One repository GitHub failed to serve keeps the alerts it last had, rather than reading as
    /// fixed until the next poll, while the others are as they are now.
    /// </summary>
    [Test]
    public async Task ARepositoryThatFailsKeepsWhatItHad()
    {
        var (context, handler) = await Discovered(
            Repo("SimonCropp/Polyfill", "User"),
            Repo("SimonCropp/BuildMonitor", "User"));
        handler
            .Get(AlertsOf("SimonCropp/Polyfill"), $"[{Alert("SimonCropp/Polyfill", 1)}]")
            .Get(AlertsOf("SimonCropp/BuildMonitor"), $"[{Alert("SimonCropp/BuildMonitor", 2)}]");
        await Fetch(context);
        handler
            .Map("GET", AlertsOf("SimonCropp/Polyfill"), "upstream gone", HttpStatusCode.BadGateway)
            .Get(AlertsOf("SimonCropp/BuildMonitor"), "[]");

        var alerts = await Fetch(context);

        await Assert.That(alerts.Select(_ => _.RepoName)).IsEquivalentTo(["SimonCropp/Polyfill"]);
    }

    /// <summary>
    /// The same of an organization's one listing, which stands for every repository it has.
    /// </summary>
    [Test]
    public async Task AnOrganizationThatFailsKeepsWhatItHad()
    {
        var (context, handler) = await Discovered(
            Repo("VerifyTests/Verify", "Organization"),
            Repo("VerifyTests/DiffEngine", "Organization"),
            Repo("SimonCropp/Polyfill", "User"));
        handler
            .Get(organizationAlerts, $"[{Alert("VerifyTests/Verify", 4, named: true)}]")
            .Get(AlertsOf("SimonCropp/Polyfill"), "[]");
        await Fetch(context);
        handler.Map("GET", organizationAlerts, "upstream gone", HttpStatusCode.BadGateway);

        var alerts = await Fetch(context);

        await Assert.That(alerts.Select(_ => _.RepoName)).IsEquivalentTo(["VerifyTests/Verify"]);
    }

    /// <summary>
    /// With nothing answered there is nothing new to say, so the poll fails and says why.
    /// </summary>
    [Test]
    public async Task EveryRequestFailingFailsThePoll()
    {
        var (context, handler) = await Discovered(Repo("SimonCropp/Polyfill", "User"));
        handler.Map("GET", AlertsOf("SimonCropp/Polyfill"), "upstream gone", HttpStatusCode.BadGateway);

        await Assert.That(async () => await Fetch(context)).Throws<HttpRequestException>();
    }

    /// <summary>
    /// A spent limit is not one repository's failure, so it is thrown for the poller to wait out
    /// even where others answered.
    /// </summary>
    [Test]
    public async Task ASpentLimitFailsThePoll()
    {
        var (context, handler) = await Discovered(
            Repo("SimonCropp/Polyfill", "User"),
            Repo("SimonCropp/BuildMonitor", "User"));
        handler
            .Get(AlertsOf("SimonCropp/BuildMonitor"), "[]")
            .Map("GET", AlertsOf("SimonCropp/Polyfill"), """{"message":"You have exceeded a secondary rate limit."}""", HttpStatusCode.Forbidden);

        await Assert.That(async () => await Fetch(context)).Throws<RateLimitException>();
    }

    /// <summary>
    /// A full page is followed by the next, and an alert found between the two requests, which moves
    /// the last of the first page onto the second, is listed once.
    /// </summary>
    [Test]
    public async Task EveryPageIsReadAndEachAlertListedOnce()
    {
        const string repo = "SimonCropp/Polyfill";
        var (context, handler) = await Discovered(Repo(repo, "User"));
        handler
            .Get(AlertsOf(repo), $"[{string.Join(',', Enumerable.Range(1, 100).Select(_ => Alert(repo, _)))}]")
            .Get(AlertsOf(repo, page: 2), $"[{Alert(repo, 100)},{Alert(repo, 101)}]");

        var alerts = await Fetch(context);

        await Assert.That(alerts.Count).IsEqualTo(101);
        await Assert.That(handler.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// The security rating where there is one, which is what GitHub shows, over the plain severity
    /// CodeQL gives the same rule.
    /// </summary>
    [Test]
    [Arguments("error", "critical", "Critical")]
    [Arguments("warning", "medium", "Medium")]
    [Arguments("error", null, "Error")]
    [Arguments("warning", null, "Warning")]
    [Arguments("note", null, "Note")]
    [Arguments("none", null, "Unrated")]
    [Arguments("something new", null, "Unrated")]
    public async Task TheSecurityRatingWins(string severity, string? security, string expected)
    {
        const string repo = "SimonCropp/Polyfill";
        var (context, handler) = await Discovered(Repo(repo, "User"));
        var rating = security is null ? "null" : $"\"{security}\"";
        handler.Get(AlertsOf(repo), $"[{Alert(repo, 1, $$"""{"id":"a","description":"b","severity":"{{severity}}","security_severity_level":{{rating}}}""")}]");

        var alerts = await Fetch(context);

        await Assert.That(alerts.Single().Severity.ToString()).IsEqualTo(expected);
    }

    /// <summary>
    /// Asked before any discovery, it does not know what to ask, and an empty list would claim there
    /// was nothing to find.
    /// </summary>
    [Test]
    public async Task BeforeADiscoveryItFails() =>
        await Assert.That(async () => await Fetch(ProviderTestHelpers.Context("github", new()))).Throws<InvalidOperationException>();
}
