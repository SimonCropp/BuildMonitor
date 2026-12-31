/// <summary>
/// https://docs.gitlab.com/api/pipelines/
/// </summary>
sealed class GitLabProvider : ProviderBase
{
    public override ProviderDescriptor Descriptor => ProviderDescriptors.GitLab;

    /// <summary>
    /// Reporter, the lowest access level that can read pipelines. Membership alone includes
    /// projects where the user is only a Guest, whose pipelines answer 403, and one of those put
    /// the whole connection into sign in required.
    /// </summary>
    const string readsPipelines = "min_access_level=20";

    /// <summary>
    /// Developer, the lowest access level that can retry and cancel pipelines.
    /// </summary>
    const string changesPipelines = "min_access_level=30";

    const int pageSize = 100;

    /// <summary>
    /// The most pages of a project listing read. One page was all discovery read, and a group of a
    /// hundred and forty projects showed the hundred most recently active and nothing of the rest.
    /// Past this a listing is cut, and says so in the log, rather than spending a request a page on
    /// an instance-wide administrator's every project each discovery.
    /// </summary>
    const int maxPages = 20;

    // Whether the user is an administrator, whose rights do not come from a role in each project,
    // and the projects the user may only watch, as of the last discovery.
    const string administrator = "gitlab.administrator";
    const string readOnly = "gitlab.read-only";

    /// <summary>
    /// Projects in one GraphQL request. A query may hold 10,000 characters, and fifty global ids
    /// with the fields stay well inside that.
    /// </summary>
    const int chunkSize = 50;

    const string pipelineFields = "id iid status ref sha createdAt updatedAt startedAt finishedAt user{name} mergeRequest{iid sourceBranch sourceProject{fullPath webUrl}}";

    public override Uri BaseAddress(Connection connection) =>
        new(base.BaseAddress(connection), "api/v4/");

    public override async Task<IReadOnlyList<Pipeline>> DiscoverPipelines(ProviderContext context, Cancel cancel)
    {
        var (projects, complete) = await Projects(context, readsPipelines, cancel);
        if (!complete)
        {
            Log.Warning("{Connection} lists more than {Count} GitLab projects; only those are watched. Enter a group to watch fewer", context.Connection.Name, projects.Count);
        }

        context.Memory.Set(readOnly, await ReadOnly(context, projects, cancel));
        return projects
            .Select(_ => new Pipeline(_.Id.ToString(), _.PathWithNamespace, _.PathWithNamespace, null, $"{_.WebUrl}/-/pipelines", _.WebUrl, DefaultBranch: _.DefaultBranch))
            .ToList();
    }

    /// <summary>
    /// Every page of a project listing, up to <see cref="maxPages"/>, and whether it ran out before
    /// that. The first page's address is the listing's own, so its cached ETag outlives this. A
    /// project is kept once: one whose activity moved it up a page between two requests is listed
    /// twice.
    /// </summary>
    static async Task<(List<GitLabProject> Projects, bool Complete)> Projects(ProviderContext context, string accessLevel, Cancel cancel)
    {
        var listing = Listing(context, accessLevel);
        var all = new List<GitLabProject>();
        var seen = new HashSet<long>();
        for (var page = 1; page <= maxPages; page++)
        {
            //language=uri
            var path = listing;
            if (page > 1)
            {
                path = $"{listing}&page={page}";
            }

            var projects = await context.Http.Get(path, GitLabContext.Default.ListGitLabProject, cancel);
            all.AddRange(projects.Where(_ => seen.Add(_.Id)));
            if (projects.Count < pageSize)
            {
                return (all, true);
            }
        }

        return (all, false);
    }

    [return: Uri]
    static string Listing(ProviderContext context, string accessLevel)
    {
        var group = context.Scope("group");
        if (group.Length == 0)
        {
            return $"projects?membership=true&{accessLevel}&simple=true&archived=false&order_by=last_activity_at&per_page={pageSize}";
        }

        return $"groups/{Encode(group)}/projects?include_subgroups=true&{accessLevel}&simple=true&archived=false&order_by=last_activity_at&per_page={pageSize}";
    }

    /// <summary>
    /// The projects where the user is only a Reporter, which answer a retry or a cancel with 403:
    /// those missing from the same listing at Developer, read to its last page. One cut at
    /// <see cref="maxPages"/> can leave out a project the first listing has, so then none are read
    /// only. Not asked when the connection can only watch, which offers nothing anyway, or for an
    /// administrator. A listing that fails keeps what the last one found.
    /// </summary>
    static async Task<ImmutableHashSet<string>> ReadOnly(ProviderContext context, List<GitLabProject> projects, Cancel cancel)
    {
        if (context.Access == BuildAccess.Watch ||
            (context.Memory.TryGet<bool>(administrator, out var isAdministrator) && isAdministrator))
        {
            return [];
        }

        List<GitLabProject> changeable;
        try
        {
            (changeable, var complete) = await Projects(context, changesPipelines, cancel);
            if (!complete)
            {
                return [];
            }
        }
        catch (HttpRequestException exception)
        {
            Log.Warning(exception, "Listing the GitLab projects {Connection} may change failed", context.Connection.Name);
            return ReadOnly(context);
        }

        var ids = changeable.Select(_ => _.Id).ToHashSet();
        return [..projects.Where(_ => !ids.Contains(_.Id)).Select(_ => _.Id.ToString())];
    }

    static ImmutableHashSet<string> ReadOnly(ProviderContext context)
    {
        if (context.Memory.TryGet<ImmutableHashSet<string>>(readOnly, out var known))
        {
            return known;
        }

        return [];
    }

    /// <summary>
    /// How long a server whose GraphQL failed is fetched over REST before GraphQL is asked again.
    /// Asked every poll, a server without it paid a failed request before the REST ones each time.
    /// Only an answer that says the server has none, or will not take the query, starts it; see
    /// <see cref="Unsupported"/> and <see cref="GitLabGraphResponse.Ran"/>.
    /// </summary>
    static TimeSpan graphRetry = TimeSpan.FromHours(1);

    internal const string graphFailed = "gitlab.graph-failed";

    /// <summary>
    /// The merge request of each merge request pipeline, by project and number, as GraphQL named it
    /// or REST asked for it. One entry a merge request, kept for the poller's life: a merge request's
    /// source branch never changes.
    /// </summary>
    const string mergeRequests = "gitlab.merge-requests";

    /// <summary>
    /// A project that refuses its pipelines, a 403, has no builds, and the rest are fetched. The
    /// project listing names every project the user is a Reporter of, one with CI/CD turned off
    /// among them, whose pipelines are refused whatever the role, and the whole connection is one
    /// group: thrown, that one refusal failed every project's fetch and put the connection into
    /// sign in required, which no sign in changes. Only when every project asked refused, and
    /// GraphQL covered none, is the refusal thrown, as it is then the token's rather than a
    /// project's.
    /// </summary>
    public override async Task<IReadOnlyList<Build>> FetchBuilds(ProviderContext context, IReadOnlyList<Pipeline> pipelines, int perPipeline, Cancel cancel)
    {
        // Made here, ahead of the requests that fan out, so they all add to the one.
        MergeRequests(context);
        var builds = new List<Build>();
        var answered = false;
        var refused = new HashSet<string>();
        AuthException? refusal = null;
        // In id order rather than discovery's, most recently active first, so a rediscovery that
        // reorders the projects keeps each request's URL, and the ETag cached for it.
        foreach (var chunk in pipelines.OrderBy(_ => long.Parse(_.Id, CultureInfo.InvariantCulture)).Chunk(chunkSize))
        {
            var covered = await Graph(context, chunk, perPipeline, builds, cancel);
            answered |= covered.Count > 0;
            var uncovered = chunk.Where(_ => !covered.Contains(_.Id)).ToList();
            // Concurrently, as the whole connection is one group, and a project at a time cost a
            // request per project in turn every ten to thirty seconds while anything ran.
            var perProject = await Concurrently.Map(
                uncovered,
                (pipeline, token) => RestOrRefusal(context, pipeline, perPipeline, token),
                cancel);
            for (var index = 0; index < uncovered.Count; index++)
            {
                var (runs, exception) = perProject[index];
                if (exception is null)
                {
                    answered = true;
                    builds.AddRange(runs);
                    continue;
                }

                refused.Add(uncovered[index].Id);
                refusal ??= exception;
            }

            // Not a project that has just refused, which would only refuse its default branch too.
            var defaults = await Concurrently.Map(
                chunk.Where(_ => !refused.Contains(_.Id) && MissesDefaultRun(context, _, builds)).ToList(),
                (pipeline, token) => DefaultRun(context, pipeline, token),
                cancel);
            builds.AddRange(defaults.OfType<Build>());
        }

        if (!answered &&
            refusal is not null)
        {
            throw refusal;
        }

        var readOnlyProjects = ReadOnly(context);
        return [..builds.Select(_ => Offered(_, readOnlyProjects))];
    }

    /// <summary>
    /// <see cref="Rest"/>, with a project's refusal handed back rather than thrown; see
    /// <see cref="FetchBuilds"/>.
    /// </summary>
    static async Task<(List<Build> Builds, AuthException? Refusal)> RestOrRefusal(ProviderContext context, Pipeline pipeline, int perPipeline, Cancel cancel, string? branch = null)
    {
        try
        {
            return (await Rest(context, pipeline, perPipeline, cancel, branch), null);
        }
        catch (AuthException exception) when (exception.Status == HttpStatusCode.Forbidden)
        {
            Log.Debug("{Project} refused {Connection} its pipelines: {Error}", pipeline.RepoName, context.Connection.Name, exception.Message);
            return ([], exception);
        }
    }

    /// <summary>
    /// Whether a project's window left out its default branch, as a burst of merge requests does to
    /// its last five pipelines, and it was not asked for that lately and found none.
    /// </summary>
    static bool MissesDefaultRun(ProviderContext context, Pipeline pipeline, List<Build> builds) =>
        pipeline.DefaultBranch is { } branch &&
        !builds.Any(_ => _.PipelineId == pipeline.Id && _.Branch == branch) &&
        !DefaultRunMemory.KnownNone(context.Memory, pipeline.Id, branch, DateTimeOffset.UtcNow);

    /// <summary>
    /// The project's newest pipeline on its default branch, asked for by ref, which leaves out the
    /// merge request pipelines whose ref is the merge request's. One with none since the history
    /// cutoff is not asked again for an hour, and nor is one that refuses, as a project GraphQL
    /// answered for with CI/CD turned off does.
    /// </summary>
    static async Task<Build?> DefaultRun(ProviderContext context, Pipeline pipeline, Cancel cancel)
    {
        var branch = pipeline.DefaultBranch!;
        var (runs, _) = await RestOrRefusal(context, pipeline, 1, cancel, branch);
        var run = runs.FirstOrDefault(_ => _.Branch == branch);
        if (run is null)
        {
            DefaultRunMemory.None(context.Memory, pipeline.Id, branch, DateTimeOffset.UtcNow);
            return null;
        }

        DefaultRunMemory.Found(context.Memory, pipeline.Id, branch);
        return run;
    }

    static Build Offered(Build build, ImmutableHashSet<string> readOnlyProjects)
    {
        if (readOnlyProjects.Contains(build.PipelineId))
        {
            return build.WatchOnly();
        }

        return build;
    }

    /// <summary>
    /// The latest pipelines of up to fifty projects in one GraphQL request, where REST needs a
    /// request per project and another per running pipeline for its start time; it also names who
    /// started each. Returns the projects it covered. A project missing from the answer, because
    /// the server has no GraphQL, rejected a field, or answered as if anonymous and left private
    /// projects out, is fetched over REST instead, so no project is dropped without a word.
    /// </summary>
    static async Task<HashSet<string>> Graph(ProviderContext context, Pipeline[] chunk, int perPipeline, List<Build> builds, Cancel cancel)
    {
        if (context.Memory.TryGet<DateTimeOffset>(graphFailed, out var failed) &&
            DateTimeOffset.UtcNow - failed < graphRetry)
        {
            return [];
        }

        var byGlobalId = chunk.ToDictionary(_ => $"gid://gitlab/Project/{_.Id}");
        var ids = string.Join(',', byGlobalId.Keys.Select(_ => $"\"{_}\""));
        var query = string.Concat(
            "{projects(ids:[",
            ids,
            "],first:",
            chunk.Length.ToString(CultureInfo.InvariantCulture),
            "){nodes{id pipelines(first:",
            perPipeline.ToString(CultureInfo.InvariantCulture),
            context.Since is { } since ? $",updatedAfter:\"{Iso(since)}\"" : "",
            "){nodes{",
            pipelineFields,
            "}}}}}");
        GitLabGraphResponse response;
        try
        {
            response = await context.Http.Get($"../graphql?query={Uri.EscapeDataString(query)}", GitLabGraphContext.Default.GitLabGraphResponse, cancel);
        }
        catch (HttpRequestException exception) when (Unsupported(exception))
        {
            Log.Warning(exception, "GitLab GraphQL is unavailable; fetching over REST for an hour");
            context.Memory.Set(graphFailed, DateTimeOffset.UtcNow);
            return [];
        }

        if (response.Errors is {Count: > 0} errors)
        {
            if (response.Ran)
            {
                // The query ran and failed on the way, as one that timed out does: the next poll asks
                // again, and REST fills this one in.
                Log.Warning("GitLab GraphQL answered with an error; fetching over REST this time: {Error}", errors[0].Message);
                return [];
            }

            Log.Warning("GitLab GraphQL refused the query; fetching over REST for an hour: {Error}", errors[0].Message);
            context.Memory.Set(graphFailed, DateTimeOffset.UtcNow);
            return [];
        }

        var nodes = response.Data?.Projects?.Nodes;
        if (nodes == null)
        {
            return [];
        }

        var known = MergeRequests(context);
        var covered = new HashSet<string>();
        foreach (var project in nodes)
        {
            if (!byGlobalId.TryGetValue(project.Id, out var pipeline))
            {
                continue;
            }

            covered.Add(pipeline.Id);
            var pipelinesNodes = project.Pipelines?.Nodes;
            if (pipelinesNodes == null)
            {
                continue;
            }

            foreach (var node in pipelinesNodes)
            {
                if (node.MergeRequest is { } request &&
                    MergeRequestNumber(node.Ref) is { } number)
                {
                    known[MergeRequestKey(pipeline, number)] = request;
                }

                builds.Add(Convert(context.Connection.Id, pipeline, Run(node, pipeline), node.User?.Name, node.MergeRequest));
            }
        }

        return covered;
    }

    /// <summary>
    /// Whether a failed GraphQL request says the server has none: a 404, or an answer that was not
    /// JSON, as a web page in its place is. A request that got no answer, refused or cut off, says
    /// nothing about the server, and is thrown to fail the poll as it would over REST: read as a
    /// server without GraphQL, one dropped connection sent the whole connection to REST for an hour.
    /// </summary>
    static bool Unsupported(HttpRequestException exception) =>
        exception.StatusCode == HttpStatusCode.NotFound ||
        exception is
        {
            StatusCode: null,
            HttpRequestError: HttpRequestError.Unknown,
            InnerException: null or JsonException
        };

    /// <summary>
    /// Updated rather than created, the one date both the GraphQL field and the REST listing take on
    /// every supported GitLab, so a retry of an older pipeline still shows.
    /// </summary>
    static string Iso(DateTimeOffset since) =>
        since.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <param name="branch">The one ref to list the pipelines of, or null for every ref.</param>
    static async Task<List<Build>> Rest(ProviderContext context, Pipeline pipeline, int perPipeline, Cancel cancel, string? branch = null)
    {
        var builds = new List<Build>();
        var updated = context.Since is { } since ? $"&updated_after={Encode(Iso(since))}" : "";
        var onBranch = branch is null ? "" : $"&ref={Encode(branch)}";
        // A project deleted since discovery answers with a 404, which would fail the whole fetch;
        // it has no builds until the next discovery drops it.
        var runs = await GetOrNone(context, $"projects/{pipeline.Id}/pipelines?per_page={perPipeline}{onBranch}{updated}", GitLabContext.Default.ListGitLabPipeline, cancel);
        if (runs is null)
        {
            return builds;
        }

        foreach (var run in runs)
        {
            // The listing carries no timings; only a live run is worth the second call. They go on a
            // copy, as a listing answered with a 304 hands back the runs parsed for an earlier poll.
            var timed = run;
            if (run.Status is "running" or "pending")
            {
                var detail = await context.Http.Get($"projects/{pipeline.Id}/pipelines/{run.Id}", GitLabContext.Default.GitLabPipeline, cancel);
                timed = run with
                {
                    StartedAt = detail.StartedAt,
                    FinishedAt = detail.FinishedAt
                };
            }

            builds.Add(Convert(context.Connection.Id, pipeline, timed, null, await MergeRequestOf(context, pipeline, run, cancel)));
        }

        return builds;
    }

    static ConcurrentDictionary<string, GitLabGraphMergeRequest> MergeRequests(ProviderContext context)
    {
        if (context.Memory.TryGet<ConcurrentDictionary<string, GitLabGraphMergeRequest>>(mergeRequests, out var known))
        {
            return known;
        }

        var created = new ConcurrentDictionary<string, GitLabGraphMergeRequest>();
        context.Memory.Set(mergeRequests, created);
        return created;
    }

    static string MergeRequestKey(Pipeline pipeline, string number) =>
        $"{pipeline.Id}!{number}";

    /// <summary>
    /// The number of the merge request a pipeline ran for, from its ref, or null for a branch's or a
    /// tag's.
    /// </summary>
    static string? MergeRequestNumber(string? reference)
    {
        if (reference is null ||
            !reference.StartsWith("refs/merge-requests/", StringComparison.Ordinal))
        {
            return null;
        }

        return reference.Split('/')[2];
    }

    /// <summary>
    /// The merge request a pipeline listed over REST ran for, which the listing names only by its
    /// ref. GraphQL names its source branch, and REST had shown it as <c>merge-requests/n</c>, so a
    /// connection that went from one to the other moved every merge request's row to another branch,
    /// and an hour later back again. What GraphQL named is used where it named it; otherwise the
    /// merge request is asked for once, and its source project too when that is a fork. One that
    /// cannot be read is remembered as such, and shown as <c>merge-requests/n</c>, as GraphQL shows a
    /// merge request from a fork the token cannot see.
    /// </summary>
    static async Task<GitLabGraphMergeRequest?> MergeRequestOf(ProviderContext context, Pipeline pipeline, GitLabPipeline run, Cancel cancel)
    {
        if (MergeRequestNumber(run.Ref) is not { } number)
        {
            return null;
        }

        var known = MergeRequests(context);
        var key = MergeRequestKey(pipeline, number);
        if (known.TryGetValue(key, out var remembered))
        {
            return remembered;
        }

        var request = await GetOrNone(context, $"projects/{pipeline.Id}/merge_requests/{number}", GitLabContext.Default.GitLabMergeRequest, cancel);
        var found = new GitLabGraphMergeRequest
        {
            Iid = number,
            SourceBranch = request?.SourceBranch,
            SourceProject = await SourceProject(context, pipeline, request?.SourceProjectId, cancel)
        };
        known[key] = found;
        return found;
    }

    static async Task<GitLabGraphProject?> SourceProject(ProviderContext context, Pipeline pipeline, long? id, Cancel cancel)
    {
        if (id is not { } sourceId)
        {
            return null;
        }

        var sourcePath = sourceId.ToString(CultureInfo.InvariantCulture);
        if (sourcePath == pipeline.Id)
        {
            return new()
            {
                FullPath = pipeline.RepoName,
                WebUrl = pipeline.RepoUrl
            };
        }

        // A fork the token cannot see answers with a 404.
        var fork = await GetOrNone(context, $"projects/{sourcePath}", GitLabContext.Default.GitLabProject, cancel);
        if (fork is null)
        {
            return null;
        }

        return new()
        {
            FullPath = fork.PathWithNamespace,
            WebUrl = fork.WebUrl
        };
    }

    static GitLabPipeline Run(GitLabGraphPipeline node, Pipeline pipeline)
    {
        var id = long.Parse(node.Id[(node.Id.LastIndexOf('/') + 1)..], CultureInfo.InvariantCulture);
        var web = pipeline.RepoUrl!;
        return new()
        {
            Id = id,
            Iid = long.Parse(node.Iid, CultureInfo.InvariantCulture),
            Status = node.Status.ToLowerInvariant(),
            Ref = node.Ref,
            Sha = node.Sha,
            WebUrl = $"{web}/-/pipelines/{id}",
            CreatedAt = node.CreatedAt,
            UpdatedAt = node.UpdatedAt,
            StartedAt = node.StartedAt,
            FinishedAt = node.FinishedAt
        };
    }

    /// <param name="request">The merge request of a merge request pipeline, as GraphQL named it or
    /// <see cref="MergeRequestOf"/> found it, or null.</param>
    static Build Convert(string connectionId, Pipeline pipeline, GitLabPipeline run, string? author, GitLabGraphMergeRequest? request)
    {
        var status = run.Status switch
        {
            "created" or "waiting_for_resource" or "preparing" or "pending" or "scheduled" or "waiting_for_callback" => BuildStatus.Queued,
            "running" or "canceling" => BuildStatus.Running,
            "success" => BuildStatus.Succeeded,
            "failed" => BuildStatus.Failed,
            "canceled" => BuildStatus.Cancelled,
            _ => BuildStatus.Unknown
        };
        var web = pipeline.RepoUrl!;
        string? mergeRequest = null;
        var branch = run.Ref;
        var branchUrl = branch is null ? null : $"{web}/-/tree/{branch}";
        if (MergeRequestNumber(run.Ref) is { } number)
        {
            mergeRequest = number;
            (branch, branchUrl) = MergeRequestBranch(pipeline, mergeRequest, request);
        }

        var finished = status is BuildStatus.Succeeded or BuildStatus.Failed or BuildStatus.Cancelled ? run.FinishedAt ?? run.UpdatedAt : null;
        var queued = run.CreatedAt;
        var started = run.StartedAt ?? run.CreatedAt;
        // A pipeline going again after it finished, from a retry or a job played since, keeps its
        // first run's created_at and started_at, and its finish: GitLab moves a finished pipeline
        // straight back to running and sets started_at only once. Counted from those, a pipeline
        // retried in the morning read as running since the night before, which past six hours the
        // poller took for a stale run and stopped fetching often. Its updated_at is when it went
        // back, that being its last change of status, which a job retried while it runs leaves alone.
        if (status is BuildStatus.Queued or BuildStatus.Running &&
            run.FinishedAt is not null &&
            run.UpdatedAt is { } again)
        {
            queued = again;
            started = again;
        }

        return new(
            connectionId,
            pipeline.Id,
            pipeline.Name,
            pipeline.RepoName,
            branch,
            run.Iid.ToString(),
            status,
            run.Status,
            queued,
            started,
            finished,
            null,
            run.WebUrl,
            branchUrl,
            mergeRequest,
            mergeRequest is null ? null : $"{web}/-/merge_requests/{mergeRequest}",
            run.Sha,
            run.Name,
            author,
            CanRetry: status is BuildStatus.Failed or BuildStatus.Cancelled,
            CanCancel: status is BuildStatus.Queued or BuildStatus.Running,
            Join(pipeline.Id, run.Id.ToString()),
            pipeline.Url,
            web,
            DefaultBranch: pipeline.DefaultBranch);
    }

    /// <summary>
    /// The branch a merge request pipeline ran for, and its page. Its ref is the merge request's,
    /// which filed every merge request of a project under one empty branch. It is the source branch,
    /// a fork's behind the fork's namespace, since a fork's main is not this project's. A merge
    /// request whose source could not be read is shown as its own ref.
    /// </summary>
    static (string Branch, string? Url) MergeRequestBranch(Pipeline pipeline, string number, GitLabGraphMergeRequest? request)
    {
        if (request?.SourceBranch is not { Length: > 0 } source ||
            request.SourceProject is not { FullPath: { } path } project)
        {
            return ($"merge-requests/{number}", null);
        }

        string? owner = null;
        var slash = path.LastIndexOf('/');
        if (!string.Equals(path, pipeline.RepoName, StringComparison.OrdinalIgnoreCase) &&
            slash > 0)
        {
            owner = path[..slash];
        }

        return (PullRequestBranches.Head(source, owner), $"{project.WebUrl ?? pipeline.RepoUrl}/-/tree/{source}");
    }

    /// <summary>
    /// The server's own root, under which it serves the projects as well as the API.
    /// </summary>
    public override Uri RepositoryRoot(Connection connection) =>
        base.BaseAddress(connection);

    /// <summary>
    /// What became of a failed branch of a project on this server. A merge request is asked for its
    /// state. Any other branch is asked whether it, or a tag of its name, is still there, and then
    /// whether the project is, since GitLab answers a project the token cannot see with the same 404
    /// as a branch that is gone. A fork's branch builds here only through its merge request, which
    /// its pipeline names, so one without is not asked about.
    /// </summary>
    public override async Task<BranchFate> FateOf(ProviderContext context, BranchQuestion question, Cancel cancel)
    {
        if (RepositoryPath(context, question.Repository) is not { } path)
        {
            return BranchFate.Unknown;
        }

        // The whole path as one segment, which the API takes in place of the numeric id.
        //language=uri
        var project = $"projects/{Encode(path)}";
        if (question.PullRequest is { } number)
        {
            var request = await GetOrNone(context, $"{project}/merge_requests/{Encode(number)}", GitLabContext.Default.GitLabMergeRequest, cancel);
            return request?.State switch
            {
                // Locked is a merge request in the middle of being merged.
                "opened" or "locked" => BranchFate.Open,
                "merged" => BranchFate.Merged,
                "closed" => BranchFate.Closed,
                _ => BranchFate.Unknown
            };
        }

        if (question.Branch.Contains(':'))
        {
            return BranchFate.Unknown;
        }

        var name = Encode(question.Branch);
        if (await GetOrNone(context, $"{project}/repository/branches/{name}", GitLabContext.Default.GitLabRef, cancel) is not null)
        {
            return BranchFate.Open;
        }

        if (await GetOrNone(context, $"{project}/repository/tags/{name}", GitLabContext.Default.GitLabRef, cancel) is not null)
        {
            return BranchFate.Tag;
        }

        if (await GetOrNone(context, project, GitLabContext.Default.GitLabProject, cancel) is null)
        {
            return BranchFate.Unknown;
        }

        return BranchFate.Deleted;
    }

    public override Task Retry(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Send(HttpMethod.Post, $"projects/{parts[0]}/pipelines/{parts[1]}/retry", null, cancel);
    }

    public override Task Cancel(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Send(HttpMethod.Post, $"projects/{parts[0]}/pipelines/{parts[1]}/cancel", null, cancel);
    }

    /// <summary>
    /// The traces of the pipeline's failed jobs, oldest first. Jobs allowed to fail are left out:
    /// they did not fail the pipeline, and their traces would bury the one that did.
    /// </summary>
    public override async Task<string> FetchLog(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var jobs = await context.Http.Get($"projects/{parts[0]}/pipelines/{parts[1]}/jobs?scope[]=failed&per_page=100", GitLabContext.Default.ListGitLabJob, cancel);
        var logs = new List<(string Name, string Log)>();
        foreach (var job in jobs.Where(_ => !_.AllowFailure).OrderBy(_ => _.Id))
        {
            var name = job.Stage is null ? job.Name : $"{job.Stage} / {job.Name}";
            logs.Add((name, await context.Http.GetLog($"projects/{parts[0]}/jobs/{job.Id}/trace", cancel)));
        }

        return Sections(logs);
    }

    /// <summary>
    /// The archives of the same failed jobs the log comes from. The job listing already carries
    /// each archive's name and size, so listing costs one request and no guesswork about sizes.
    /// <para>
    /// Only the archive is offered. A job's other artifact types, its junit report and its
    /// metadata, are reachable only by a path inside the archive, which the listing does not give,
    /// and the archive holds them anyway.
    /// </para>
    /// </summary>
    public override async Task<IReadOnlyList<BuildArtifact>> ListArtifacts(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var jobs = await context.Http.Get($"projects/{parts[0]}/pipelines/{parts[1]}/jobs?scope[]=failed&per_page=100", GitLabContext.Default.ListGitLabJob, cancel);
        var now = DateTimeOffset.UtcNow;
        return jobs
            .Where(_ => !_.AllowFailure &&
                        _.ArtifactsFile is { Filename.Length: > 0 })
            .OrderBy(_ => _.Id)
            .Select(_ => new BuildArtifact(
                _.Id.ToString(),
                // Named after the job, because every job calls its archive the same thing and a
                // list of four artifacts.zip says nothing about which stage broke.
                $"{_.Name}-{_.ArtifactsFile!.Filename}",
                _.ArtifactsFile.Size,
                _.ArtifactsExpireAt <= now ? "expired" : null))
            .ToList();
    }

    public override Task<long> DownloadArtifact(ProviderContext context, Build build, BuildArtifact artifact, Stream destination, long maxBytes, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Download($"projects/{parts[0]}/jobs/{artifact.Id}/artifacts", destination, maxBytes, cancel);
    }

    /// <summary>
    /// Reads the project listing discovery reads, not only the user. A token with only the
    /// read_user scope reads the user, so the test said it was signed in, and then the listing
    /// answered 403 and the saved connection sat in sign in required.
    /// </summary>
    public override async Task<ConnectionTest> Test(ProviderContext context, Cancel cancel)
    {
        var user = await context.Http.Get("user", GitLabContext.Default.GitLabUser, cancel);
        try
        {
            await context.Http.Get(Listing(context, readsPipelines), GitLabContext.Default.ListGitLabProject, cancel);
        }
        catch (AuthException exception) when (exception.Status == HttpStatusCode.Forbidden)
        {
            return new(false, $"Signed in as {user.Username}, but the token may not list projects. It needs the read_api scope to watch builds, or api to also retry and cancel them");
        }

        return new(true, $"Signed in as {user.Username}", await AccessOrUnknown(context, cancel));
    }

    /// <summary>
    /// The token's scopes: api may retry and cancel, read_api only watch. A personal, project or
    /// group access token reads its own from personal_access_tokens/self, which refuses an OAuth
    /// token, and a sign in's token reads them from oauth/token/info instead. A granular token holds
    /// its rights outside its scopes, so it is left unknown. Whether the user is an administrator is
    /// kept for discovery, which otherwise narrows by the user's role in each project. Admin Mode can
    /// still deny an administrator's token what the role would not, which then only offers what a
    /// refusal explains.
    /// </summary>
    public override async Task<BuildAccess> Access(ProviderContext context, Cancel cancel)
    {
        var user = await context.Http.Get("user", GitLabContext.Default.GitLabUser, cancel);
        context.Memory.Set(administrator, user.IsAdmin);
        if (context.Connection.Auth != AuthMethod.Token)
        {
            // Beside the API, not in it, so a server under a path keeps its path.
            var info = await context.Http.Get("../../oauth/token/info", GitLabContext.Default.GitLabTokenInfo, cancel);
            return ByScopes(info.Scope);
        }

        GitLabToken token;
        try
        {
            token = await context.Http.Get("personal_access_tokens/self", GitLabContext.Default.GitLabToken, cancel);
        }
        // An older GitLab has no such route.
        catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return BuildAccess.Unknown;
        }

        if (token.Granular)
        {
            return BuildAccess.Unknown;
        }

        return ByScopes(token.Scopes);
    }

    static BuildAccess ByScopes(List<string>? scopes)
    {
        if (scopes is null)
        {
            return BuildAccess.Unknown;
        }

        if (scopes.Contains("api"))
        {
            return BuildAccess.Change;
        }

        if (scopes.Contains("read_api"))
        {
            return BuildAccess.Watch;
        }

        return BuildAccess.Unknown;
    }
}
