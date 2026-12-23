/// <summary>
/// Runs each provider against its real service, reading only. The tests are explicit, so a normal
/// run never includes them. Each reads its credential from the environment or user secrets, so
/// the wire format is checked without any credential reaching the repository.
/// <para>
/// Settings are <c>BUILDMONITOR_{PROVIDER}_TOKEN</c>, plus <c>_SERVER</c>, <c>_USER</c> and
/// <c>_SCOPE_{ID}</c> where the provider needs them, and <c>_PIPELINE</c> to name a sandbox.
/// PROVIDER is the descriptor id upper cased with hyphens as underscores, so Azure DevOps reads
/// <c>BUILDMONITOR_AZURE_DEVOPS_TOKEN</c>. docs/live-tests.md lists them all.
/// </para>
/// </summary>
[Explicit]
public class LiveReadTests
{
    // GitLab and Octopus have no cheap call that says whether anything changed.
    static ImmutableHashSet<string> withoutActivity = ["gitlab", "octopus"];

    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task SignIn(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var memory = new ProviderMemory();
        var test = await live.Provider.Test(live.Context(memory), cancel);
        var access = await live.Provider.Access(live.Context(memory), cancel);
        LiveLog.Line($"{providerId}: signed in, access {access}, the connection test reports {test.Access}");
        LiveLog.Detail($"{providerId}: {test.Describe(live.Descriptor)}");
        await Assert.That(test.Ok).IsTrue();
        if (test.Access != BuildAccess.Unknown)
        {
            await Assert.That(access).IsEqualTo(test.Access).Because($"{providerId}: the connection editor and the poller would disagree about what the token may do");
        }

        if (live.ExpectedAccess is { } expected)
        {
            await Assert.That(access).IsEqualTo(expected).Because($"{providerId}: {LiveSettings.Prefix(providerId)}ACCESS says the token should have {expected}");
        }
    }

    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task Discovery(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var session = await LiveSessions.Get(live, cancel);
        var pipelines = session.Pipelines;
        var repositories = pipelines.Select(_ => _.RepoName).Distinct().Count();
        LiveLog.Line($"{providerId}: {pipelines.Count} pipelines in {repositories} repositories, access {session.Access}");
        foreach (var pipeline in pipelines.Take(20))
        {
            LiveLog.Detail($"  {pipeline.Name} [{pipeline.Id}] {pipeline.Url}");
        }

        await Assert.That(pipelines.Count).IsGreaterThan(0).Because($"{providerId}: the account should have at least the sandbox");
        var duplicates = pipelines.Count - pipelines.Select(_ => _.Id).Distinct().Count();
        await Assert.That(duplicates).IsEqualTo(0).Because($"{providerId}: two pipelines with one id share a row key");
        var relative = pipelines.Count(_ => !Absolute(_.Url));
        await Assert.That(relative).IsEqualTo(0).Because($"{providerId}: a pipeline link that is not an absolute http(s) URL opens nothing");
        if (live.Pipeline is null)
        {
            return;
        }

        if (session.Sandbox is null)
        {
            Assert.Fail(session.SandboxProblem!);
            return;
        }

        LiveLog.Line($"{providerId}: sandbox {live.Pipeline} found");
    }

    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task Fetch(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var session = await LiveSessions.Get(live, cancel);
        var groups = session.Groups(6);
        var builds = await session.Fetch(session.Context(), groups, cancel);
        LiveLog.Line($"{providerId}: {builds.Count} builds from {groups.Count} fetches: {LiveLog.Counts(builds)}");
        foreach (var build in LiveSandbox.Newest(builds).Take(10))
        {
            LiveLog.Detail($"  {build.PipelineName} {build.Branch} {LiveLog.Row(build)} {build.BuildUrl}");
        }

        var requested = groups
            .SelectMany(_ => _.Pipelines)
            .Select(_ => _.Id)
            .ToHashSet();
        var foreign = builds.Count(_ => _.ConnectionId != live.Connection.Id ||
                                        !requested.Contains(_.PipelineId));
        await Assert.That(foreign).IsEqualTo(0).Because($"{providerId}: a build for a pipeline nobody asked for lands on a row that does not exist");
        var unlinked = builds.Count(_ => !Absolute(_.BuildUrl));
        await Assert.That(unlinked).IsEqualTo(0).Because($"{providerId}: a build link that is not an absolute http(s) URL opens nothing");
        var unactionable = builds.Count(_ => _.ProviderRef.Length == 0);
        await Assert.That(unactionable).IsEqualTo(0).Because($"{providerId}: a build without a ProviderRef cannot be retried, cancelled or have its log read");
        foreach (var unknown in builds.Where(_ => _.Status == BuildStatus.Unknown).DistinctBy(_ => _.StatusText).Take(3))
        {
            LiveLog.Warning($"{providerId}: a build's state '{unknown.StatusText}' maps to Unknown");
        }

        if (session.Sandbox is { } sandbox)
        {
            var unmapped = builds.Count(_ => _.PipelineId == sandbox.Id &&
                                            _.Status == BuildStatus.Unknown);
            await Assert.That(unmapped).IsEqualTo(0).Because($"{providerId}: every state the sandbox goes through should map to a status");
        }
    }

    /// <summary>
    /// A second fetch through the same cache sends every ETag the first got back. When the service
    /// answers every request 304, nothing changed, so the builds must be the same. Estimates are left
    /// out of that comparison, because they move with the clock.
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task ConditionalFetch(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var session = await LiveSessions.Get(live, cancel);
        var groups = session.Groups(6);
        var cache = new ETagCache();
        using var cold = new CountingHandler(LiveConnection.Handler);
        var first = await session.Fetch(session.Context(cache, cold), groups, cancel);
        using var warm = new CountingHandler(LiveConnection.Handler);
        var second = await session.Fetch(session.Context(cache, warm), groups, cancel);
        LiveLog.Line($"{providerId}: cold {cold.Requests} requests, {cold.Tagged.Count} with an ETag. Warm {warm.Requests} requests, {warm.Revalidated.Count} revalidated, {warm.NotModified} not modified");
        var unrevalidated = cold.Tagged.Keys.Count(_ => warm.Requested.ContainsKey(_) &&
                                                        !warm.Revalidated.ContainsKey(_));
        await Assert.That(unrevalidated).IsEqualTo(0).Because($"{providerId}: a request that could have been conditional spends the quota again");
        if (warm.Requests == 0 ||
            warm.NotModified != warm.Requests)
        {
            return;
        }

        var same = first.Select(WithoutEstimate).SequenceEqual(second.Select(WithoutEstimate));
        await Assert.That(same).IsTrue().Because($"{providerId}: every request came back 304, so the builds should not have changed");
    }

    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task RecentActivity(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var session = await LiveSessions.Get(live, cancel);
        var groups = PollGroup.Of(live.Descriptor.FetchUnit, session.Pipelines);
        var context = session.Context(new());
        var activity = await live.Provider.RecentActivity(context, groups, ImmutableDictionary<string, string>.Empty, cancel);
        if (withoutActivity.Contains(providerId))
        {
            await Assert.That(activity).IsNull().Because($"{providerId}: the provider now probes for activity, so the harness should check it");
            return;
        }

        if (activity is null)
        {
            Assert.Fail($"{providerId}: the probe answered nothing, so the poller stops probing");
            return;
        }

        var keys = groups.Select(_ => _.Key).ToHashSet();
        var matched = activity.Keys.Count(keys.Contains);
        LiveLog.Line($"{providerId}: {activity.Count} activity tokens for {groups.Length} poll groups, {matched} of them matching a group");
        if (activity.Count > 0)
        {
            await Assert.That(matched).IsGreaterThan(0).Because($"{providerId}: a token for no poll group never makes a group due");
        }

        // A token that changes with nothing new makes every probe look like news. A build that really
        // changes in between is allowed for, by trying again.
        var stable = false;
        for (var attempt = 0; attempt < 3 && !stable; attempt++)
        {
            var next = await live.Provider.RecentActivity(context, groups, activity, cancel);
            stable = next is not null &&
                     next.Count == activity.Count &&
                     next.All(_ => activity.TryGetValue(_.Key, out var token) && token == _.Value);
            activity = next ?? activity;
        }

        await Assert.That(stable).IsTrue().Because($"{providerId}: activity tokens kept changing across probes");
    }

    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task FailedBuildLog(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var session = await LiveSessions.Get(live, cancel);
        var context = session.Context();
        var builds = LiveSandbox.Newest(await session.Fetch(context, session.Groups(6), cancel));
        var sandbox = session.Sandbox;
        var failed = builds.FirstOrDefault(_ => _.LogCopyable() &&
                                                (sandbox is null || _.PipelineId == sandbox.Id));
        if (failed is null)
        {
            Skip.Test($"{providerId}: no failed build to read a log from ({LiveLog.Counts(builds)})");
        }

        var log = await live.Provider.FetchLog(context, failed, cancel);
        var marked = log.Contains(LiveSettings.Marker, StringComparison.Ordinal);
        LiveLog.Line($"{providerId}: the log of {LiveLog.Row(failed)} is {log.Length} characters, marker {(marked ? "found" : "missing")}");
        if (sandbox is null)
        {
            if (log.Length == 0)
            {
                LiveLog.Warning($"{providerId}: the failed build's log is empty. Copy log would copy nothing.");
            }

            return;
        }

        await Assert.That(log.Length).IsGreaterThan(0).Because($"{providerId}: Copy log would copy nothing for a failed build");
        await Assert.That(marked).IsTrue().Because($"{providerId}: the sandbox's failed log should contain '{LiveSettings.Marker}'");
    }

    /// <summary>
    /// The successes the poller seeds a pipeline's duration history from, asked of the sandbox and
    /// two others. A sandbox that only fails has none, so what comes back is checked rather than
    /// required: the poller records each as a success of the pipeline it asked about.
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task RecentSuccesses(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var session = await LiveSessions.Get(live, cancel);
        var context = session.Context();
        var asked = session.Groups(3)
            .Select(_ => _.Pipelines[0])
            .ToList();
        // The sandbox's group comes first, and the sandbox need not be the first pipeline in it.
        if (session.Sandbox is { } sandbox &&
            asked.Count > 0)
        {
            asked[0] = sandbox;
        }

        var total = 0;
        foreach (var pipeline in asked)
        {
            var successes = await live.Provider.RecentSuccesses(context, pipeline, cancel);
            total += successes.Count;
            LiveLog.Line($"{providerId}: {successes.Count} recent successes of {pipeline.Name}");
            var foreign = successes.Count(_ => _.ConnectionId != live.Connection.Id ||
                                               _.PipelineId != pipeline.Id);
            await Assert.That(foreign).IsEqualTo(0).Because($"{providerId}: a success of another pipeline would seed this one's durations with its own");
            var unsuccessful = successes.Count(_ => _.Status != BuildStatus.Succeeded);
            await Assert.That(unsuccessful).IsEqualTo(0).Because($"{providerId}: a run that did not pass is no measure of how long a pass takes");
            var unlinked = successes.Count(_ => !Absolute(_.BuildUrl));
            await Assert.That(unlinked).IsEqualTo(0).Because($"{providerId}: a build link that is not an absolute http(s) URL opens nothing");
        }

        if (total == 0)
        {
            LiveLog.Warning($"{providerId}: no recent success among {asked.Count} pipelines, so nothing of one was checked");
        }
    }

    /// <summary>
    /// GitLab's fetch with GraphQL marked as failed, as it is for an hour after a server answers
    /// it with an error. A gitlab.com run otherwise never takes the REST route, and a change to it
    /// would first show on a self-hosted server without GraphQL.
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task FetchOverRest(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        if (providerId != "gitlab")
        {
            Skip.Test($"{providerId}: the provider has one route to its builds.");
        }

        var session = await LiveSessions.Get(live, cancel);
        var groups = session.Groups(6);
        var overGraph = await session.Fetch(session.Context(), groups, cancel);
        var memory = new ProviderMemory();
        memory.Set(GitLabProvider.graphFailed, DateTimeOffset.UtcNow);
        using var counting = new CountingHandler(LiveConnection.Handler);
        var overRest = await session.Fetch(live.Context(memory, through: counting, access: session.Access), groups, cancel);
        LiveLog.Line($"{providerId}: {overRest.Count} builds over REST in {counting.Requests} requests, {overGraph.Count} over GraphQL: {LiveLog.Counts(overRest)}");
        var graphRequests = counting.Requested.Keys.Count(_ => _.Contains("/graphql", StringComparison.Ordinal));
        await Assert.That(graphRequests).IsEqualTo(0).Because($"{providerId}: GraphQL marked as failed should not be asked again within the hour");
        var unlinked = overRest.Count(_ => !Absolute(_.BuildUrl));
        await Assert.That(unlinked).IsEqualTo(0).Because($"{providerId}: a build link that is not an absolute http(s) URL opens nothing");
        var unactionable = overRest.Count(_ => _.ProviderRef.Length == 0);
        await Assert.That(unactionable).IsEqualTo(0).Because($"{providerId}: a build without a ProviderRef cannot be retried, cancelled or have its log read");
        // A pipeline starting between the two fetches is in one and not the other, so the
        // difference is reported rather than failed on.
        var graphRuns = overGraph.Select(_ => $"{_.PipelineId}/{_.ProviderRef}").ToHashSet();
        var restRuns = overRest.Select(_ => $"{_.PipelineId}/{_.ProviderRef}").ToHashSet();
        if (!graphRuns.SetEquals(restRuns))
        {
            LiveLog.Warning($"{providerId}: the two routes disagree about {graphRuns.Except(restRuns).Count()} builds only GraphQL gave and {restRuns.Except(graphRuns).Count()} only REST gave");
        }

        if (overGraph.Count > 0)
        {
            await Assert.That(overRest.Count).IsGreaterThan(0).Because($"{providerId}: REST found nothing where GraphQL found builds");
        }
    }

    /// <summary>
    /// What became of each failed branch among the builds fetched, asked as the poller asks, of a
    /// service that holds repositories. Which answer is right depends on what happened to the
    /// branches, so they are logged rather than checked; none may throw, since a question that
    /// throws backs every question after it off.
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task BranchFates(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        if (!live.Descriptor.HostsRepositories)
        {
            Skip.Test($"{providerId}: the service holds no repositories to ask about.");
        }

        var session = await LiveSessions.Get(live, cancel);
        var context = session.Context();
        var builds = await session.Fetch(context, session.Groups(6), cancel);
        var questions = BranchVerdicts.Failed(BuildSelection.Select(builds, true, [], _ => true))
            .Where(_ => _.RepoUrl is not null && _.Branch is not null)
            .Select(_ => new BranchQuestion(_.RepoUrl!, _.Branch!, _.PullRequestNumber))
            .DistinctBy(_ => _.Key)
            .Take(10)
            .ToList();
        if (questions.Count == 0)
        {
            Skip.Test($"{providerId}: no failed branch to ask about ({LiveLog.Counts(builds)})");
        }

        foreach (var question in questions)
        {
            var fate = await live.Provider.FateOf(context, question, cancel);
            LiveLog.Line($"{providerId}: {question.Repository} {question.Branch} {question.PullRequest} is {fate}");
        }
    }

    /// <summary>
    /// The pull requests waiting on the user, from the one request the provider sends for them.
    /// On GitHub, also that GraphQL's search reads @me as the REST search does: the canned tests
    /// cannot say whether it does, and a search that does not would come back empty rather than
    /// fail. The two are compared up to the most one search lists.
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task PullRequests(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        if (!live.Descriptor.ListsPullRequests)
        {
            Skip.Test($"{providerId}: the service cannot list pull requests yet.");
        }

        var context = live.Context(new());
        var pullRequests = await live.Provider.FetchPullRequests(context, cancel);
        var review = pullRequests.Count(_ => _.Role == PullRequestRole.Review);
        LiveLog.Line($"{providerId}: {review} to review, {pullRequests.Count - review} authored");
        foreach (var pullRequest in pullRequests.Take(20))
        {
            LiveLog.Detail($"  {pullRequest.Role} {pullRequest.RepoName}#{pullRequest.Number} {pullRequest.Checks} {pullRequest.Review} {pullRequest.Url}");
        }

        await Assert.That(pullRequests.All(_ => _.Url.Length > 0 && _.RepoName.Contains('/'))).IsTrue();
        if (providerId != "github" ||
            context.Scope("owner").Length > 0)
        {
            return;
        }

        var rest = await context.Http.Get("search/issues?q=is:pr+is:open+author:@me+archived:false&per_page=1", GitHubContext.Default.GitHubSearch, cancel);
        var authored = pullRequests.Count - review;
        await Assert.That(authored).IsEqualTo(Math.Min(rest.TotalCount, GitHubProvider.PullRequestsPerSearch))
            .Because("GraphQL's search should read author:@me as the REST search does");
    }

    /// <summary>
    /// What was said on the first few of those pull requests: that the service takes the request as
    /// it is composed, which on GitHub is a query the canned tests cannot say is valid. Only counts
    /// are logged, since the text is other people's.
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task PullRequestComments(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        if (!live.Descriptor.ListsPullRequests)
        {
            Skip.Test($"{providerId}: the service cannot list pull requests yet.");
        }

        var context = live.Context(new());
        var pullRequests = await live.Provider.FetchPullRequests(context, cancel);
        if (pullRequests.Count == 0)
        {
            Skip.Test($"{providerId}: no open pull request to read the comments of.");
        }

        foreach (var pullRequest in pullRequests.Take(5))
        {
            var comments = await live.Provider.FetchComments(context, pullRequest, cancel);
            var said = comments.Threads.SelectMany(_ => _.Comments).ToList();
            LiveLog.Line($"{providerId}: {pullRequest.RepoName}#{pullRequest.Number} has {said.Count} comments in {comments.Threads.Count} threads, {comments.NotRead} not read");
            await Assert.That(said.All(_ => _.Text.Length > 0 && _.Created >= pullRequest.Created)).IsTrue();
        }
    }

    /// <summary>
    /// The files the sandbox's failed build published, listed and then downloaded. Nothing else
    /// here asks a service for an artifact, so this is the only check that the ids a listing gives
    /// are ones the download route accepts.
    /// <para>
    /// The bytes are not read for the marker the log is. Several services answer with a zip of the
    /// build's files rather than the file itself, so what arrives is only the same file on some of
    /// them.
    /// </para>
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.ReadTimeout)]
    public async Task Artifacts(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        if (!live.Descriptor.HasArtifacts)
        {
            Skip.Test($"{providerId}: the service has no artifact API.");
        }

        var session = await LiveSessions.Get(live, cancel);
        var context = session.Context();
        var builds = LiveSandbox.Newest(await session.Fetch(context, session.Groups(6), cancel));
        var sandbox = session.Sandbox;
        var failed = builds.FirstOrDefault(_ => _.ArtifactsListable(live.Descriptor) &&
                                                (sandbox is null || _.PipelineId == sandbox.Id));
        if (failed is null)
        {
            Skip.Test($"{providerId}: no failed build to list the files of ({LiveLog.Counts(builds)})");
        }

        var artifacts = await live.Provider.ListArtifacts(context, failed, cancel);
        LiveLog.Line($"{providerId}: {LiveLog.Row(failed)} published {artifacts.Count} files");
        foreach (var listed in artifacts.Take(10))
        {
            LiveLog.Detail($"  {listed.Name} {listed.Bytes?.ToString() ?? "size not given"} {listed.Unavailable}");
        }

        // A sandbox that publishes nothing has its files reported rather than checked, so each
        // provider is covered as its sandbox is taught to publish one.
        if (live.Artifact is not { } wanted)
        {
            LiveLog.Warning($"{providerId}: {LiveSettings.Prefix(providerId)}ARTIFACT names no file, so nothing here was downloaded");
            return;
        }

        var artifact = artifacts.FirstOrDefault(_ => _.Name == wanted);
        if (artifact is null)
        {
            Assert.Fail($"{providerId}: the sandbox should publish '{wanted}' even though its build fails, and listed {LiveLog.Names(artifacts)}");
            return;
        }

        if (artifact.Unavailable is { } unavailable)
        {
            Assert.Fail($"{providerId}: the service still lists '{wanted}' but will not serve it: {unavailable}");
            return;
        }

        var destination = new MemoryStream();
        var written = await live.Provider.DownloadArtifact(context, failed, artifact, destination, 32 * 1024 * 1024, cancel);
        LiveLog.Line($"{providerId}: {artifact.Name} arrived as {written} bytes");
        await Assert.That(written).IsGreaterThan(0).Because($"{providerId}: an artifact of no bytes would be saved as an empty file");
        await Assert.That(written).IsEqualTo(destination.Length).Because($"{providerId}: the count returned is what the budget is spent against, so it has to be what was written");

        // The budget the collector spends file by file. A provider that never checks it downloads
        // the whole thing and leaves nothing for the rest.
        await Assert.That(() => live.Provider.DownloadArtifact(context, failed, artifact, new MemoryStream(), 1, cancel))
            .Throws<ArtifactTooLargeException>()
            .Because($"{providerId}: a file past the cap should stop rather than arrive in full");
    }

    /// <summary>
    /// The app's own poll cycle, twice. The clock moves on between the cycles, so the second one
    /// probes for activity and revalidates what the first cached. An immediate second cycle would do
    /// neither. The settings are the app's defaults, so the history cutoff applies as it does for a user.
    /// </summary>
    [Test]
    [MethodDataSource(typeof(LiveSettings), nameof(LiveSettings.ProviderIds))]
    [Timeout(LiveSettings.PollTimeout)]
    public async Task PollCycles(string providerId, Cancel cancel)
    {
        var live = LiveConnection.Require(providerId);
        var id = live.Connection.Id;
        var host = new SessionHost(SessionState.Start(new() { Connections = [live.Connection] }));
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(id), live.Token);
        var now = DateTimeOffset.UtcNow;
        var poller = new ConnectionPoller(id, host, secrets, new(), LiveConnection.Handler, null, () => now);
        for (var cycle = 1; cycle <= 2; cycle++)
        {
            var watch = Stopwatch.StartNew();
            var health = await poller.PollOnce(cancel);
            var state = host.State.Connection(id)!;
            LiveLog.Line($"{providerId}: cycle {cycle} {health} in {watch.Elapsed.TotalSeconds:0.0}s, {state.Pipelines.Length} pipelines, {host.State.Builds.Length} builds, access {state.Access}");
            if (health != ConnectionHealth.Ok)
            {
                Assert.Fail($"{providerId}: poll cycle {cycle} ended {health}: {state.Error}");
                return;
            }

            now += TimeSpan.FromMinutes(2);
        }
    }

    static bool Absolute(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var parsed) &&
        parsed.Scheme is "http" or "https";

    static Build WithoutEstimate(Build build) =>
        build with
        {
            Estimate = null
        };
}
