public class HttpJsonTests
{
    static HttpJson AzureDevOps(FakeHttpHandler handler, RateBudget? budget = null) =>
        new(handler, new("https://dev.azure.com/org/"), AuthScheme.BasicEmptyUserToken, "secret", null, budget: budget);

    static HttpJson GitHub(FakeHttpHandler handler, RateBudget? budget = null) =>
        new(handler, new("https://api.github.com/"), AuthScheme.Bearer, "secret", null, budget: budget);

    [Test]
    public async Task ASignInPageAfterARedirectIsAnAuthFailure()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://dev.azure.com/org/_apis/projects", "<html>Sign in</html>", landedOn: "https://spsprodcus4.vssps.visualstudio.com/_signin?realm=dev.azure.com");
        using var client = AzureDevOps(handler);
        await Assert.That(async () => await client.GetText("_apis/projects", Cancel.None)).Throws<AuthException>();
    }

    [Test]
    public async Task ANonAuthoritativeHtmlPageIsAnAuthFailure()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://dev.azure.com/org/_apis/projects", "<html>Sign in</html>", HttpStatusCode.NonAuthoritativeInformation);
        using var client = AzureDevOps(handler);
        await Assert.That(async () => await client.GetText("_apis/projects", Cancel.None)).Throws<AuthException>();
    }

    [Test]
    public async Task HtmlFromTheSameServerIsNotAnAuthFailure()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://dev.azure.com/org/_apis/projects", "<html>Maintenance</html>");
        using var client = AzureDevOps(handler);
        await Assert.That(await client.GetText("_apis/projects", Cancel.None)).IsEqualTo("<html>Maintenance</html>");
    }

    [Test]
    public async Task ASignInPageWhereJsonWasExpectedIsStillAnAuthFailure()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://dev.azure.com/org/_apis/projects", "<html>Sign in</html>", landedOn: "https://spsprodcus4.vssps.visualstudio.com/_signin?realm=dev.azure.com");
        using var client = AzureDevOps(handler);
        await Assert.That(() => client.Get("_apis/projects", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, Cancel.None)).Throws<AuthException>();
    }

    [Test]
    public async Task HtmlWhereJsonWasExpectedSaysWhatArrived()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://dev.azure.com/org/_apis/projects", "<html>\n  <title>Maintenance</title>\n</html>");
        using var client = AzureDevOps(handler);
        var exception = await Assert.That(() => client.Get("_apis/projects", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(exception!.Message).IsEqualTo("200 OK from https://dev.azure.com/org/_apis/projects: text/html where JSON was expected: <html> <title>Maintenance</title> </html>");
        await Assert.That(exception.StatusCode).IsNull();
    }

    [Test]
    public async Task HtmlWhereJsonWasExpectedIsNotCached()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://dev.azure.com/org/_apis/projects", "<html>Maintenance</html>", HttpStatusCode.OK, null, ("ETag", "\"abc\""));
        using var client = AzureDevOps(handler);
        await Assert.That(() => client.Get("_apis/projects", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(client.IsCached("_apis/projects")).IsFalse();
    }

    [Test]
    public async Task HtmlWhereJsonWasExpectedFromASendSaysWhatArrived()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("POST", "https://dev.azure.com/org/_apis/projects", "<html>Maintenance</html>");
        using var client = AzureDevOps(handler);
        var exception = await Assert.That(() => client.Send(HttpMethod.Post, "_apis/projects", null, AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(exception!.Message).IsEqualTo("200 OK from https://dev.azure.com/org/_apis/projects: text/html where JSON was expected: <html>Maintenance</html>");
    }

    [Test]
    public async Task ALogAcceptsOnlyWhatItAsksFor()
    {
        var handler = new FakeHttpHandler()
            .Get("https://dev.azure.com/org/_apis/build/builds/1/logs/2", "line one\nline two");
        using var client = AzureDevOps(handler);
        await Assert.That(await client.GetLog("_apis/build/builds/1/logs/2", Cancel.None, "text/plain")).IsEqualTo("line one\nline two");
        await Assert.That(handler.RequestHeaders.Single().Accept.ToString()).IsEqualTo("text/plain");
    }

    [Test]
    public async Task ALogIsNotCached()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://dev.azure.com/org/_apis/build/builds/1/logs/2", "log", HttpStatusCode.OK, ("ETag", "\"abc\""));
        using var client = AzureDevOps(handler);
        await client.GetLog("_apis/build/builds/1/logs/2", Cancel.None);
        await Assert.That(client.IsCached("_apis/build/builds/1/logs/2")).IsFalse();
    }

    [Test]
    public async Task AWebPageWhereALogWasExpectedIsRefused()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://dev.azure.com/org/_apis/build/builds/1/logs/2", "<html>Maintenance</html>");
        using var client = AzureDevOps(handler);
        var exception = await Assert.That(async () => await client.GetLog("_apis/build/builds/1/logs/2", Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(exception!.Message).IsEqualTo("200 OK from https://dev.azure.com/org/_apis/build/builds/1/logs/2: text/html where a log was expected: <html>Maintenance</html>");
    }

    [Test]
    public async Task ADownloadAcceptsOnlyWhatItAsksFor()
    {
        var handler = new FakeHttpHandler()
            .MapBytes("GET", "https://api.github.com/repos/o/r/actions/artifacts/9/zip", [1, 2, 3, 4]);
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        var written = await client.Download("repos/o/r/actions/artifacts/9/zip", destination, 1024, Cancel.None, "application/zip");
        await Assert.That(written).IsEqualTo(4);
        await Assert.That(destination.ToArray()).IsEquivalentTo(new byte[] {1, 2, 3, 4});
        await Assert.That(handler.RequestHeaders.Single().Accept.ToString()).IsEqualTo("application/zip");
    }

    /// <summary>
    /// The client asks for JSON by default, and a file endpoint that honours it answers with a
    /// description of the file rather than the file, so a download must always replace it.
    /// </summary>
    [Test]
    public async Task ADownloadWithNoAcceptAsksForAnything()
    {
        var handler = new FakeHttpHandler()
            .MapBytes("GET", "https://api.github.com/artifact", [7]);
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        await client.Download("artifact", destination, 1024, Cancel.None);
        await Assert.That(handler.RequestHeaders.Single().Accept.ToString()).IsEqualTo("*/*");
    }

    [Test]
    public async Task ADownloadIsNotCached()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/artifact", "zip", HttpStatusCode.OK, ("ETag", "\"abc\""));
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        await client.Download("artifact", destination, 1024, Cancel.None);
        await Assert.That(client.IsCached("artifact")).IsFalse();
    }

    [Test]
    public async Task ADownloadIsCountedAgainstTheBudget()
    {
        var budget = new RateBudget(() => Fixtures.Now);
        var handler = new FakeHttpHandler()
            .MapBytes("GET", "https://api.github.com/artifact", [1, 2, 3]);
        using var client = GitHub(handler, budget);
        using var destination = new MemoryStream();
        await client.Download("artifact", destination, 1024, Cancel.None);
        await Assert.That(budget.SentCount).IsEqualTo(1);
    }

    [Test]
    public async Task AWebPageWhereAFileWasExpectedIsRefused()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://api.github.com/artifact", "<html>Maintenance</html>");
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        var exception = await Assert.That(() => client.Download("artifact", destination, 1024, Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(exception!.Message).IsEqualTo("200 OK from https://api.github.com/artifact: text/html where a file was expected: <html>Maintenance</html>");
    }

    [Test]
    public async Task ADeclaredLengthOverTheLimitIsRefusedBeforeReading()
    {
        var handler = new FakeHttpHandler()
            .MapBytes("GET", "https://api.github.com/artifact", [1, 2, 3, 4, 5, 6, 7, 8]);
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        var exception = await Assert.That(() => client.Download("artifact", destination, 4, Cancel.None)).Throws<ArtifactTooLargeException>();
        await Assert.That(exception!.Declared).IsEqualTo(8);
        await Assert.That(exception.Message).IsEqualTo("8 B, over the 4 B allowed for it");
        // Nothing was copied, so the caller has no partial file to clear up in this case.
        await Assert.That(destination.Length).IsEqualTo(0);
    }

    /// <summary>
    /// The Jenkins case: no Content-Length to weigh up front, so the limit has to be held while
    /// copying.
    /// </summary>
    [Test]
    public async Task ADownloadWithNoDeclaredLengthStopsAtTheLimit()
    {
        var handler = new FakeHttpHandler()
            .MapBytes("GET", "https://api.github.com/artifact", new byte[200000], declareLength: false);
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        var exception = await Assert.That(() => client.Download("artifact", destination, 1024, Cancel.None)).Throws<ArtifactTooLargeException>();
        await Assert.That(exception!.Declared).IsNull();
        await Assert.That(exception.Message).IsEqualTo("Over the 1 KB allowed for it");
    }

    [Test]
    public async Task ADownloadOfExactlyTheLimitIsKept()
    {
        var handler = new FakeHttpHandler()
            .MapBytes("GET", "https://api.github.com/artifact", [1, 2, 3, 4], declareLength: false);
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        await Assert.That(await client.Download("artifact", destination, 4, Cancel.None)).IsEqualTo(4);
    }

    [Test]
    public async Task ARefusedDownloadIsAnAuthFailure()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/artifact", """{"message":"Bad credentials"}""", HttpStatusCode.Unauthorized);
        using var client = GitHub(handler);
        using var destination = new MemoryStream();
        await Assert.That(() => client.Download("artifact", destination, 1024, Cancel.None)).Throws<AuthException>();
    }

    [Test]
    public async Task ABitbucketResetIsTheSecondsLeftInTheWindow()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.bitbucket.org/2.0/repositories/workspace", "{}", HttpStatusCode.TooManyRequests, ("X-RateLimit-Limit", "1000, 1000;w=3600"), ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", "960"));
        using var client = new HttpJson(handler, new("https://api.bitbucket.org/2.0/"), AuthScheme.BasicEmailToken, "secret", "simon@example.com");
        var exception = await Assert.That(async () => await client.GetText("repositories/workspace", Cancel.None)).Throws<RateLimitException>();
        await Assert.That(exception!.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(960));
    }

    [Test]
    public async Task AResetInThePastNamesNoTime()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", "{}", HttpStatusCode.TooManyRequests, ("X-RateLimit-Remaining", "0"), ("X-RateLimit-Reset", "1700000000"));
        using var client = GitHub(handler);
        var exception = await Assert.That(async () => await client.GetText("user", Cancel.None)).Throws<RateLimitException>();
        await Assert.That(exception!.RetryAfter).IsNull();
    }

    [Test]
    public async Task ASecondaryRateLimitIsNotAnAuthFailure()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"message":"You have exceeded a secondary rate limit. Please wait a few minutes before you try again."}""", HttpStatusCode.Forbidden, ("X-RateLimit-Remaining", "4000"));
        using var client = GitHub(handler);
        var exception = await Assert.That(async () => await client.GetText("user", Cancel.None)).Throws<RateLimitException>();
        await Assert.That(exception!.RetryAfter).IsNull();
    }

    [Test]
    public async Task AForbiddenWithRetryAfterIsARateLimit()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", "{}", HttpStatusCode.Forbidden, ("Retry-After", "60"));
        using var client = GitHub(handler);
        var exception = await Assert.That(async () => await client.GetText("user", Cancel.None)).Throws<RateLimitException>();
        await Assert.That(exception!.RetryAfter).IsEqualTo(TimeSpan.FromSeconds(60));
    }

    [Test]
    public async Task TooManyRequestsWithQuotaLeftDoesNotWaitForTheReset()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", "{}", HttpStatusCode.TooManyRequests, ("X-RateLimit-Remaining", "4000"), ("X-RateLimit-Reset", "4102444800"));
        using var client = GitHub(handler);
        var exception = await Assert.That(async () => await client.GetText("user", Cancel.None)).Throws<RateLimitException>();
        await Assert.That(exception!.RetryAfter).IsNull();
    }

    [Test]
    public async Task AForbiddenIsAnAuthExceptionWithItsStatus()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/orgs/x/repos", """{"message":"Resource protected by organization SAML enforcement."}""", HttpStatusCode.Forbidden);
        using var client = GitHub(handler);
        var exception = await Assert.That(async () => await client.GetText("orgs/x/repos", Cancel.None)).Throws<AuthException>();
        await Assert.That(exception!.Status).IsEqualTo(HttpStatusCode.Forbidden);
    }

    [Test]
    public async Task ANotModifiedStillRecordsTheQuota()
    {
        var budget = new RateBudget(() => Fixtures.Now);
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("ETag", "\"abc\""), ("X-RateLimit-Limit", "5000"), ("X-RateLimit-Remaining", "4984"), ("X-RateLimit-Reset", "4102444800"));
        using var client = GitHub(handler, budget);
        await client.GetText("user", Cancel.None);
        handler.Map("GET", "https://api.github.com/user", "", HttpStatusCode.NotModified, ("X-RateLimit-Limit", "5000"), ("X-RateLimit-Remaining", "4983"), ("X-RateLimit-Reset", "4102444800"));
        await client.GetText("user", Cancel.None);
        await Assert.That(budget.SentCount).IsEqualTo(2);
        await Assert.That(budget.State.Remaining).IsEqualTo(4983d);
    }

    [Test]
    public async Task ARetryAfterOnASuccessPausesTheBudget()
    {
        var budget = new RateBudget(() => Fixtures.Now);
        var handler = new FakeHttpHandler()
            .Map("GET", "https://dev.azure.com/org/_apis/projects", "{}", HttpStatusCode.OK, ("Retry-After", "30"), ("X-RateLimit-Cost", "0.04905"));
        using var client = AzureDevOps(handler, budget);
        await client.GetText("_apis/projects", Cancel.None);
        await Assert.That(budget.State.PausedUntil).IsEqualTo(Fixtures.Now.AddSeconds(30));
        await Assert.That(budget.CostTotal).IsEqualTo(0.04905);
    }

    /// <summary>
    /// GitHub's search has thirty requests a minute of its own. Its 29 left, read as the hourly
    /// limit's, made the connection look all but out of requests.
    /// </summary>
    [Test]
    public async Task ASearchDoesNotSpeakForTheHourlyLimit()
    {
        var budget = new RateBudget(() => Fixtures.Now);
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("X-RateLimit-Limit", "5000"), ("X-RateLimit-Remaining", "4984"), ("X-RateLimit-Used", "16"), ("X-RateLimit-Reset", "4102444800"), ("X-RateLimit-Resource", "core"))
            .Map("GET", "https://api.github.com/search/issues?q=is:pr", """{"items":[]}""", HttpStatusCode.OK, ("X-RateLimit-Limit", "30"), ("X-RateLimit-Remaining", "29"), ("X-RateLimit-Used", "1"), ("X-RateLimit-Reset", "4102444800"), ("X-RateLimit-Resource", "search"));
        using var client = GitHub(handler, budget);
        await client.GetText("user", Cancel.None);
        await client.GetText("search/issues?q=is:pr", Cancel.None);
        await Assert.That(budget.State.Remaining).IsEqualTo(4984d);
    }

    [Test]
    public async Task ANotModifiedHandsBackTheValueAlreadyParsed()
    {
        // Kept as bytes, a large account's bodies ran to tens of megabytes, and each 304 parsed its
        // body again.
        var handler = new FakeHttpHandler()
            .Map("GET", "https://dev.azure.com/org/_apis/projects", """{"count":1,"value":[{"id":"p1","name":"Web"}]}""", HttpStatusCode.OK, ("ETag", "\"abc\""));
        using var client = AzureDevOps(handler);
        var first = await client.Get("_apis/projects", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, Cancel.None);
        handler.Map("GET", "https://dev.azure.com/org/_apis/projects", "", HttpStatusCode.NotModified);
        var second = await client.Get("_apis/projects", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, Cancel.None);

        await Assert.That(ReferenceEquals(first, second)).IsTrue();
        await Assert.That(handler.Requests[^1]).Contains("If-None-Match: \"abc\"");
    }

    [Test]
    public async Task ANotModifiedHandsBackWhatWasKept()
    {
        // Cut down once, as the body arrives, and cached cut down: a 304 has no body to cut again.
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("ETag", "\"abc\""));
        using var client = GitHub(handler);
        var kept = 0;
        string[] Keep(GitHubUser user)
        {
            kept++;
            return [user.Login];
        }

        var first = await client.Get("user", GitHubContext.Default.GitHubUser, Keep, Cancel.None);
        handler.Map("GET", "https://api.github.com/user", "", HttpStatusCode.NotModified);
        var second = await client.Get("user", GitHubContext.Default.GitHubUser, Keep, Cancel.None);

        await Assert.That(ReferenceEquals(first, second)).IsTrue();
        await Assert.That(second).IsEquivalentTo(["simon"]);
        await Assert.That(kept).IsEqualTo(1);
        await Assert.That(handler.Requests[^1]).Contains("If-None-Match: \"abc\"");
    }

    [Test]
    public async Task ABodyThatDoesNotParseIsNotCached()
    {
        // Kept, every 304 after it would fail the same way with no request able to fix it.
        var handler = new FakeHttpHandler()
            .Map("GET", "https://dev.azure.com/org/_apis/projects", """{"count":1,"value":"not a list"}""", HttpStatusCode.OK, ("ETag", "\"abc\""));
        using var client = AzureDevOps(handler);
        await Assert.That(() => client.Get("_apis/projects", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(client.IsCached("_apis/projects")).IsFalse();
    }

    [Test]
    public async Task AHeaderIsReadWithoutRevalidating()
    {
        // Which headers a 304 repeats is up to the service.
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"login":"simon"}""", HttpStatusCode.OK, ("ETag", "\"abc\""), ("X-OAuth-Scopes", "repo, read:org"));
        using var client = GitHub(handler);
        await client.Get("user", GitHubContext.Default.GitHubUser, Cancel.None);
        var scopes = await client.GetHeader("user", "X-OAuth-Scopes", Cancel.None);
        var missing = await client.GetHeader("user", "X-Accepted-OAuth-Scopes", Cancel.None);
        await Verify(new
        {
            scopes,
            missing,
            requests = handler.Requests
        })
        .Snapshot(
            """
            {
              scopes: repo, read:org,
              requests: [
                GET https://api.github.com/user,
                GET https://api.github.com/user,
                GET https://api.github.com/user
              ]
            }
            """);
    }

    [Test]
    public async Task AHeaderOfARefusedRequestIsAnAuthFailure()
    {
        var handler = new FakeHttpHandler()
            .Map("GET", "https://api.github.com/user", """{"message":"Bad credentials"}""", HttpStatusCode.Unauthorized);
        using var client = GitHub(handler);
        await Assert.That(() => client.GetHeader("user", "X-OAuth-Scopes", Cancel.None)).Throws<AuthException>();
    }

    /// <summary>
    /// Azure DevOps names the threshold it is nearing in X-RateLimit-Resource too, for people to
    /// read. Taken for one of GitHub's separate buckets, every rate header it sent was dropped, so a
    /// connection running into its limit was never seen to.
    /// </summary>
    [Test]
    public async Task AzureDevOpsSpeaksForTheConnectionWhateverItsResource()
    {
        var budget = new RateBudget(() => Fixtures.Now);
        var handler = new FakeHttpHandler()
            .Map("GET", "https://dev.azure.com/org/_apis/projects", "{}", HttpStatusCode.OK, ("X-RateLimit-Resource", "ATCPU"), ("X-RateLimit-Limit", "200"), ("X-RateLimit-Remaining", "12.5"), ("X-RateLimit-Reset", "4102444800"), ("X-RateLimit-Cost", "0.04905"));
        using var client = AzureDevOps(handler, budget);
        await client.GetText("_apis/projects", Cancel.None);
        await Assert.That(budget.State.Remaining).IsEqualTo(12.5d);
        await Assert.That(budget.CostTotal).IsEqualTo(0.04905);
    }

    /// <summary>
    /// The credential was a default header of the client, so it went with every request, wherever
    /// the URL pointed: Jenkins and GoCD hand out URLs written from their own configured root URL.
    /// </summary>
    [Test]
    [Arguments("https://api.github.com/user", true)]
    [Arguments("https://evil.example.com/user", false)]
    [Arguments("http://api.github.com/user", false)]
    [Arguments("https://api.github.com:8443/user", false)]
    public async Task TheCredentialGoesOnlyToTheConnectionsOwnOrigin(string url, bool sent)
    {
        var handler = new FakeHttpHandler()
            .Get(url, "{}");
        using var client = GitHub(handler);
        await client.GetText(url, Cancel.None);
        await Assert.That(handler.RequestHeaders.Single().Authorization is not null).IsEqualTo(sent);
    }

    [Test]
    public async Task ATokenInAHeaderOfItsOwnGoesOnlyToTheConnectionsOwnOrigin()
    {
        var handler = new FakeHttpHandler()
            .Get("https://gitlab.example.com/api/v4/projects", "[]")
            .Get("https://elsewhere.example.com/api/v4/projects", "[]");
        using var client = new HttpJson(handler, new("https://gitlab.example.com/api/v4/"), AuthScheme.HeaderPrivateToken, "secret", null);
        await client.GetText("projects", Cancel.None);
        await client.GetText("https://elsewhere.example.com/api/v4/projects", Cancel.None);
        await Assert.That(handler.RequestHeaders[0].Contains("PRIVATE-TOKEN")).IsTrue();
        await Assert.That(handler.RequestHeaders[1].Contains("PRIVATE-TOKEN")).IsFalse();
    }

    /// <summary>
    /// Up from plain HTTP to HTTPS on the same host is the same server, and the credential is safer
    /// for the move.
    /// </summary>
    [Test]
    public async Task AConnectionOverHttpSendsItsCredentialToTheSameHostOverHttps()
    {
        var handler = new FakeHttpHandler()
            .Get("https://ci.example.com/me/api/json", "{}");
        using var client = new HttpJson(handler, new("http://ci.example.com/"), AuthScheme.BasicUserToken, "secret", "simon");
        await client.GetText("https://ci.example.com/me/api/json", Cancel.None);
        await Assert.That(handler.RequestHeaders.Single().Authorization).IsNotNull();
    }

    [Test]
    [Arguments("https://org.visualstudio.com/_apis/projects", true)]
    [Arguments("https://vsblobprodcus3.vsblob.vsassets.io/b/content", true)]
    [Arguments("http://org.visualstudio.com/_apis/projects", false)]
    [Arguments("https://notvisualstudio.com/_apis/projects", false)]
    public async Task AzureDevOpsSendsItsCredentialToItsOtherHosts(string url, bool sent)
    {
        var handler = new FakeHttpHandler()
            .Get(url, "{}");
        using var client = AzureDevOps(handler);
        await client.GetText(url, Cancel.None);
        await Assert.That(handler.RequestHeaders.Single().Authorization is not null).IsEqualTo(sent);
    }

    /// <summary>
    /// The deadline cancelled the call's token, which every caller reads as the app stopping the
    /// call: a probe or a discovery that timed out failed the whole poll, where any other failure of
    /// theirs is logged and passed over.
    /// </summary>
    [Test]
    public async Task ADeadlineThatPassesIsATimeout()
    {
        using var client = new HttpJson(new StalledHttpHandler(), new("https://api.github.com/"), AuthScheme.Bearer, "secret", null, timeout: TimeSpan.FromMilliseconds(100));
        var exception = await Assert.That(async () => await client.GetText("user", Cancel.None)).Throws<TimeoutException>();
        await Assert.That(exception!.Message).StartsWith("Nothing arrived from https://api.github.com/user for ");
        await Assert.That(exception.InnerException).IsAssignableTo<OperationCanceledException>();
    }

    [Test]
    public async Task ASendWhoseDeadlinePassesIsATimeout()
    {
        using var client = new HttpJson(new StalledHttpHandler(), new("https://ci.example.com/"), AuthScheme.BasicUserToken, "secret", "simon", timeout: TimeSpan.FromMilliseconds(100));
        await Assert.That(async () => await client.Send(HttpMethod.Post, "job/x/build", new StringContent(""), Cancel.None)).Throws<TimeoutException>();
        await Assert.That(async () => await client.TrySend(HttpMethod.Post, "job/x/build", new StringContent(""), Cancel.None)).Throws<TimeoutException>();
    }

    /// <summary>
    /// The body is read under the deadline too, which a download pushes out per chunk: a file that
    /// stops arriving part way is a timeout, not a cancellation.
    /// </summary>
    [Test]
    public async Task ADownloadThatStopsArrivingIsATimeout()
    {
        using var client = new HttpJson(new StalledHttpHandler(midBody: true), new("https://api.github.com/"), AuthScheme.Bearer, "secret", null, timeout: TimeSpan.FromMilliseconds(100));
        using var destination = new MemoryStream();
        await Assert.That(async () => await client.Download("artifact", destination, 1024, Cancel.None)).Throws<TimeoutException>();
        await Assert.That(destination.Length).IsEqualTo(1);
    }

    [Test]
    public async Task TheCallerCancellingIsStillACancellation()
    {
        using var client = new HttpJson(new StalledHttpHandler(), new("https://api.github.com/"), AuthScheme.Bearer, "secret", null);
        using var cancel = new CancelSource(TimeSpan.FromMilliseconds(100));
        await Assert.That(async () => await client.GetText("user", cancel.Token)).Throws<OperationCanceledException>();
    }

    /// <summary>
    /// A build that archives an HTML report has a web page for an artifact, and every one was
    /// refused as a sign in page saved under its name.
    /// </summary>
    [Test]
    public async Task AnArtifactThatIsAWebPageIsDownloaded()
    {
        var handler = new FakeHttpHandler()
            .MapBytes("GET", "https://ci.example.com/job/x/3/artifact/coverage/index.html", "<html>Coverage</html>"u8.ToArray(), "text/html");
        using var client = new HttpJson(handler, new("https://ci.example.com/"), AuthScheme.BasicUserToken, "secret", "simon");
        using var destination = new MemoryStream();
        await client.Download("job/x/3/artifact/coverage/index.html", destination, 1024, Cancel.None);
        await Assert.That(Encoding.UTF8.GetString(destination.ToArray())).IsEqualTo("<html>Coverage</html>");
    }

    /// <summary>
    /// A page asked for by name that arrives from somewhere else, such as a server's sign in page,
    /// is still standing in for the file.
    /// </summary>
    [Test]
    public async Task AWebPageArtifactThatWasRedirectedIsRefused()
    {
        var handler = new FakeHttpHandler()
            .MapHtml("GET", "https://ci.example.com/job/x/3/artifact/coverage/index.html", "<html>Log in</html>", landedOn: "https://ci.example.com/login?from=%2Fjob%2Fx");
        using var client = new HttpJson(handler, new("https://ci.example.com/"), AuthScheme.BasicUserToken, "secret", "simon");
        using var destination = new MemoryStream();
        var exception = await Assert.That(() => client.Download("job/x/3/artifact/coverage/index.html", destination, 1024, Cancel.None)).Throws<HttpRequestException>();
        await Assert.That(exception!.Message).Contains("text/html where a file was expected");
    }
}
