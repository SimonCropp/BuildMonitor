/// <summary>
/// https://docs.github.com/en/rest/actions/workflow-runs
/// <para>
/// Runs are fetched per repository, not per workflow: one call covers every workflow in it, and
/// with the ETag cache an unchanged repository answers 304, which GitHub does not count against
/// the rate limit.
/// </para>
/// </summary>
sealed class GitHubProvider : ProviderBase
{
    public override ProviderDescriptor Descriptor => ProviderDescriptors.GitHub;

    /// <summary>
    /// Repositories with no push this long are not discovered. Discovery costs a call per
    /// repository, and an account can have hundreds of dormant forks.
    /// </summary>
    static TimeSpan activeWindow = TimeSpan.FromDays(90);

    const int maxPages = 5;

    public override IEnumerable<KeyValuePair<string, string>> Headers =>
    [
        new("Accept", "application/vnd.github+json"),
        new("X-GitHub-Api-Version", "2022-11-28")
    ];

    public override Uri BaseAddress(Connection connection)
    {
        var address = base.BaseAddress(connection);
        // GitHub Enterprise Server serves the API under /api/v3 of the host.
        if (address.Host != "api.github.com" &&
            address.AbsolutePath == "/")
        {
            return new(address, "api/v3/");
        }

        return address;
    }

    /// <summary>
    /// github.com for api.github.com, and an enterprise server's own root, under which it serves the
    /// API as well as the repositories.
    /// </summary>
    public override Uri RepositoryRoot(Connection connection)
    {
        var address = BaseAddress(connection);
        if (address.Host == "api.github.com")
        {
            return new("https://github.com/");
        }

        return new(address, "/");
    }

    /// <summary>
    /// How often every active repository's workflows are listed, however long since it was pushed
    /// to: enabling or disabling a workflow probably does not move pushed_at.
    /// </summary>
    static TimeSpan listEverything = TimeSpan.FromHours(1);

    // Each repository's workflows as last listed, with its pushed_at then, and when every active
    // repository's were last listed.
    const string listedWorkflows = "github.workflows";

    const string listedEverything = "github.listed-everything";

    // The active repositories the user may only read, as of the last discovery.
    const string readOnly = "github.read-only";

    /// <summary>
    /// The workflows of every repository pushed to lately. A repository's are listed again only
    /// once it has been pushed to since, and every repository's each hour: listing all of them each
    /// discovery cost a request a repository, which the secondary limit counts even as a 304, so 168
    /// repositories spent over a third of a minute's quota at once and deferred the groups due.
    /// </summary>
    public override async Task<IReadOnlyList<Pipeline>> DiscoverPipelines(ProviderContext context, Cancel cancel)
    {
        var started = Stopwatch.GetTimestamp();
        var repositories = await Repositories(context, cancel);
        var now = DateTimeOffset.UtcNow;
        var cutoff = now - activeWindow;
        var active = repositories
            .Where(_ => _ is {Archived: false, Disabled: false} &&
                        _.PushedAt > cutoff &&
                        (context.ShowForksAndCollaborations || !_.Fork) &&
                        // Here rather than after discovery: listing an excluded repository's
                        // workflows costs a request the secondary limit counts, and an ignored org
                        // is dozens of them a poll, spent to produce rows the poller drops.
                        !Filters.ExcludesRepo(context.Filters, _.FullName))
            .ToList();
        context.Memory.Set(readOnly, ReadOnly(context, active));
        GitHubAlerts.Watch(context, active);
        var everything = !context.Memory.TryGet<DateTimeOffset>(listedEverything, out var listedAt) ||
                         now - listedAt >= listEverything;
        var known = ImmutableDictionary<string, (string Pushed, List<Pipeline> Pipelines)>.Empty;
        if (!everything &&
            context.Memory.TryGet<ImmutableDictionary<string, (string Pushed, List<Pipeline> Pipelines)>>(listedWorkflows, out var remembered))
        {
            known = remembered;
        }

        var stale = active
            .Where(_ => !known.TryGetValue(_.FullName, out var entry) || entry.Pushed != Pushed(_))
            .ToList();
        var perRepository = await Concurrently.Map(
            stale,
            (repository, token) => Workflows(context, repository.FullName, repository.HtmlUrl, token),
            cancel,
            context.Progress);
        var next = ImmutableDictionary.CreateBuilder<string, (string Pushed, List<Pipeline> Pipelines)>();
        for (var index = 0; index < stale.Count; index++)
        {
            next[stale[index].FullName] = (Pushed(stale[index]), perRepository[index]);
        }

        // In the listing's order, most recently pushed first, whether listed now or remembered. The
        // default branch from this listing rather than the remembered one: renaming it need not
        // move pushed_at, and a workflow listing is remembered until pushed_at moves.
        var pipelines = new List<Pipeline>();
        foreach (var repository in active)
        {
            if (!next.TryGetValue(repository.FullName, out var listed))
            {
                listed = known[repository.FullName];
                next[repository.FullName] = listed;
            }

            pipelines.AddRange(
                listed.Pipelines.Select(_ => _ with
                {
                    DefaultBranch = repository.DefaultBranch
                }));
        }

        context.Memory.Set(listedWorkflows, next.ToImmutable());
        if (everything)
        {
            context.Memory.Set(listedEverything, now);
        }

        var ownCount = pipelines.Count;
        pipelines.AddRange(await PullRequestPipelines(context, repositories, everything, cancel));
        Log.Information(
            "GitHub discovery: {Repositories} repositories, {Active} pushed in the last {Days} days and not excluded, {Listed} of those listed, {Pipelines} workflows, {Others} of others' repositories with a pull request of the user's open, {Elapsed:0.0}s",
            repositories.Count,
            active.Count,
            activeWindow.TotalDays,
            stale.Count,
            ownCount,
            pipelines.Count - ownCount,
            Stopwatch.GetElapsedTime(started).TotalSeconds);
        return pipelines;
    }

    static async Task<List<Pipeline>> Workflows(ProviderContext context, string repository, string htmlUrl, Cancel cancel)
    {
        var workflows = await context.Http.Get(
            $"repos/{repository}/actions/workflows?per_page=100",
            GitHubContext.Default.GitHubWorkflows,
            cancel);
        // GitHub-managed workflows (Copilot code review and coding agent, Dependabot, Pages)
        // live under dynamic/. They stay active after a single run, so a PR reviewed months
        // ago would sit on the screen as a red row the repository never defined.
        return workflows.Workflows
            .Where(_ => _.State == "active" &&
                        !_.Path.StartsWith("dynamic/", StringComparison.Ordinal))
            .Select(_ => new Pipeline(
                $"{repository}/{_.Id}",
                _.Name,
                repository,
                repository,
                $"{htmlUrl}/actions/workflows/{Path.GetFileName(_.Path)}",
                htmlUrl))
            .ToList();
    }

    // The user's open pull requests to repositories the listing leaves out, by repository, as of
    // the last discovery.
    const string pullRequestsKey = "github.pull-requests";

    [Uri]
    const string openPullRequests = "search/issues?q=is:pr+is:open+author:@me+archived:false&per_page=100";

    /// <summary>
    /// The workflows of each repository the user has a pull request open to and that the listing
    /// leaves out, as one of someone else's they only contributed to is. Its runs are in that
    /// repository, not in the fork the branch was pushed to, so a pull request to an open source
    /// project failed with nothing on the screen to say so. None of the repository's own runs are
    /// rows: the pipelines carry no default branch, and the fetch asks only for the pull requests'
    /// branches. Not for a connection named for one owner, which is about that owner's repositories.
    /// Each is marked <see cref="Pipeline.OwnPullRequestsOnly"/>, as contributing to a repository is
    /// not watching it: unmarked, a pull request to a busy project listed its newest twenty by
    /// other people too.
    /// <para>
    /// The search has a limit of its own, thirty a minute, so one refused or failed keeps the pull
    /// requests the last one found rather than failing discovery, or dropping their rows until the
    /// next. A 403 is one of those: it says the search, or a pull request it found, is out of the
    /// token's reach, as an organization keeping it out makes one, not that the token is dead, and
    /// thrown it stopped the whole connection to wait for a sign in that would change nothing.
    /// </para>
    /// </summary>
    /// <param name="askAgain">Whether every pull request is asked for its branch again, as it is
    /// with each hourly listing of every repository's workflows, rather than only those changed
    /// since.</param>
    async Task<List<Pipeline>> PullRequestPipelines(ProviderContext context, List<GitHubRepository> listed, bool askAgain, Cancel cancel)
    {
        if (context.Scope("owner").Length > 0)
        {
            context.Memory.Remove(blockedByKey);
            return [];
        }

        context.Memory.TryGet<ImmutableDictionary<string, ImmutableArray<GitHubOpenPullRequest>>>(pullRequestsKey, out var previous);
        previous ??= ImmutableDictionary<string, ImmutableArray<GitHubOpenPullRequest>>.Empty;
        var byRepository = previous;
        try
        {
            byRepository = await OpenPullRequests(context, listed, previous, askAgain, cancel);
        }
        catch (Exception exception) when (exception is HttpRequestException or RateLimitException or AuthException {Status: HttpStatusCode.Forbidden})
        {
            Log.Warning(exception, "Searching {Connection} for the user's open pull requests failed", context.Connection.Name);
        }

        context.Memory.Set(pullRequestsKey, byRepository);
        await FindBlocking(context, listed, byRepository, cancel);
        var root = RepositoryRoot(context.Connection);
        var repositories = byRepository.Keys.Order(StringComparer.OrdinalIgnoreCase).ToList();
        var perRepository = await Concurrently.Map(
            repositories,
            async (repository, token) =>
            {
                // Someone else's repository: one gone since the search, or that the token may not
                // read the workflows of, is left out rather than failing the user's own.
                try
                {
                    return await Workflows(context, repository, new Uri(root, repository).ToString(), token);
                }
                catch (Exception exception) when (exception is HttpRequestException {StatusCode: HttpStatusCode.NotFound} or AuthException {Status: HttpStatusCode.Forbidden})
                {
                    return [];
                }
            },
            cancel,
            context.Progress);
        return
        [
            .. perRepository
                .SelectMany(_ => _)
                .Select(_ => _ with
                {
                    OwnPullRequestsOnly = true
                })
        ];
    }

    /// <summary>
    /// The search's pull requests to repositories the listing leaves out, each with its branch. A
    /// pull request's branch never changes, so one found last time and not updated since is not
    /// asked again: each discovery, every ten minutes, asked every one of them anew. Each is asked
    /// again with the hourly listing all the same, as the fork its branch is in can be deleted
    /// without moving its updated_at. One the token may not read, a 403, is left out like one gone
    /// since, a 404, rather than failing the rest.
    /// </summary>
    static async Task<ImmutableDictionary<string, ImmutableArray<GitHubOpenPullRequest>>> OpenPullRequests(
        ProviderContext context,
        List<GitHubRepository> listed,
        ImmutableDictionary<string, ImmutableArray<GitHubOpenPullRequest>> previous,
        bool askAgain,
        Cancel cancel)
    {
        var search = await context.Http.Get(openPullRequests, GitHubContext.Default.GitHubSearch, cancel);
        var known = listed
            .Select(_ => _.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var issues = search.Items
            .Select(_ => (Issue: _, Repository: RepositoryOf(_.RepositoryUrl)))
            .Where(_ => _.Repository is not null &&
                        !known.Contains(_.Repository) &&
                        !Filters.ExcludesRepo(context.Filters, _.Repository))
            .ToList();
        // The search names no branch, so each pull request is asked for its own.
        var heads = await Concurrently.Map(
            issues,
            async Task<GitHubOpenPullRequest?> (issue, token) =>
            {
                if (!askAgain &&
                    Remembered(previous, issue.Repository!, issue.Issue) is { } remembered)
                {
                    return remembered;
                }

                GitHubPullRequest? pullRequest;
                try
                {
                    pullRequest = await GetOrNone(
                        context,
                        $"repos/{issue.Repository}/pulls/{issue.Issue.Number}",
                        GitHubContext.Default.GitHubPullRequest,
                        token);
                }
                catch (AuthException exception) when (exception.Status == HttpStatusCode.Forbidden)
                {
                    return null;
                }

                if (pullRequest?.Head is not {Ref: { } branch, Repo.FullName.Length: > 0} head)
                {
                    return null;
                }

                return new(issue.Issue.Number, branch, head.Repo.FullName, issue.Issue.UpdatedAt);
            },
            cancel);
        var byRepository = ImmutableDictionary.CreateBuilder<string, ImmutableArray<GitHubOpenPullRequest>>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < issues.Count; index++)
        {
            if (heads[index] is not { } head)
            {
                continue;
            }

            var repository = issues[index].Repository!;
            byRepository[repository] = byRepository.TryGetValue(repository, out var others) ? others.Add(head) : [head];
        }

        return byRepository.ToImmutable();
    }

    // The organizations keeping the sign in out, as of the last discovery.
    const string blockedByKey = "github.blocked-by";

    public override ImmutableArray<string> BlockedBy(ProviderContext context)
    {
        if (context.Memory.TryGet<ImmutableArray<string>>(blockedByKey, out var blockedBy))
        {
            return blockedBy;
        }

        return [];
    }

    /// <summary>
    /// Works out which organizations keep the sign in out. A new organization lets no OAuth app in
    /// until an owner approves it, and nothing the connection polls says so: the organization's
    /// repositories leave the listing, the public ones still read, and the connection is healthy with
    /// their builds missing.
    /// <para>
    /// Only an organization worth asking about is asked: one with a repository the listing leaves out
    /// that the user has a pull request open in from a branch of its own, which took write access to
    /// push. A pull request from a fork is how anyone contributes, so its organization is not. One with
    /// no such pull request open is not found, as the listing of the user's organizations leaves out
    /// those that keep the app out rather than naming them.
    /// </para>
    /// <para>
    /// Only for a sign in with the repo scope, which asking takes. A pasted token is not an OAuth app,
    /// so has no approval to wait for.
    /// </para>
    /// </summary>
    static async Task FindBlocking(ProviderContext context, List<GitHubRepository> listed, ImmutableDictionary<string, ImmutableArray<GitHubOpenPullRequest>> pullRequests, Cancel cancel)
    {
        if (context.Connection.Auth == AuthMethod.Token ||
            context.Access != BuildAccess.Change)
        {
            context.Memory.Remove(blockedByKey);
            return;
        }

        context.Memory.TryGet<ImmutableArray<string>>(blockedByKey, out var previous);
        if (previous.IsDefault)
        {
            previous = [];
        }

        var known = listed
            .Select(_ => _.FullName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The rule is the whole organization's, so one repository stands for each.
        var repositories = pullRequests
            .Where(_ => !known.Contains(_.Key) &&
                        !Filters.ExcludesRepo(context.Filters, _.Key) &&
                        FromItself(_.Key, _.Value))
            .Select(_ => _.Key)
            .Order(StringComparer.OrdinalIgnoreCase)
            .DistinctBy(OrgName.Of, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var organizations = await Concurrently.Map(
            repositories,
            async Task<string?> (repository, token) =>
            {
                var organization = OrgName.Of(repository)!;
                try
                {
                    if (await Blocks(context, organization, repository, token))
                    {
                        return organization;
                    }

                    return null;
                }
                // The warning is not worth failing discovery over, nor taking down for one request.
                catch (HttpRequestException exception)
                {
                    Log.Warning(exception, "Asking whether {Organization} keeps {Connection} out failed", organization, context.Connection.Name);
                    return previous.FirstOrDefault(_ => string.Equals(_, organization, StringComparison.OrdinalIgnoreCase));
                }
            },
            cancel);
        ImmutableArray<string> blockedBy = [.. organizations.OfType<string>()];
        if (!blockedBy.SequenceEqual(previous))
        {
            Log.Information("{Connection}: organizations that have not granted the sign in access: {Organizations}", context.Connection.Name, blockedBy);
        }

        context.Memory.Set(blockedByKey, blockedBy);
    }

    /// <summary>
    /// Whether an organization the user can push to keeps the sign in out. Asked for the user's own
    /// membership, GitHub refuses with a 403 where the app is not approved, and answers otherwise,
    /// with a 404 for a user's account or an organization the user is not in. It refuses the same way
    /// for an organization that is nothing to do with the user, so the repository is asked too: its
    /// permissions stay the user's own however the app is kept out, and say whether they can still push.
    /// </summary>
    static async Task<bool> Blocks(ProviderContext context, string organization, string repository, Cancel cancel)
    {
        try
        {
            await context.Http.GetText($"user/memberships/orgs/{Encode(organization)}", cancel);
            return false;
        }
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return false;
        }
        catch (AuthException exception) when (exception.Status == HttpStatusCode.Forbidden)
        {
            Log.Debug("{Organization} refused {Connection}: {Reason}", organization, context.Connection.Name, exception.Message);
        }

        var found = await GetOrNone(context, $"repos/{repository}", GitHubContext.Default.GitHubRepository, cancel);
        return found is {Permissions.Push: true};
    }

    /// <summary>
    /// Whether any of the pull requests is from a branch of the repository rather than of a fork.
    /// </summary>
    static bool FromItself(string repository, ImmutableArray<GitHubOpenPullRequest> pullRequests) =>
        pullRequests.Any(_ => string.Equals(_.HeadRepository, repository, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The pull request as the last discovery found it, while the search says it has not been
    /// updated since. One found with no time to go by is asked again.
    /// </summary>
    static GitHubOpenPullRequest? Remembered(ImmutableDictionary<string, ImmutableArray<GitHubOpenPullRequest>> previous, string repository, GitHubIssue issue)
    {
        if (issue.UpdatedAt is null ||
            !previous.TryGetValue(repository, out var found))
        {
            return null;
        }

        return found.FirstOrDefault(_ => _.Number == issue.Number &&
                                         _.Updated == issue.UpdatedAt);
    }

    /// <summary>
    /// owner/name from a repository's API address, as https://api.github.com/repos/owner/name, or
    /// .../api/v3/repos/owner/name on an enterprise server.
    /// </summary>
    static string? RepositoryOf(string apiUrl)
    {
        const string marker = "/repos/";
        var index = apiUrl.LastIndexOf(marker, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var repository = apiUrl[(index + marker.Length)..];
        if (repository.Count(_ => _ == '/') != 1)
        {
            return null;
        }

        return repository;
    }

    static string Pushed(GitHubRepository repository) =>
        $"{repository.PushedAt:O}";

    /// <summary>
    /// The repositories whose runs the user may not re-run or cancel, which needs write access.
    /// Only for a token that lists its scopes, whose permissions are its user's. GitHub does not say
    /// whose a fine grained token's are, and its own push can be false where its Actions write lets
    /// it re-run, so theirs decide nothing.
    /// </summary>
    static ImmutableHashSet<string> ReadOnly(ProviderContext context, List<GitHubRepository> repositories)
    {
        if (context.Access != BuildAccess.Change)
        {
            return [];
        }

        return [.. repositories.Where(_ => _.Permissions is {Push: false}).Select(_ => _.FullName)];
    }

    /// <summary>
    /// The repository listings discovery reads, most recently pushed first: the repositories the
    /// user owns or reaches through an organization, plus those they only collaborate on when
    /// asked for, or with an owner named, an organization, or a user when no organization of
    /// that name is found, and for a user the signed in user's own when the name is theirs; see
    /// <see cref="OfUser"/>.
    /// </summary>
    static string[] Listings(ProviderContext context)
    {
        var owner = context.Scope("owner");
        if (owner.Length > 0)
        {
            return
            [
                $"orgs/{Encode(owner)}/repos?per_page=100&sort=pushed&type=all",
                $"users/{Encode(owner)}/repos?per_page=100&sort=pushed",
                "user/repos?per_page=100&sort=pushed&affiliation=owner"
            ];
        }

        if (context.ShowForksAndCollaborations)
        {
            return ["user/repos?per_page=100&sort=pushed&affiliation=owner,collaborator,organization_member"];
        }

        return ["user/repos?per_page=100&sort=pushed&affiliation=owner,organization_member"];
    }

    static async Task<List<GitHubRepository>> Repositories(ProviderContext context, Cancel cancel)
    {
        var listings = Listings(context);
        try
        {
            return await Pages(context, listings[0], cancel);
        }
        catch (HttpRequestException exception) when (listings.Length > 1 &&
                                                     exception.StatusCode == HttpStatusCode.NotFound)
        {
            return await Pages(context, await OfUser(context, listings, cancel), cancel);
        }
    }

    /// <summary>
    /// The listing for a named owner that is a user, not an organization. A user's listing holds
    /// their public repositories only, whoever asks, so a connection naming the signed in user, as
    /// the field's "Organization or user" invites, watched none of their private ones. Then the
    /// listing is the signed in user's own, which holds both. Anyone else's stays the public one, and
    /// so does everyone's for a token that may not read its user, as an installation's may not. Only
    /// that refusal: a request that merely failed is thrown, so discovery keeps the repositories it
    /// knows rather than swapping the user's own for their public ones until the next.
    /// </summary>
    static async Task<string> OfUser(ProviderContext context, string[] listings, Cancel cancel)
    {
        try
        {
            var user = await context.Http.Get("user", GitHubContext.Default.GitHubUser, cancel);
            if (string.Equals(user.Login, context.Scope("owner"), StringComparison.OrdinalIgnoreCase))
            {
                return listings[2];
            }
        }
        catch (AuthException exception) when (exception.Status == HttpStatusCode.Forbidden)
        {
            Log.Warning(exception, "Asking who {Connection} is signed in as failed; listing the public repositories of {Owner}", context.Connection.Name, context.Scope("owner"));
        }

        return listings[1];
    }

    /// <summary>
    /// Page 1 of the listing discovery reads, most recently pushed first, with each repository's
    /// pushed_at as its token. It shares discovery's ETag, so while nothing is pushed it is a 304
    /// that costs nothing against the hourly limit, and a repository pushed to is fetched at once
    /// rather than at its idle cap.
    /// </summary>
    public override async Task<ImmutableDictionary<string, string>?> RecentActivity(ProviderContext context, ImmutableArray<PollGroup> groups, ImmutableDictionary<string, string> previous, Cancel cancel)
    {
        var listings = Listings(context);
        // With an owner named, the cached listing is the one discovery settled on; asking the
        // organization first every time would pay its 404 on every probe of a user.
        var listing = listings.FirstOrDefault(_ => context.Http.IsCached($"{_}&page=1")) ?? listings[0];
        var repositories = await context.Http.Get($"{listing}&page=1", GitHubContext.Default.ListGitHubRepository, cancel);
        return repositories.ToImmutableDictionary(
            _ => _.FullName,
            _ => $"{_.PushedAt:O}");
    }

    /// <summary>
    /// The listing's pages, each repository once. The listing is in pushed order, so a push while
    /// it is paged moves a repository from a later page to an earlier one already read, and listed
    /// twice its workflows were too, which failed the fetch of its builds on the duplicate.
    /// </summary>
    static async Task<List<GitHubRepository>> Pages(ProviderContext context, string path, Cancel cancel)
    {
        var all = new List<GitHubRepository>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var page = 1; page <= maxPages; page++)
        {
            var repositories = await context.Http.Get($"{path}&page={page}", GitHubContext.Default.ListGitHubRepository, cancel);
            all.AddRange(repositories.Where(_ => seen.Add(_.FullName)));
            if (repositories.Count < 100)
            {
                break;
            }
        }

        return all;
    }

    public override async Task<IReadOnlyList<Build>> FetchBuilds(ProviderContext context, IReadOnlyList<Pipeline> pipelines, int perPipeline, Cancel cancel)
    {
        var started = Stopwatch.GetTimestamp();
        var repositories = pipelines.GroupBy(_ => _.RepoName).ToList();
        var readOnlyRepositories = context.Memory.TryGet<ImmutableHashSet<string>>(readOnly, out var remembered) ? remembered : [];
        context.Memory.TryGet<ImmutableDictionary<string, ImmutableArray<GitHubOpenPullRequest>>>(pullRequestsKey, out var pullRequests);
        var perRepository = await Concurrently.Map(
            repositories,
            async (repository, token) =>
            {
                var byWorkflow = repository.ToDictionary(_ => long.Parse(_.Id[(_.Id.LastIndexOf('/') + 1)..]));
                if (pullRequests is not null &&
                    pullRequests.TryGetValue(repository.Key, out var opened))
                {
                    return await PullRequestRuns(context, repository.Key, byWorkflow, opened, perPipeline, token);
                }

                var change = !readOnlyRepositories.Contains(repository.Key);
                var count = Math.Min(100, perPipeline * byWorkflow.Count);
                // No created filter for the history limit: a run keeps its created_at through a re-run,
                // so one created before the cutoff and still running, or re-run since, would never
                // be returned. per_page bounds the response instead.
                // A repository deleted since discovery answers with a 404, which would fail the
                // whole fetch; it has no builds until the next discovery drops it.
                var runs = await Runs(context, $"repos/{repository.Key}/actions/runs?per_page={count}", token);
                var builds = new List<Build>();
                if (runs is null)
                {
                    return builds;
                }

                var taken = new Dictionary<long, int>();
                // The workflows with a run on their default branch among those kept, which is the
                // run a workflow's row is.
                var own = new HashSet<long>();
                // The branches of a workflow whose newest run is a skipped workflow_run run, hidden
                // with every older run on them.
                var hidden = new HashSet<(long, string?)>();
                var seen = new HashSet<(long, string?)>();
                foreach (var run in runs)
                {
                    if (!byWorkflow.TryGetValue(run.WorkflowId, out var pipeline))
                    {
                        continue;
                    }

                    if (IsIgnoredSkip(run))
                    {
                        continue;
                    }

                    var build = Convert(context.Connection.Id, repository.Key, pipeline, run, change);
                    var onDefault = build.Branch is not null &&
                                    build.Branch == pipeline.DefaultBranch;
                    var branch = (run.WorkflowId, build.Branch);
                    if (seen.Add(branch) &&
                        IsHiddenSkip(run))
                    {
                        hidden.Add(branch);
                        if (onDefault)
                        {
                            own.Add(run.WorkflowId);
                        }
                    }

                    if (hidden.Contains(branch))
                    {
                        continue;
                    }

                    taken.TryGetValue(run.WorkflowId, out var soFar);
                    // Past the cap only for the workflow's first run on its default branch: a batch
                    // of pull requests fills a workflow's share of the page, and its own run, in the
                    // response already, would have been dropped for them.
                    if (soFar >= perPipeline &&
                        (!onDefault || own.Contains(run.WorkflowId)))
                    {
                        continue;
                    }

                    taken[run.WorkflowId] = soFar + 1;
                    if (onDefault)
                    {
                        own.Add(run.WorkflowId);
                    }

                    builds.Add(build);
                }

                foreach (var (id, pipeline) in byWorkflow)
                {
                    if (pipeline.DefaultBranch is { } defaultBranch &&
                        !own.Contains(id) &&
                        await DefaultRun(context, repository.Key, id, pipeline, defaultBranch, perPipeline, change, token) is { } run)
                    {
                        builds.Add(run);
                    }
                }

                return builds;
            },
            cancel,
            context.Progress);
        var all = perRepository.SelectMany(_ => _).ToList();
        // The poller fetches a repository at a time and logs each cycle; this is only for detail.
        Log.Debug(
            "GitHub fetch: {Repositories} repositories, {Builds} runs, {Elapsed:0.0}s",
            repositories.Count,
            all.Count,
            Stopwatch.GetElapsedTime(started).TotalSeconds);
        return all;
    }

    /// <summary>
    /// The runs of the user's open pull requests to someone else's repository, and no other of its
    /// runs. Asked of each pull request's branch, whose filter matches a branch of that name in the
    /// repository or in any fork, so a run is kept only from the repository the branch is in. A run
    /// from a fork names no pull request, so it is given the one it was asked for, for the row's PR
    /// button and for asking whether it is still open. Nothing is offered to re-run or cancel: that
    /// needs write access to the repository, which a user it was left out of the listing for lacks.
    /// </summary>
    static async Task<List<Build>> PullRequestRuns(ProviderContext context, string repository, Dictionary<long, Pipeline> byWorkflow, ImmutableArray<GitHubOpenPullRequest> pullRequests, int perPipeline, Cancel cancel)
    {
        var builds = new List<Build>();
        var count = Math.Min(100, perPipeline * byWorkflow.Count);
        foreach (var pullRequest in pullRequests)
        {
            var runs = await Runs(
                context,
                $"repos/{repository}/actions/runs?branch={Encode(pullRequest.Branch)}&event=pull_request&per_page={count}",
                cancel);
            if (runs is null)
            {
                continue;
            }

            var taken = new Dictionary<long, int>();
            foreach (var run in runs)
            {
                if (!byWorkflow.TryGetValue(run.WorkflowId, out var pipeline) ||
                    IsIgnoredSkip(run) ||
                    !string.Equals(run.HeadRepository, pullRequest.HeadRepository, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                taken.TryGetValue(run.WorkflowId, out var soFar);
                if (soFar >= perPipeline)
                {
                    continue;
                }

                taken[run.WorkflowId] = soFar + 1;
                var build = Convert(context.Connection.Id, repository, pipeline, run, false);
                if (build.PullRequestNumber is null)
                {
                    build = build with
                    {
                        PullRequestNumber = pullRequest.Number.ToString(),
                        PullRequestUrl = $"{build.RepoUrl}/pull/{pullRequest.Number}"
                    };
                }

                builds.Add(build);
            }
        }

        return builds;
    }

    /// <summary>
    /// A workflow's newest run on the default branch, where the repository's page of runs had none:
    /// its share of the page went to pull requests, or it runs on the default branch rarely, as a
    /// scheduled or dispatched workflow does. Asked of the workflow's own runs rather than the
    /// repository's, whose default branch the scheduled and issue-triggered workflows would fill.
    /// The branch filter matches a fork's branch of the same name too, so a fork's main is passed
    /// over. A workflow with none since the history cutoff, as one only pull requests trigger has,
    /// is not asked again for an hour.
    /// </summary>
    static async Task<Build?> DefaultRun(ProviderContext context, string repository, long workflowId, Pipeline pipeline, string branch, int perPipeline, bool change, Cancel cancel)
    {
        var memory = context.Memory;
        var now = DateTimeOffset.UtcNow;
        if (DefaultRunMemory.KnownNone(memory, pipeline.Id, branch, now))
        {
            return null;
        }

        var runs = await Runs(
            context,
            $"repos/{repository}/actions/workflows/{workflowId}/runs?branch={Encode(branch)}&per_page={perPipeline}",
            cancel);
        if (runs != null)
        {
            foreach (var run in runs)
            {
                if (IsIgnoredSkip(run))
                {
                    continue;
                }

                var build = Convert(context.Connection.Id, repository, pipeline, run, change);
                if (build.Branch != branch)
                {
                    continue;
                }

                if (context.Since is { } since &&
                    !HistoryCutoff.Keeps(build, since))
                {
                    break;
                }

                DefaultRunMemory.Found(memory, pipeline.Id, branch);
                if (IsHiddenSkip(run))
                {
                    return null;
                }

                return build;
            }
        }

        DefaultRunMemory.None(memory, pipeline.Id, branch, now);
        return null;
    }

    /// <summary>
    /// A run whose every job was skipped by an `if` did nothing, and showing it as the pipeline's
    /// latest would hide the last run that actually built something: a push skipped for touching
    /// only docs says nothing about main. Not so a run triggered by workflow_run, which is about
    /// the run that triggered it, a Dependabot pull request's say, not about its branch; see
    /// <see cref="IsHiddenSkip"/>.
    /// </summary>
    static bool IsIgnoredSkip(GitHubRunSummary run) =>
        run.Conclusion == "skipped" &&
        run.Event != "workflow_run";

    /// <summary>
    /// A skipped run triggered by workflow_run hides its branch's row, older runs and all. Passed
    /// over, a failure merging one pull request held the row red for good after that pull request
    /// was closed, with every run since skipped for being about something else. Shown, it was a
    /// grey row that said nothing.
    /// </summary>
    static bool IsHiddenSkip(GitHubRunSummary run) =>
        run is
        {
            Conclusion: "skipped",
            Event: "workflow_run"
        };

    public override async Task<IReadOnlyList<Build>> RecentSuccesses(ProviderContext context, Pipeline pipeline, Cancel cancel)
    {
        var workflowId = pipeline.Id[(pipeline.Id.LastIndexOf('/') + 1)..];
        var runs = await Runs(
            context,
            $"repos/{pipeline.RepoName}/actions/workflows/{workflowId}/runs?status=success&per_page=10",
            cancel);
        if (runs is null)
        {
            return [];
        }

        return runs
            .Select(_ => Convert(context.Connection.Id, pipeline.RepoName, pipeline, _, false)).ToList();
    }

    /// <summary>
    /// A page of runs, cached as the summaries builds are made from rather than as parsed; see
    /// <see cref="GitHubRunSummary"/>.
    /// </summary>
    static Task<GitHubRunSummary[]?> Runs(ProviderContext context, [Uri] string path, Cancel cancel) =>
        GetOrNone(context, path, GitHubContext.Default.GitHubRuns, Summarize, cancel);

    static GitHubRunSummary[] Summarize(GitHubRuns runs) =>
        [.. runs.WorkflowRuns.Select(_ => new GitHubRunSummary(_))];

    static Build Convert(string connectionId, string repository, Pipeline pipeline, GitHubRunSummary run, bool change)
    {
        var status = run.Status switch
        {
            "in_progress" => BuildStatus.Running,
            "queued" or "waiting" or "pending" or "requested" => BuildStatus.Queued,
            "completed" => run.Conclusion switch
            {
                "success" => BuildStatus.Succeeded,
                "failure" or "timed_out" or "startup_failure" => BuildStatus.Failed,
                "cancelled" => BuildStatus.Cancelled,
                _ => BuildStatus.Unknown
            },
            _ => BuildStatus.Unknown
        };
        var pullRequest = run.PullRequest;
        // The repository's page as its listing gave it, on the host the API names, which is not
        // github.com for GitHub Enterprise. Composed on github.com only for a pipeline without one.
        //language=uri
        var web = pipeline.RepoUrl ?? $"https://github.com/{repository}";
        // The branch's page is in the repository it lives in, a fork for a pull request from one.
        var headRepository = run.HeadRepository;
        var branchWeb = web;
        if (run.HeadRepositoryUrl is {Length: > 0} headRepositoryUrl)
        {
            branchWeb = headRepositoryUrl;
        }
        else if (headRepository is {Length: > 0} &&
                 Uri.TryCreate(web, UriKind.Absolute, out var page))
        {
            // Named without its page, it is on the repository's host.
            branchWeb = $"{page.GetLeftPart(UriPartial.Authority)}/{headRepository}";
        }

        // A fork's branch behind its owner, since a fork's main is not this repository's main.
        string? branch = null;
        if (run.HeadBranch is { } head)
        {
            branch = PullRequestBranches.Head(head, PullRequestBranches.ForkOwner(headRepository, repository));
        }

        var attempt = run.Started;
        return new(
            connectionId,
            pipeline.Id,
            pipeline.Name,
            repository,
            branch,
            run.RunNumber.ToString(),
            status,
            run.Status == "completed" ? run.Conclusion : run.Status,
            attempt,
            attempt,
            run.Status == "completed" ? run.UpdatedAt : null,
            null,
            run.HtmlUrl,
            run.HeadBranch is null ? null : $"{branchWeb}/tree/{run.HeadBranch}",
            pullRequest?.ToString(),
            pullRequest is null ? null : $"{web}/pull/{pullRequest}",
            run.HeadSha,
            run.Message,
            run.Actor,
            CanRetry: change && run.Status == "completed",
            CanCancel: change && run.Status != "completed",
            Join(repository, run.Id.ToString(), run.Conclusion),
            pipeline.Url,
            web,
            DefaultBranch: pipeline.DefaultBranch,
            OwnPullRequestsOnly: pipeline.OwnPullRequestsOnly);
    }

    public override Task Retry(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var verb = parts[2] is "failure" or "timed_out" ? "rerun-failed-jobs" : "rerun";
        return context.Http.Send(HttpMethod.Post, $"repos/{parts[0]}/actions/runs/{parts[1]}/{verb}", null, cancel);
    }

    public override Task Cancel(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Send(HttpMethod.Post, $"repos/{parts[0]}/actions/runs/{parts[1]}/cancel", null, cancel);
    }

    /// <summary>
    /// The logs of the latest attempt's jobs that failed or timed out, rather than every job's, so
    /// the one that broke is not buried under the ones that passed. A run that failed before it
    /// started a job, as one with a broken workflow file does, has none. Each log is a redirect to
    /// storage that wants no credential, which the handler follows.
    /// </summary>
    public override async Task<string> FetchLog(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var failed = new List<GitHubJob>();
        for (var page = 1; page <= maxPages; page++)
        {
            var jobs = await context.Http.Get(
                $"repos/{parts[0]}/actions/runs/{parts[1]}/jobs?filter=latest&per_page=100&page={page}",
                GitHubContext.Default.GitHubJobs,
                cancel);
            failed.AddRange(jobs.Jobs.Where(_ => _.Conclusion is "failure" or "timed_out"));
            if (jobs.Jobs.Count < 100)
            {
                break;
            }
        }

        var logs = new List<(string Name, string Log)>();
        foreach (var job in failed)
        {
            logs.Add((job.Name, await context.Http.GetLog($"repos/{parts[0]}/actions/jobs/{job.Id}/logs", cancel)));
        }

        return Sections(logs);
    }

    /// <summary>
    /// Every artifact the run uploaded. GitHub serves each as a zip whatever went into it, so the
    /// name it lists gains the extension the saved file will actually have.
    /// <para>
    /// An artifact past its retention is still listed, marked expired, and answers a download with
    /// a 410. It is carried as unavailable rather than left out, so a prompt can say the evidence
    /// existed and is gone rather than reading as a run that published nothing.
    /// </para>
    /// </summary>
    public override async Task<IReadOnlyList<BuildArtifact>> ListArtifacts(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var artifacts = new List<BuildArtifact>();
        for (var page = 1; page <= maxPages; page++)
        {
            var listed = await context.Http.Get(
                $"repos/{parts[0]}/actions/runs/{parts[1]}/artifacts?per_page=100&page={page}",
                GitHubContext.Default.GitHubArtifacts,
                cancel);
            artifacts.AddRange(listed.Artifacts.Select(_ => new BuildArtifact(
                _.Id.ToString(),
                $"{_.Name}.zip",
                _.SizeInBytes,
                _.Expired ? "expired" : null)));
            if (listed.Artifacts.Count < 100)
            {
                break;
            }
        }

        return artifacts;
    }

    /// <summary>
    /// The zip redirects to storage that carries its own signature in the URL, which the handler
    /// follows without the Authorization header. That is what makes it work rather than a problem
    /// to solve: the blob store refuses a credential it does not know.
    /// </summary>
    public override Task<long> DownloadArtifact(ProviderContext context, Build build, BuildArtifact artifact, Stream destination, long maxBytes, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Download($"repos/{parts[0]}/actions/artifacts/{artifact.Id}/zip", destination, maxBytes, cancel);
    }

    /// <summary>
    /// What became of a failed branch of a repository on this connection's host, whichever service
    /// built it. A pull request is asked for its own state. A fork's branch is asked for the newest
    /// pull request from it, since a fork's branch builds here only through one. Any other branch is
    /// asked whether it is still there, and then whether a tag of its name is, as a release
    /// workflow's run is named for its tag. The tags answer the question a missing branch's 404
    /// leaves open, whether the credential can see the repository at all: a repository it cannot see
    /// is a 404 there too, where one it can lists none.
    /// <para>
    /// A pull request the credential cannot see is a 404, and says nothing. A fine grained token
    /// without Pull requests or Contents read is refused with a 403, which the poller takes the same
    /// way rather than as a credential gone bad.
    /// </para>
    /// </summary>
    public override async Task<BranchFate> FateOf(ProviderContext context, BranchQuestion question, Cancel cancel)
    {
        if (RepositoryPath(context, question.Repository) is not { } repository ||
            repository.Count(_ => _ == '/') != 1)
        {
            return BranchFate.Unknown;
        }

        if (question.PullRequest is { } number)
        {
            var pullRequest = await GetOrNone(context, $"repos/{repository}/pulls/{Encode(number)}", GitHubContext.Default.GitHubPullRequest, cancel);
            return FateOf(pullRequest);
        }

        if (question.Branch.Contains(':'))
        {
            var fromFork = await GetOrNone(context, $"repos/{repository}/pulls?head={Encode(question.Branch)}&state=all&per_page=1", GitHubContext.Default.ListGitHubPullRequest, cancel);
            return FateOf(fromFork?.FirstOrDefault());
        }

        if (await GetOrNone(context, $"repos/{repository}/branches/{EncodePath(question.Branch)}", GitHubContext.Default.GitHubBranch, cancel) is not null)
        {
            return await FateOfPullRequestBuilt(context, repository, question, cancel);
        }

        var tags = await GetOrNone(context, $"repos/{repository}/git/matching-refs/tags/{EncodePath(question.Branch)}", GitHubContext.Default.ListGitHubRef, cancel);
        if (tags is null)
        {
            return BranchFate.Unknown;
        }

        // Matching refs are every ref that starts with the name, so v1 lists v1.1 too.
        if (tags.Any(_ => _.Ref == $"refs/tags/{question.Branch}"))
        {
            return BranchFate.Tag;
        }

        return BranchFate.Deleted;
    }

    /// <summary>
    /// A branch that is still there, asked for the newest pull request from it. A pull_request run
    /// often lists no pull request, so a pull request closed without its branch being deleted held
    /// its failed row red for good, the branch being all there was to ask about. The pull request
    /// speaks for the run only when its head is the commit the run built: a branch whose pull
    /// request was merged and that went on being pushed to, a long lived develop say, is still open.
    /// </summary>
    static async Task<BranchFate> FateOfPullRequestBuilt(ProviderContext context, string repository, BranchQuestion question, Cancel cancel)
    {
        if (question.Commit is not { } commit)
        {
            return BranchFate.Open;
        }

        var owner = repository[..repository.IndexOf('/')];
        var pullRequests = await GetOrNone(
            context,
            $"repos/{repository}/pulls?head={Encode($"{owner}:{question.Branch}")}&state=all&per_page=1",
            GitHubContext.Default.ListGitHubPullRequest,
            cancel);
        if (pullRequests?.FirstOrDefault() is { } pullRequest &&
            pullRequest.Head?.Sha == commit)
        {
            return FateOf(pullRequest);
        }

        return BranchFate.Open;
    }

    static BranchFate FateOf(GitHubPullRequest? pullRequest)
    {
        if (pullRequest is null)
        {
            return BranchFate.Unknown;
        }

        if (pullRequest.State == "open")
        {
            return BranchFate.Open;
        }

        if (pullRequest.MergedAt is not null)
        {
            return BranchFate.Merged;
        }

        return BranchFate.Closed;
    }

    /// <summary>
    /// What each pull request is asked for: enough to say how it stands without a request of its
    /// own. The head commit's rollup sums up every check and commit status on it, so an AppVeyor
    /// build posting to GitHub counts as Actions do. The head commit's date, the last comment and
    /// the last submitted review make <see cref="PullRequest.Modified"/>; a pending review is left
    /// out, since the last one being the user's own unsent draft would hide every review before
    /// it.
    /// </summary>
    const string pullRequestFields = listedFields + " " + activityFields;

    /// <summary>
    /// What a pull request is listed with, less its last comment and review: what others' are
    /// listed with, which ask those apart; see <see cref="Activity"/>.
    /// </summary>
    const string listedFields =
        "number title url isDraft createdAt updatedAt reviewDecision mergeable headRefName baseRefName " +
        "author{login} repository{nameWithOwner url} headRepository{nameWithOwner} " +
        "commits(last:1){nodes{commit{committedDate statusCheckRollup{state}}}}";

    // Every state but PENDING, which is a review only its author sees.
    const string submittedReviews = "states:[APPROVED,CHANGES_REQUESTED,COMMENTED,DISMISSED]";

    const string activityFields =
        "comments(last:1){nodes{createdAt}} " +
        "reviews(last:1," + submittedReviews + "){nodes{submittedAt}}";

    /// <summary>
    /// The most of each kind one request lists. A review queue or a list of one's own open pull
    /// requests longer than this is past reading in a tray.
    /// </summary>
    public const int PullRequestsPerSearch = 50;

    static string pullRequestQuery = string.Concat(
        "query{",
        Search("review", "review-requested:@me"),
        Search("authored", "author:@me"),
        "}fragment pr on PullRequest{",
        pullRequestFields,
        "}");

    /// <summary>
    /// One search under its alias, which names it in the answer.
    /// </summary>
    static string Search(string alias, string qualifier) =>
        $"{alias}:search(query:\"is:pr is:open archived:false {qualifier}\",type:ISSUE,first:{PullRequestsPerSearch}){{nodes{{...pr}}}}";

    /// <summary>
    /// Both searches in one GraphQL request. The REST search names no branch, checks or review,
    /// so it would cost a request a pull request on top, and it has a limit of its own of thirty a
    /// minute; this spends a point or two of the separate GraphQL budget. A review requested of a
    /// team the user is in counts, as GitHub's own review requests list counts it.
    /// <para>
    /// A pull request the token may not see, as in an organization that keeps OAuth apps out, is
    /// a null beside an error and the rest still arrive, so only an answer with no data at all
    /// fails. A connection named for one owner is about that owner's repositories, as discovery
    /// is, and keeps only theirs.
    /// </para>
    /// <para>
    /// Others' in the repositories watched follow, from <see cref="FetchOthers"/> through
    /// <see cref="OtherPullRequests"/>, on their own slower interval.
    /// </para>
    /// </summary>
    public override async Task<IReadOnlyList<PullRequest>> FetchPullRequests(ProviderContext context, Cancel cancel)
    {
        var body = HttpJson.Json(new(pullRequestQuery), GitHubGraphContext.Default.GitHubGraphRequest);
        var response = await context.Http.Send(HttpMethod.Post, GraphPath(context.Connection), body, GitHubGraphContext.Default.GitHubGraphResponse, cancel);
        if (response.Errors is {Count: > 0} errors)
        {
            if (errors.Any(_ => _.Type == "RATE_LIMITED"))
            {
                throw new RateLimitException(null);
            }

            if (response.Data is null)
            {
                throw new HttpRequestException($"Searching for pull requests failed: {errors[0].Message}");
            }

            Log.Warning("Searching {Connection} for pull requests left {Count} out: {Error}", context.Connection.Name, errors.Count, errors[0].Message);
        }

        var owner = context.Scope("owner");
        var pullRequests = new List<PullRequest>();
        Add(response.Data?.Review, PullRequestRole.Review);
        Add(response.Data?.Authored, PullRequestRole.Authored);
        var others = await OtherPullRequests.Of(context, _ => FetchOthers(context, _, cancel), DateTimeOffset.UtcNow, cancel);
        return OtherPullRequests.Beside(pullRequests, others);

        void Add(GitHubGraphSearch? search, PullRequestRole role)
        {
            if (search is null)
            {
                return;
            }

            foreach (var node in search.Nodes)
            {
                if (node is not {Url.Length: > 0, Repository: { } repository} ||
                    (owner.Length > 0 &&
                     !repository.NameWithOwner.StartsWith($"{owner}/", StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                pullRequests.Add(PullRequestOf(context.Connection.Id, role, node, repository));
            }
        }
    }

    /// <summary>
    /// The most of one repository's others a request lists, the newest first. A repository with
    /// more open than this is past reading in a tray, and each one asked for costs a share of a
    /// point whether it is there or not.
    /// </summary>
    public const int OthersPerRepository = 20;

    /// <summary>
    /// The most repositories one request asks of: a connection watching hundreds asks in several,
    /// each well under what GitHub allows one query to cost.
    /// </summary>
    public const int RepositoriesPerRequest = 50;

    /// <summary>
    /// The open pull requests of each watched repository, under an alias each in one GraphQL
    /// request, with the fields the user's own are asked for, so they are drawn alike, their last
    /// comment and review asked apart by <see cref="Activity"/>. A search naming every repository
    /// would cost less, but it is cut off at 256 characters, which a dozen names fill, and one busy
    /// repository would take the whole of its page. This costs about a point for every five
    /// repositories, every <see cref="OtherPullRequests.Interval"/>.
    /// <para>
    /// A repository the token may not see, or gone since its builds were listed, is a null beside
    /// an error, and the rest still arrive, as in the searches. Each one's own and those asked of
    /// the user come back too, and <see cref="OtherPullRequests.Beside"/> drops them.
    /// </para>
    /// </summary>
    async Task<IReadOnlyList<PullRequest>> FetchOthers(ProviderContext context, ImmutableArray<WatchedRepo> repos, Cancel cancel)
    {
        var named = new List<(string Owner, string Name)>();
        foreach (var repo in repos)
        {
            // Put in the query as written, so a name GitHub would not have given a repository is
            // left out rather than trusted inside quotes.
            if (repo.Name.Split('/') is [{Length: > 0} owner, {Length: > 0} name] &&
                Plain(owner) &&
                Plain(name))
            {
                named.Add((owner, name));
            }
        }

        var listed = new List<(GitHubGraphPullRequest Node, GitHubGraphRepository Repository)>();
        foreach (var chunk in named.Chunk(RepositoriesPerRequest))
        {
            var body = HttpJson.Json(new(OthersQuery(chunk)), GitHubGraphContext.Default.GitHubGraphRequest);
            var response = await context.Http.Send(HttpMethod.Post, GraphPath(context.Connection), body, GitHubGraphContext.Default.GitHubGraphRepositoriesResponse, cancel);
            if (response.Errors is {Count: > 0} errors)
            {
                if (errors.Any(_ => _.Type == "RATE_LIMITED"))
                {
                    throw new RateLimitException(null);
                }

                if (response.Data is null)
                {
                    throw new HttpRequestException($"Listing others' pull requests failed: {errors[0].Message}");
                }

                Log.Warning("Listing others' pull requests on {Connection} left {Count} out: {Error}", context.Connection.Name, errors.Count, errors[0].Message);
            }

            if (response.Data is not { } data)
            {
                continue;
            }

            foreach (var repository in data.Values)
            {
                foreach (var node in repository?.PullRequests?.Nodes ?? [])
                {
                    if (node is {Url.Length: > 0, Repository: { } inRepository})
                    {
                        listed.Add((node, inRepository));
                    }
                }
            }
        }

        await Activity(context, [.. listed.Select(_ => _.Node)], cancel);
        return [.. listed.Select(_ => PullRequestOf(context.Connection.Id, PullRequestRole.Other, _.Node, _.Repository))];
    }

    // Each of others' pull requests' last comment and review, by its address, as of the updatedAt
    // they were asked at.
    const string othersActivity = "github.others-activity";

    /// <summary>
    /// The most pull requests one request asks the activity of, which is as many as GitHub's nodes
    /// lookup takes.
    /// </summary>
    const int nodesPerRequest = 100;

    /// <summary>
    /// The last comment and review of each of others' pull requests, which make
    /// <see cref="PullRequest.Modified"/>. Asked for in the listing, they were two more lists a
    /// pull request, and GitHub charges each for every node it could hold, twenty pull requests a
    /// repository: fifty repositories cost about 31 points a listing rather than 11. A comment or a
    /// review moves updatedAt, so they are asked, by node id, only of those updated since the last
    /// listing, and remembered for the rest. One not answered keeps the head commit's date alone
    /// until the next listing asks it again.
    /// </summary>
    async Task Activity(ProviderContext context, List<GitHubGraphPullRequest> nodes, Cancel cancel)
    {
        context.Memory.TryGet<ImmutableDictionary<string, GitHubOtherActivity>>(othersActivity, out var known);
        known ??= ImmutableDictionary<string, GitHubOtherActivity>.Empty;
        var next = ImmutableDictionary.CreateBuilder<string, GitHubOtherActivity>(StringComparer.OrdinalIgnoreCase);
        var ask = new List<GitHubGraphPullRequest>();
        foreach (var node in nodes)
        {
            if (known.TryGetValue(node.Url, out var activity) &&
                activity.Updated == node.UpdatedAt)
            {
                node.Comments = activity.Comments;
                node.Reviews = activity.Reviews;
                next[node.Url] = activity;
                continue;
            }

            // Put in the query as written, so an id GitHub would not have given is left out
            // rather than trusted inside quotes.
            if (node.Id.Length > 0 &&
                node.Id.All(_ => char.IsAsciiLetterOrDigit(_) || _ is '-' or '_' or '=' or '+' or '/'))
            {
                ask.Add(node);
            }
        }

        foreach (var chunk in ask.Chunk(nodesPerRequest))
        {
            var answered = await AskActivity(context, chunk, cancel);
            foreach (var node in chunk)
            {
                if (!answered.TryGetValue(node.Id, out var found))
                {
                    continue;
                }

                node.Comments = found.Comments;
                node.Reviews = found.Reviews;
                next[node.Url] = new(node.UpdatedAt, found.Comments, found.Reviews);
            }
        }

        context.Memory.Set(othersActivity, next.ToImmutable());
    }

    async Task<Dictionary<string, GitHubGraphPullRequest>> AskActivity(ProviderContext context, GitHubGraphPullRequest[] nodes, Cancel cancel)
    {
        var ids = string.Join(',', nodes.Select(_ => $"\"{_.Id}\""));
        var query = $"query{{nodes(ids:[{ids}]){{...on PullRequest{{id {activityFields}}}}}}}";
        var body = HttpJson.Json(new(query), GitHubGraphContext.Default.GitHubGraphRequest);
        var response = await context.Http.Send(HttpMethod.Post, GraphPath(context.Connection), body, GitHubGraphContext.Default.GitHubGraphNodesResponse, cancel);
        if (response.Errors is {Count: > 0} errors)
        {
            if (errors.Any(_ => _.Type == "RATE_LIMITED"))
            {
                throw new RateLimitException(null);
            }

            if (response.Data is null)
            {
                throw new HttpRequestException($"Asking for others' pull requests' last comments and reviews failed: {errors[0].Message}");
            }

            Log.Warning("Asking for others' pull requests' last comments and reviews on {Connection} left {Count} out: {Error}", context.Connection.Name, errors.Count, errors[0].Message);
        }

        var answered = new Dictionary<string, GitHubGraphPullRequest>(StringComparer.Ordinal);
        foreach (var node in response.Data?.Nodes ?? [])
        {
            if (node is {Id.Length: > 0})
            {
                answered[node.Id] = node;
            }
        }

        return answered;
    }

    public override Task<IReadOnlyList<CodeAlert>> FetchCodeAlerts(ProviderContext context, Cancel cancel) =>
        GitHubAlerts.Fetch(context, cancel);

    static bool Plain(string part) =>
        part.All(_ => char.IsAsciiLetterOrDigit(_) || _ is '-' or '_' or '.');

    /// <summary>
    /// The most of each list one request reads, which is as many as GitHub gives: the newest
    /// hundred comments of the conversation, reviews and threads.
    /// </summary>
    const int commentsPerRequest = 100;

    /// <summary>
    /// The most of one thread's comments a request reads. Kept under what GitHub gives, since it is
    /// asked of every thread, and past any thread people have.
    /// </summary>
    const int commentsPerThread = 50;

    static string CommentsQuery(string owner, string name, long number) =>
        $"query{{repository(owner:\"{owner}\",name:\"{name}\"){{pullRequest(number:{number.ToString(CultureInfo.InvariantCulture)}){{" +
        $"comments(last:{commentsPerRequest}){{totalCount nodes{{author{{login}} createdAt body isMinimized}}}} " +
        $"reviews(last:{commentsPerRequest},{submittedReviews}){{totalCount nodes{{author{{login}} submittedAt state body isMinimized}}}} " +
        $"reviewThreads(last:{commentsPerRequest}){{totalCount nodes{{isResolved isOutdated path line originalLine diffSide " +
        $"comments(last:{commentsPerThread}){{totalCount nodes{{author{{login}} createdAt state body isMinimized}}}}}}}}}}}}}}";

    /// <summary>
    /// The conversation on the page as one thread, the summaries its reviews were submitted with
    /// among its comments as the page has them, and then the threads on the lines of the change.
    /// One GraphQL request for a point: REST has the comments and the reviews in three listings, and
    /// does not say in any of them whether a thread is resolved.
    /// </summary>
    public override async Task<PullRequestComments> FetchComments(ProviderContext context, PullRequest pullRequest, Cancel cancel)
    {
        // Put in the query as written, as the watched repositories are.
        if (pullRequest.RepoName.Split('/') is not [{Length: > 0} owner, {Length: > 0} name] ||
            !Plain(owner) ||
            !Plain(name) ||
            !long.TryParse(pullRequest.Number, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
        {
            throw new InvalidOperationException($"{pullRequest.RepoName}#{pullRequest.Number} is not a pull request GitHub can be asked for");
        }

        var body = HttpJson.Json(new(CommentsQuery(owner, name, number)), GitHubGraphContext.Default.GitHubGraphRequest);
        var response = await context.Http.Send(HttpMethod.Post, GraphPath(context.Connection), body, PullRequestCommentsContext.Default.GitHubGraphDiscussionResponse, cancel);
        var discussion = response.Data?.Repository?.PullRequest;
        if (response.Errors is {Count: > 0} errors)
        {
            if (errors.Any(_ => _.Type == "RATE_LIMITED"))
            {
                throw new RateLimitException(null);
            }

            if (discussion is not null)
            {
                Log.Warning("Reading the comments of {PullRequest} left {Count} out: {Error}", pullRequest.Url, errors.Count, errors[0].Message);
            }
        }

        if (discussion is null)
        {
            throw new HttpRequestException($"Reading the comments of {pullRequest.Url} failed: {response.Errors?.FirstOrDefault()?.Message ?? "GitHub has no such pull request"}");
        }

        var threads = new List<PullRequestThread>();
        List<PullRequestComment> conversation =
        [
            .. Remarks(discussion.Comments)
                .Concat(Remarks(discussion.Reviews))
                .OrderBy(_ => _.Created)
        ];
        if (conversation.Count > 0)
        {
            threads.Add(new(conversation));
        }

        var notRead = discussion.Comments.Missing + discussion.Reviews.Missing + discussion.ReviewThreads.Missing;
        foreach (var thread in discussion.ReviewThreads.Found)
        {
            notRead += thread.Comments.Missing;
            List<PullRequestComment> comments = [.. Remarks(thread.Comments)];
            if (comments.Count > 0)
            {
                threads.Add(
                    new(
                        comments,
                        thread.Path,
                        thread.Line ?? thread.OriginalLine,
                        thread.DiffSide == "LEFT",
                        thread.IsOutdated,
                        thread.IsResolved));
            }
        }

        return new(threads, notRead);
    }

    /// <summary>
    /// Those with something in them. A review submitted with only its line comments has no text of
    /// its own, and a line comment still pending is in a review the user has not sent, so read as
    /// one, a note only they can see would be taken for something said to the author.
    /// </summary>
    static IEnumerable<PullRequestComment> Remarks(GitHubGraphPage<GitHubGraphRemark> page) =>
        page.Found
            .Where(_ => _.State != "PENDING" &&
                        !string.IsNullOrWhiteSpace(_.Body))
            .Select(_ => new PullRequestComment(
                _.Author?.Login,
                _.CreatedAt ?? _.SubmittedAt ?? default,
                _.Body,
                VerdictOf(_.State),
                _.IsMinimized));

    static PullRequestReview VerdictOf(string? state) =>
        state switch
        {
            "APPROVED" => PullRequestReview.Approved,
            "CHANGES_REQUESTED" => PullRequestReview.ChangesRequested,
            _ => PullRequestReview.None
        };

    static string OthersQuery(IReadOnlyList<(string Owner, string Name)> repos)
    {
        var builder = new StringBuilder("query{");
        for (var index = 0; index < repos.Count; index++)
        {
            var (owner, name) = repos[index];
            builder.Append(CultureInfo.InvariantCulture, $"r{index}:repository(owner:\"{owner}\",name:\"{name}\"){{pullRequests(states:OPEN,first:{OthersPerRepository},orderBy:{{field:CREATED_AT,direction:DESC}}){{nodes{{...pr}}}}}}");
        }

        builder.Append("}fragment pr on PullRequest{id ");
        builder.Append(listedFields);
        builder.Append('}');
        return builder.ToString();
    }

    static PullRequest PullRequestOf(string connectionId, PullRequestRole role, GitHubGraphPullRequest node, GitHubGraphRepository repository)
    {
        var headCommit = node.Commits?.Nodes.LastOrDefault()?.Commit;
        return new(
            connectionId,
            role,
            repository.NameWithOwner,
            repository.Url,
            node.Number.ToString(CultureInfo.InvariantCulture),
            node.Title,
            node.Url,
            node.Author?.Login,
            node.IsDraft,
            ChecksOf(headCommit?.StatusCheckRollup),
            node.ReviewDecision switch
            {
                "APPROVED" => PullRequestReview.Approved,
                "CHANGES_REQUESTED" => PullRequestReview.ChangesRequested,
                "REVIEW_REQUIRED" => PullRequestReview.Required,
                _ => PullRequestReview.None
            },
            node.Mergeable == "CONFLICTING",
            node.HeadRefName,
            node.HeadRepository is {NameWithOwner.Length: > 0} head &&
            !string.Equals(head.NameWithOwner, repository.NameWithOwner, StringComparison.OrdinalIgnoreCase)
                ? head.NameWithOwner
                : null,
            node.BaseRefName,
            node.CreatedAt,
            node.UpdatedAt,
            ModifiedOf(node, headCommit));
    }

    /// <summary>
    /// The latest of the head commit, the last comment and the last submitted review, and never
    /// before the pull request was opened: a branch of commits made a week before it was opened
    /// has changed nothing since it was. Not GitHub's own updatedAt, which a label, an assignee, a
    /// review request or a bot moves as surely as a push does.
    /// </summary>
    static DateTimeOffset ModifiedOf(GitHubGraphPullRequest node, GitHubGraphCommit? headCommit)
    {
        DateTimeOffset?[] dates =
        [
            headCommit?.CommittedDate,
            node.Comments?.Nodes.LastOrDefault()?.CreatedAt,
            node.Reviews?.Nodes.LastOrDefault()?.SubmittedAt
        ];
        var modified = node.CreatedAt;
        foreach (var date in dates)
        {
            if (date is { } value &&
                value > modified)
            {
                modified = value;
            }
        }

        return modified;
    }

    static PullRequestChecks ChecksOf(GitHubGraphRollup? rollup) =>
        rollup?.State switch
        {
            "SUCCESS" => PullRequestChecks.Passing,
            "FAILURE" or "ERROR" => PullRequestChecks.Failing,
            "PENDING" or "EXPECTED" => PullRequestChecks.Pending,
            _ => PullRequestChecks.None
        };

    /// <summary>
    /// Where GraphQL is served, relative to <see cref="BaseAddress"/>: beside REST on github.com,
    /// and at /api/graphql on an enterprise server, whose REST is under /api/v3.
    /// </summary>
    [return: Uri]
    string GraphPath(Connection connection)
    {
        if (BaseAddress(connection).AbsolutePath.EndsWith("/v3/", StringComparison.OrdinalIgnoreCase))
        {
            return "../graphql";
        }

        return "graphql";
    }

    public override async Task<ConnectionTest> Test(ProviderContext context, Cancel cancel)
    {
        var user = await context.Http.Get("user", GitHubContext.Default.GitHubUser, cancel);
        return new(true, $"Signed in as {user.Login}", await AccessOrUnknown(context, cancel));
    }

    /// <summary>
    /// An OAuth App's token and a classic personal access token list their scopes in
    /// X-OAuth-Scopes. GitHub documents the header for no other token, so a response without it
    /// says nothing, as for a fine grained token. Re-running and cancelling a run need the repo
    /// scope, and with none of the repository scopes a token reads public information only.
    /// public_repo alone is left unknown: the documentation names only repo, so hiding the buttons
    /// could hide what works.
    /// </summary>
    public override async Task<BuildAccess> Access(ProviderContext context, Cancel cancel)
    {
        var header = await context.Http.GetHeader("user", "X-OAuth-Scopes", cancel);
        if (header is null)
        {
            return BuildAccess.Unknown;
        }

        var scopes = header.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (scopes.Contains("repo"))
        {
            return BuildAccess.Change;
        }

        if (scopes.Contains("public_repo"))
        {
            return BuildAccess.Unknown;
        }

        return BuildAccess.Watch;
    }
}
