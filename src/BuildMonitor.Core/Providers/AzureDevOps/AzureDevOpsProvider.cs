/// <summary>
/// https://learn.microsoft.com/en-us/rest/api/azure/devops/build/builds/list
/// </summary>
sealed class AzureDevOpsProvider : ProviderBase
{
    public override ProviderDescriptor Descriptor => ProviderDescriptors.AzureDevOps;

    const string apiVersion = "api-version=7.1";

    /// <summary>
    /// The organization is part of the path: https://dev.azure.com/{organization}/, or the
    /// collection of an on premises server.
    /// </summary>
    public override Uri BaseAddress(Connection connection) =>
        new(base.BaseAddress(connection), $"{Encode(connection.ScopeValue("organization"))}/");

    public override async Task<IReadOnlyList<Pipeline>> DiscoverPipelines(ProviderContext context, Cancel cancel)
    {
        // The poller discovers at once with another credential, ahead of the pull requests, so
        // the user is asked again for whoever that one is for. See Me.
        context.Memory.Remove(identityKey);
        // Excluded before the definitions are listed rather than after: a project costs a request
        // of its own, and an excluded one's definitions are only there to be thrown away.
        var projects = (await Projects(context, cancel))
            .Where(_ => !Filters.ExcludesRepo(context.Filters, _))
            .ToList();
        // Concurrently, as a project at a time kept a first poll waiting an estimated fifteen
        // seconds with fifty projects. The results keep the projects' order.
        var perProject = await Concurrently.Map(
            projects,
            async (project, token) =>
            {
                var definitions = await context.Http.Get(
                    $"{Encode(project)}/_apis/pipelines?{apiVersion}",
                    AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsPipeline,
                    token);
                var shared = definitions.Value
                    .GroupBy(_ => _.Name, StringComparer.OrdinalIgnoreCase)
                    .Where(_ => _.Count() > 1)
                    .Select(_ => _.Key)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                return definitions.Value
                    .Select(_ =>
                    {
                        var folder = FolderOf(_);
                        return new Pipeline(
                            $"{project}/{_.Id}",
                            folder is not null && shared.Contains(_.Name) ? $"{folder}\\{_.Name}" : _.Name,
                            project,
                            project,
                            _.Links?.Web?.Href ?? $"{context.Http.BaseAddress}{Encode(project)}/_build?definitionId={_.Id}",
                            Folder: folder);
                    })
                    .ToList();
            },
            cancel);
        return perProject.SelectMany(_ => _).ToList();
    }

    /// <summary>
    /// The folder a definition is filed in, without its slashes, or null for the root. Kept out of
    /// the name unless two definitions in a project share one: a folder is how a team files its
    /// pipelines, not what it calls them, and a name that always carried it read as a path the
    /// run's own page never shows.
    /// </summary>
    static string? FolderOf(AzureDevOpsPipeline definition)
    {
        var folder = definition.Folder?.Trim('\\');
        if (string.IsNullOrEmpty(folder))
        {
            return null;
        }

        return folder;
    }

    static async Task<List<string>> Projects(ProviderContext context, Cancel cancel)
    {
        var project = context.Scope("project");
        if (project.Length > 0)
        {
            return [project];
        }

        return await AllProjects(context, cancel);
    }

    const int projectsPerPage = 100;

    /// <summary>
    /// The most pages of projects read. One page was all discovery read, and an organization of a
    /// hundred and forty projects showed the first hundred and nothing of the rest. Past this the
    /// listing is cut, and says so in the log.
    /// </summary>
    const int maxProjectPages = 20;

    /// <summary>
    /// The organization's projects, every page of them up to <see cref="maxProjectPages"/>. The
    /// first page's address is the listing's own, as it was before there were others.
    /// </summary>
    static async Task<List<string>> AllProjects(ProviderContext context, Cancel cancel)
    {
        //language=uri
        const string listing = $"_apis/projects?{apiVersion}&$top=100";
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var page = 0; page < maxProjectPages; page++)
        {
            //language=uri
            var path = listing;
            if (page > 0)
            {
                path = $"{listing}&$skip={page * projectsPerPage}";
            }

            var projects = await context.Http.Get(path, AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsProject, cancel);
            // A project created between two requests moves the rest down a place, and lists the
            // last of a page again at the top of the next.
            names.AddRange(projects.Value.Select(_ => _.Name).Where(seen.Add));
            if (projects.Value.Count < projectsPerPage)
            {
                return names;
            }
        }

        Log.Warning("{Connection} lists more than {Count} Azure DevOps projects; only those are watched. Enter a project to watch one", context.Connection.Name, names.Count);
        return names;
    }

    public override async Task<IReadOnlyList<Build>> FetchBuilds(ProviderContext context, IReadOnlyList<Pipeline> pipelines, int perPipeline, Cancel cancel)
    {
        var builds = new List<Build>();
        foreach (var project in pipelines.GroupBy(_ => _.RepoName))
        {
            var byDefinition = project.ToDictionary(_ => long.Parse(_.Id[(_.Id.LastIndexOf('/') + 1)..]));
            // Per definition rather than a total: $top filled with the busiest definitions and hid
            // the quiet ones of a project with more than a few dozen.
            // No minTime for the history limit: under queueTimeDescending it filters on queue time,
            // so a build queued before the cutoff and still running would never be returned.
            // A project deleted since discovery answers with a 404, which would fail the whole
            // fetch; its definitions have no builds until the next discovery drops them.
            var response = await GetOrNone(
                context,
                $"{Encode(project.Key)}/_apis/build/builds?definitions={string.Join(',', byDefinition.Keys)}&maxBuildsPerDefinition={perPipeline}&queryOrder=queueTimeDescending&properties={TriggeredBy.Property}&{apiVersion}",
                AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsBuild,
                cancel);
            if (response is null)
            {
                continue;
            }

            var taken = new Dictionary<long, int>();
            var fetched = byDefinition.Keys.ToDictionary(_ => _, _ => new List<(AzureDevOpsBuild Raw, Build Build)>());
            foreach (var build in response.Value)
            {
                if (build.Definition is null ||
                    !byDefinition.TryGetValue(build.Definition.Id, out var pipeline))
                {
                    continue;
                }

                taken.TryGetValue(build.Definition.Id, out var soFar);
                if (soFar >= perPipeline)
                {
                    continue;
                }

                taken[build.Definition.Id] = soFar + 1;
                // Every build names the identity it was queued for, id and all, which is the only
                // place a name for that id is free. Another service handed the same id and no name,
                // as an Octopus release created by a pipeline is, reads it back from here.
                context.Identities.Add(build.RequestedFor?.Id, build.RequestedFor?.DisplayName);
                fetched[build.Definition.Id].Add((build, Convert(context, project.Key, pipeline, build)));
            }

            var repositories = ImmutableDictionary<string, string>.Empty;
            if (fetched.Any(_ => UnwitnessedRepository(context, byDefinition[_.Key], _.Value) is not null))
            {
                repositories = await RepositoryDefaults(context, project.Key, cancel);
            }

            // By default branch, so the definitions missing a build on the same one share a request.
            var missing = new Dictionary<string, List<long>>();
            var now = DateTimeOffset.UtcNow;
            foreach (var (id, runs) in fetched)
            {
                var pipeline = byDefinition[id];
                var defaultBranch = DefaultBranch(context, pipeline, runs, repositories);
                builds.AddRange(runs.Select(_ => _.Build with
                {
                    DefaultBranch = defaultBranch
                }));
                if (defaultBranch is null ||
                    runs.Any(_ => _.Build.Branch == defaultBranch) ||
                    DefaultRunMemory.KnownNone(context.Memory, pipeline.Id, defaultBranch, now))
                {
                    continue;
                }

                if (!missing.TryGetValue(defaultBranch, out var definitions))
                {
                    definitions = [];
                    missing[defaultBranch] = definitions;
                }

                definitions.Add(id);
            }

            foreach (var (branch, definitions) in missing)
            {
                builds.AddRange(await DefaultRuns(context, project.Key, byDefinition, definitions, branch, cancel));
            }
        }

        return builds;
    }

    /// <summary>
    /// The branch a definition's own builds are on. The window is the witness: the branch its pull
    /// request builds target, or its other builds ran on, remembered from the last window that had
    /// pull requests in it for the windows that have none.
    /// <para>
    /// A definition that has never had a pull request build, as one that only builds what is pushed
    /// to it, has no such witness. On an Azure Repos repository it takes that repository's own
    /// default branch instead, so its row is that branch's newest run, and a failure on a feature
    /// branch is a lane of its own rather than the pipeline failing. Only there, and only then: a
    /// GitHub-backed definition's repository names a default branch too, but keeps the name it had
    /// when the pipeline was made, and says master where the repository moved to main, and a
    /// repository's default branch is not always the one its pull requests target.
    /// </para>
    /// </summary>
    static string? DefaultBranch(ProviderContext context, Pipeline pipeline, List<(AzureDevOpsBuild Raw, Build Build)> runs, ImmutableDictionary<string, string> repositories)
    {
        var key = DefaultBranchKey(pipeline);
        context.Memory.TryGet<string>(key, out var remembered);
        var repository = UnwitnessedRepository(context, pipeline, runs) is { } id ? repositories.GetValueOrDefault(id) : null;
        var targets = Targets(runs);
        var built = runs
            .Where(_ => _.Build.PullRequestNumber is null)
            .Select(_ => _.Build.Branch)
            .OfType<string>()
            .ToHashSet();
        var chosen = DefaultBranches.Choose([remembered, repository], targets, built);
        if (targets.Count > 0 &&
            chosen is not null)
        {
            context.Memory.Set(key, chosen);
        }

        return chosen;
    }

    static string DefaultBranchKey(Pipeline pipeline) =>
        $"default-branch|{pipeline.Id}";

    /// <summary>
    /// The branches the window's pull request builds target, newest first.
    /// </summary>
    static List<string> Targets(List<(AzureDevOpsBuild Raw, Build Build)> runs) =>
        runs
            .Select(_ => _.Raw.Parameter("system.pullRequest.targetBranch"))
            .OfType<string>()
            .Select(HeadName)
            .ToList();

    /// <summary>
    /// The id of the Azure Repos repository a definition's newest run built, where nothing but that
    /// repository can say which branch is the definition's own: neither its window nor any window
    /// before it held a pull request build. Null for a definition with that witness, and for one
    /// building any other kind of repository.
    /// </summary>
    static string? UnwitnessedRepository(ProviderContext context, Pipeline pipeline, List<(AzureDevOpsBuild Raw, Build Build)> runs)
    {
        if (runs.Count == 0 ||
            runs[0].Raw.Repository is not {Id.Length: > 0} repository ||
            !string.Equals(repository.Type, "TfsGit", StringComparison.OrdinalIgnoreCase) ||
            Targets(runs).Count > 0 ||
            context.Memory.TryGet<string>(DefaultBranchKey(pipeline), out _))
        {
            return null;
        }

        return repository.Id;
    }

    /// <summary>
    /// How long a project's listing of its repositories stands before it is asked for again. A
    /// default branch hardly ever changes, but a repository made since is missing from the listing,
    /// and its definitions are headed by their newest run until the listing is asked for again.
    /// </summary>
    static TimeSpan repositoryRetry = TimeSpan.FromHours(1);

    /// <summary>
    /// The default branch of each Azure Repos repository of the project, by id, for the definitions
    /// that have nothing else to say which branch is their own. One listing of them, asked for at
    /// most once an hour: on every poll of every project, it would be paid for again to learn what
    /// hardly ever changes. A listing refused, as it is for a token without Code (Read), leaves the
    /// last listing, or none, standing for the hour rather than failing the fetch, and a definition
    /// missing from it is headed by its newest run on any branch. A repository of another project
    /// is not in the listing.
    /// </summary>
    static async Task<ImmutableDictionary<string, string>> RepositoryDefaults(ProviderContext context, string project, Cancel cancel)
    {
        var key = $"repository-default-branches|{project}";
        var now = DateTimeOffset.UtcNow;
        var branches = ImmutableDictionary<string, string>.Empty;
        if (context.Memory.TryGet<(DateTimeOffset Asked, ImmutableDictionary<string, string> Branches)>(key, out var known))
        {
            if (now - known.Asked < repositoryRetry)
            {
                return known.Branches;
            }

            branches = known.Branches;
        }

        try
        {
            var listed = await GetOrNone(
                context,
                $"{Encode(project)}/_apis/git/repositories?{apiVersion}",
                AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsRepository,
                cancel);
            var builder = ImmutableDictionary.CreateBuilder<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var repository in listed?.Value ?? [])
            {
                if (repository is {Id.Length: > 0, DefaultBranch.Length: > 0})
                {
                    builder[repository.Id] = HeadName(repository.DefaultBranch);
                }
            }

            branches = builder.ToImmutable();
        }
        catch (Exception exception) when (exception is AuthException or HttpRequestException)
        {
            // The last listing, if any, stands for another hour rather than being forgotten.
            Log.Warning(exception, "Listing the repositories of {Project} on {Connection} for their default branches failed; asking again in an hour", project, context.Connection.Name);
        }

        context.Memory.Set(key, (now, branches));
        return branches;
    }

    /// <summary>
    /// The newest build on the default branch of each definition the window left it out of: a
    /// burst of pull requests fills a definition's share. One request for the definitions sharing
    /// that branch, filtered on its ref, which leaves out the pull request builds targeting it. A
    /// definition with none since the history cutoff is not asked again for an hour.
    /// </summary>
    static async Task<List<Build>> DefaultRuns(ProviderContext context, string project, Dictionary<long, Pipeline> byDefinition, List<long> definitions, string branch, Cancel cancel)
    {
        var response = await context.Http.Get(
            $"{Encode(project)}/_apis/build/builds?definitions={string.Join(',', definitions)}&branchName={Encode($"refs/heads/{branch}")}&maxBuildsPerDefinition=1&queryOrder=queueTimeDescending&properties={TriggeredBy.Property}&{apiVersion}",
            AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsBuild,
            cancel);
        var now = DateTimeOffset.UtcNow;
        var found = new List<Build>();
        foreach (var id in definitions)
        {
            var pipeline = byDefinition[id];
            if (response.Value.FirstOrDefault(_ => _.Definition?.Id == id) is not { } raw)
            {
                DefaultRunMemory.None(context.Memory, pipeline.Id, branch, now);
                continue;
            }

            var build = Convert(context, project, pipeline, raw) with
            {
                DefaultBranch = branch
            };
            if (build.Branch != branch ||
                (context.Since is { } since && !HistoryCutoff.Keeps(build, since)))
            {
                DefaultRunMemory.None(context.Memory, pipeline.Id, branch, now);
                continue;
            }

            context.Identities.Add(raw.RequestedFor?.Id, raw.RequestedFor?.DisplayName);
            DefaultRunMemory.Found(context.Memory, pipeline.Id, branch);
            found.Add(build);
        }

        return found;
    }

    /// <summary>
    /// Per project, the builds queued since the newest one seen, with that queue time as the
    /// token. Azure DevOps sends no ETags, so every check is billed; asked this way an unchanged
    /// project answers empty for about 0.002 throughput units, where a fetch costs about 0.07. The
    /// first probe asks for the single newest build, to have a time to ask after.
    /// </summary>
    public override async Task<ImmutableDictionary<string, string>?> RecentActivity(ProviderContext context, ImmutableArray<PollGroup> groups, ImmutableDictionary<string, string> previous, Cancel cancel)
    {
        // Concurrently, as the cycle plans nothing until the probe is back, and a project at a time
        // held it for an estimated fifteen seconds with fifty projects. The same throughput units.
        var newest = await Concurrently.Map(
            groups,
            async (group, token) =>
            {
                var definitions = string.Join(',', group.Pipelines.Select(_ => _.Id[(_.Id.LastIndexOf('/') + 1)..]));
                var since = previous.GetValueOrDefault(group.Key);
                var filter = since is null ? "$top=1" : $"minTime={Encode(since)}&$top=50";
                var response = await context.Http.Get(
                    $"{Encode(group.Key)}/_apis/build/builds?definitions={definitions}&{filter}&queryOrder=queueTimeDescending&{apiVersion}",
                    AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsBuild,
                    token);
                DateTimeOffset? latest = since is null ? null : DateTimeOffset.Parse(since, CultureInfo.InvariantCulture);
                foreach (var build in response.Value)
                {
                    var queued = build.QueueTime;
                    if (latest is null ||
                        queued > latest)
                    {
                        latest = queued ?? latest;
                    }
                }

                return latest;
            },
            cancel);
        var tokens = ImmutableDictionary.CreateBuilder<string, string>();
        for (var index = 0; index < groups.Length; index++)
        {
            if (newest[index] is { } value)
            {
                tokens[groups[index].Key] = value.ToString("O", CultureInfo.InvariantCulture);
            }
        }

        return tokens.ToImmutable();
    }

    static Build Convert(ProviderContext context, string project, Pipeline pipeline, AzureDevOpsBuild build)
    {
        var status = build.Status switch
        {
            "inProgress" or "cancelling" => BuildStatus.Running,
            "notStarted" or "postponed" or "none" => BuildStatus.Queued,
            "completed" => build.Result switch
            {
                "succeeded" => BuildStatus.Succeeded,
                "partiallySucceeded" or "failed" => BuildStatus.Failed,
                "canceled" => BuildStatus.Cancelled,
                _ => BuildStatus.Unknown
            },
            _ => BuildStatus.Unknown
        };
        string? branch = null;
        string? pullRequest = null;
        // The branch its page is at, which a pull request from a fork has none of here.
        string? linked = null;
        var tag = false;
        if (build.SourceBranch is { } source)
        {
            if (source.StartsWith("refs/heads/", StringComparison.Ordinal))
            {
                branch = source["refs/heads/".Length..];
                linked = branch;
            }
            else if (source.StartsWith("refs/pull/", StringComparison.Ordinal))
            {
                pullRequest = source.Split('/')[2];
                linked = PullRequestSource(build);
                branch = linked ?? PullRequestBranches.Unnamed(pullRequest);
            }
            else if (source.StartsWith("refs/tags/", StringComparison.Ordinal))
            {
                // By its name, as a branch is and as every other service names a tag. Left as the
                // whole ref, FateOf asked for heads/refs/tags/v1.0 and tags/refs/tags/v1.0, found
                // neither, and a tag's failed build lost its row as a deleted branch's.
                branch = source["refs/tags/".Length..];
                linked = branch;
                tag = true;
            }
            else
            {
                branch = source;
                linked = branch;
            }
        }

        var (repositoryWeb, branchUrl, pullRequestUrl) = RepositoryLinks(context, project, build.Repository, linked, tag, pullRequest);
        return new(
            context.Connection.Id,
            pipeline.Id,
            pipeline.Name,
            build.Repository?.Name ?? project,
            branch,
            build.BuildNumber ?? build.Id.ToString(),
            status,
            build.Status == "completed" ? build.Result : build.Status,
            build.QueueTime,
            build.StartTime ?? build.QueueTime,
            build.FinishTime,
            null,
            build.Links?.Web?.Href ?? $"{context.Http.BaseAddress}{Encode(project)}/_build/results?buildId={build.Id}",
            branchUrl,
            pullRequest,
            pullRequestUrl,
            build.SourceVersion,
            build.TriggerInfo?.Message,
            Author(context, build),
            CanRetry: build.Status == "completed",
            CanCancel: build.Status is "inProgress" or "notStarted" or "postponed",
            Join(project, build.Id.ToString()),
            pipeline.Url,
            repositoryWeb,
            Project: project,
            Folder: pipeline.Folder);
    }

    /// <summary>
    /// The branch a pull request build came from. Its source branch is the pull request's merge
    /// ref, which gave every pull request of a definition one empty branch, so one key and one row
    /// between them. Null for a pull request from a fork: Azure DevOps names neither the fork nor its
    /// owner, and the fork's branch bare would read as one of this repository's, most often main.
    /// </summary>
    static string? PullRequestSource(AzureDevOpsBuild build)
    {
        var fork = build.Parameter("system.pullRequest.isFork") ?? build.TriggerInfo?.IsFork;
        if (string.Equals(fork, "True", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var source = build.Parameter("system.pullRequest.sourceBranch") ?? build.TriggerInfo?.SourceBranch;
        if (source is not {Length: > 0})
        {
            return null;
        }

        return HeadName(source);
    }

    /// <summary>
    /// A branch as the rows name it: GitHub sends the bare name, Azure Repos the ref.
    /// </summary>
    static string HeadName(string branch)
    {
        if (branch.StartsWith("refs/heads/", StringComparison.Ordinal))
        {
            return branch["refs/heads/".Length..];
        }

        return branch;
    }

    /// <summary>
    /// Who the row names: whoever <see cref="TriggeredBy"/> says the build is for, then whoever it
    /// was queued for.
    /// </summary>
    static string? Author(ProviderContext context, AzureDevOpsBuild build) =>
        TriggeredBy.Author(context, build.Property(TriggeredBy.Property), $"Build {build.Id}") ??
        build.RequestedFor?.DisplayName;

    /// <summary>
    /// The repository behind the build, and the branch and pull request pages on it. A pipeline may
    /// build a repository the server does not host, and only these two types give an address the
    /// build carries enough of to reach; for the rest the row's name is plain text rather than a
    /// link to the Azure DevOps project, which is not the repository. Azure Repos opens a tag as
    /// version GT and a branch as GB, and shows neither under the other's; GitHub's tree takes both.
    /// </summary>
    static (string? Repository, string? Branch, string? PullRequest) RepositoryLinks(ProviderContext context, string project, AzureDevOpsRepository? repository, string? branch, bool tag, string? pullRequest)
    {
        if (repository is null)
        {
            return (null, null, null);
        }

        if (string.Equals(repository.Type, "GitHub", StringComparison.OrdinalIgnoreCase))
        {
            var web = $"https://github.com/{repository.Id}";
            return (web, branch is null ? null : $"{web}/tree/{branch}", pullRequest is null ? null : $"{web}/pull/{pullRequest}");
        }

        if (string.Equals(repository.Type, "TfsGit", StringComparison.OrdinalIgnoreCase))
        {
            var web = $"{context.Http.BaseAddress}{Encode(project)}/_git/{Encode(repository.Name ?? "")}";
            var version = tag ? "GT" : "GB";
            return (web, branch is null ? null : $"{web}?version={version}{Encode(branch)}", pullRequest is null ? null : $"{web}/pullrequest/{pullRequest}");
        }

        return (null, null, null);
    }

    /// <summary>
    /// The organization's own address, or an on premises server's collection, under which Azure
    /// Repos serves its repositories as well as the API. A repository of another organization is
    /// not under it, and is not asked of this connection.
    /// </summary>
    public override Uri RepositoryRoot(Connection connection) =>
        BaseAddress(connection);

    /// <summary>
    /// What became of a failed branch of an Azure Repos repository in this organization. A pull
    /// request is asked for its status, completed being merged and abandoned closed. Any other branch
    /// is asked for the refs that start with its name, and then the tags, which Azure DevOps answers
    /// with none for a repository the token can see and a 404 for one it cannot, so none of either is
    /// a branch deleted. A pipeline's GitHub repository is not under this organization, and is asked
    /// of a GitHub connection instead.
    /// </summary>
    public override async Task<BranchFate> FateOf(ProviderContext context, BranchQuestion question, Cancel cancel)
    {
        if (RepositoryPath(context, question.Repository)?.Split('/') is not [var project, "_git", var name])
        {
            return BranchFate.Unknown;
        }

        var repository = $"{Encode(project)}/_apis/git/repositories/{Encode(name)}";
        if (question.PullRequest is { } number)
        {
            var pullRequest = await GetOrNone(context, $"{repository}/pullrequests/{Encode(number)}?{apiVersion}", AzureDevOpsContext.Default.AzureDevOpsPullRequest, cancel);
            return pullRequest?.Status switch
            {
                "active" => BranchFate.Open,
                "completed" => BranchFate.Merged,
                "abandoned" => BranchFate.Closed,
                _ => BranchFate.Unknown
            };
        }

        foreach (var (kind, fate) in ((string, BranchFate)[]) [("heads", BranchFate.Open), ("tags", BranchFate.Tag)])
        {
            var reference = $"{kind}/{question.Branch}";
            var refs = await GetOrNone(context, $"{repository}/refs?filter={EncodePath(reference)}&{apiVersion}", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsRef, cancel);
            if (refs is null)
            {
                return BranchFate.Unknown;
            }

            // The filter matches every ref that starts with it, so heads/fix lists heads/fix-2 too.
            if (refs.Value.Any(_ => _.Name == $"refs/{reference}"))
            {
                return fate;
            }
        }

        return BranchFate.Deleted;
    }

    /// <summary>
    /// As many as one search returns, which is what Azure DevOps hands back when none is asked
    /// for. More open pull requests than that waiting on one person is a queue no list fixes.
    /// </summary>
    const int pullRequestsPerSearch = 100;

    // The policy types https://learn.microsoft.com/en-us/rest/api/azure/devops/policy/types lists:
    // build validation and required statuses are checks, the two reviewer policies a review.
    static readonly HashSet<string> checkPolicies =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "0609b952-1397-4640-95ec-e00a01b2c241",
        "cbdc66da-9728-4af8-aada-9a5a32e4a226"
    ];

    static readonly HashSet<string> reviewPolicies =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "fa4e907d-c16b-4a4c-9dfa-4906e5d171dd",
        "fd2167ab-b0be-447a-8ec8-39368250530e"
    ];

    /// <summary>
    /// Where the threads last read for each pull request are remembered, by its id, which is one
    /// across the organization.
    /// </summary>
    const string activityKey = "pull-request-activity";

    /// <summary>
    /// The active pull requests the user opened, and those they are a reviewer of and have not yet
    /// voted on or declined, across the organization, or the one project a connection is scoped to.
    /// Azure DevOps keeps a reviewer on the pull request once they have voted, where GitHub takes
    /// the request away, so a vote is what ends one waiting on the user: listed until then, a pull
    /// request they approved a week ago would sit in the review section until it was merged.
    /// <para>
    /// The list says nothing of checks or of when anything last happened, so each pull request
    /// costs a request more for its policy evaluations, which are its build validations, required
    /// statuses and reviewer rules, and another for its threads, which hold its pushes and votes
    /// beside its comments, whenever <see cref="AzureDevOpsActivity.Holds"/> says those last read
    /// no longer stand. A review requested of a team the user is in is not asked for: the search
    /// matches only the reviewer named.
    /// </para>
    /// </summary>
    public override async Task<IReadOnlyList<PullRequest>> FetchPullRequests(ProviderContext context, Cancel cancel)
    {
        var me = await Me(context, cancel);
        var project = context.Scope("project");
        var root = "";
        if (project.Length > 0)
        {
            root = $"{Encode(project)}/";
        }

        var search = $"{root}_apis/git/pullrequests?searchCriteria.status=active&$top={pullRequestsPerSearch}&{apiVersion}";
        var reviewTask = context.Http.Get($"{search}&searchCriteria.reviewerId={Encode(me)}", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsPullRequest, cancel);
        var authoredTask = context.Http.Get($"{search}&searchCriteria.creatorId={Encode(me)}", AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsPullRequest, cancel);
        await Task.WhenAll(reviewTask, authoredTask);
        var authored = (await authoredTask).Value;
        var mine = authored.Select(_ => _.PullRequestId).ToHashSet();
        var found = new List<(AzureDevOpsPullRequest Raw, PullRequestRole Role)>();
        foreach (var pullRequest in (await reviewTask).Value)
        {
            if (!mine.Contains(pullRequest.PullRequestId) &&
                pullRequest.Reviewers.FirstOrDefault(_ => string.Equals(_.Id, me, StringComparison.OrdinalIgnoreCase)) is {Vote: 0, HasDeclined: false})
            {
                found.Add((pullRequest, PullRequestRole.Review));
            }
        }

        found.AddRange(authored.Select(_ => (_, PullRequestRole.Authored)));
        found.RemoveAll(_ => _.Raw.Repository is not {Id.Length: > 0, Name.Length: > 0, Project.Name.Length: > 0});
        context.Memory.TryGet<IReadOnlyDictionary<long, AzureDevOpsActivity>>(activityKey, out var known);
        var now = DateTimeOffset.UtcNow;
        var fetched = await Concurrently.Map(
            found,
            (_, token) => PullRequestOf(context, _.Raw, _.Role, known?.GetValueOrDefault(_.Raw.PullRequestId), now, token),
            cancel);
        // Replaced whole rather than added to, so a pull request no longer listed is forgotten.
        var remembered = new Dictionary<long, AzureDevOpsActivity>(fetched.Length);
        for (var index = 0; index < found.Count; index++)
        {
            remembered[found[index].Raw.PullRequestId] = fetched[index].Activity;
        }

        context.Memory.Set(activityKey, remembered);
        IReadOnlyList<PullRequest> own = [.. fetched.Select(_ => _.PullRequest)];
        var others = await OtherPullRequests.Of(context, _ => FetchOthers(context, _, now, cancel), now, cancel);
        return OtherPullRequests.Beside(own, others);
    }

    /// <summary>
    /// Others' active pull requests in the watched Azure Repos repositories: one listing of each
    /// project they are in, kept to the repositories watched, so a project of fifty repositories
    /// costs one request rather than fifty. A project with more active than the listing's
    /// <see cref="pullRequestsPerSearch"/> shows its newest.
    /// <para>
    /// Nothing more is asked of each, where the user's own cost two requests apiece: a busy
    /// project's hundred would cost two hundred more, every <see cref="OtherPullRequests.Interval"/>,
    /// out of the same quota as the builds. Their checks are the tray's own builds of their head
    /// commit instead, by <see cref="BranchChecks"/>, their review is the votes the listing
    /// carries without the policies, and their dates are from <see cref="Seen"/>. A repository on
    /// GitHub that a definition builds is not this connection's to list.
    /// </para>
    /// </summary>
    static async Task<IReadOnlyList<PullRequest>> FetchOthers(ProviderContext context, ImmutableArray<WatchedRepo> repos, DateTimeOffset now, Cancel cancel)
    {
        var root = context.Http.BaseAddress.ToString();
        var ours = repos
            .Where(_ => _.Project is {Length: > 0} &&
                        _.Url.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            .ToList();
        var watched = ours
            .Select(_ => _.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var projects = ours
            .Select(_ => _.Project!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        // A project deleted since its builds were listed answers with a 404, which leaves its
        // repositories with none rather than failing the rest.
        var listed = await Concurrently.Map(
            projects,
            (_, token) => GetOrNone(
                context,
                $"{Encode(_)}/_apis/git/pullrequests?searchCriteria.status=active&$top={pullRequestsPerSearch}&{apiVersion}",
                AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsPullRequest,
                token),
            cancel);
        context.Memory.TryGet<IReadOnlyDictionary<long, AzureDevOpsActivity>>(othersActivityKey, out var known);
        // Replaced whole rather than added to, so a pull request no longer listed is forgotten.
        var remembered = new Dictionary<long, AzureDevOpsActivity>();
        var pullRequests = new List<PullRequest>();
        foreach (var raw in listed.SelectMany(_ => _?.Value ?? []))
        {
            if (raw.Repository is not {Id.Length: > 0, Name.Length: > 0, Project.Name.Length: > 0} repository ||
                !watched.Contains(RepoUrl(context, repository)))
            {
                continue;
            }

            var seen = Seen(raw, known?.GetValueOrDefault(raw.PullRequestId), now);
            remembered[raw.PullRequestId] = seen;
            pullRequests.Add(Mapped(context, raw, PullRequestRole.Other, PullRequestChecks.None, ReviewOf(raw, []), seen.Updated, seen.Modified));
        }

        context.Memory.Set(othersActivityKey, remembered);
        return pullRequests;
    }

    /// <summary>
    /// Where <see cref="Seen"/> remembers what the listing last showed of each of others' pull
    /// requests, by its id.
    /// </summary>
    const string othersActivityKey = "other-pull-request-activity";

    /// <summary>
    /// The dates of another's pull request, which the listing does not carry and its threads, read
    /// for the user's own, are not read for. Its date was when it was opened, whatever happened
    /// since, so a deferral of one, which ends early once the pull request moves past where it was
    /// deferred, never did. Its head and its reviewers' votes are in the listing, so a change to
    /// either since the last listing dates it to when that listing saw it, within
    /// <see cref="OtherPullRequests.Interval"/> of the push or the vote: see <see cref="VotesOf"/>.
    /// First seen, it has only the date it was opened.
    /// </summary>
    static AzureDevOpsActivity Seen(AzureDevOpsPullRequest raw, AzureDevOpsActivity? known, DateTimeOffset now)
    {
        var change = VotesOf(raw);
        if (known is null)
        {
            return new(change, now, raw.CreationDate, raw.CreationDate);
        }

        if (string.Equals(known.Change, change, StringComparison.Ordinal))
        {
            return known;
        }

        return new(change, now, now, now);
    }

    /// <summary>
    /// Where <see cref="Me"/> remembers whoever the credential is for.
    /// </summary>
    const string identityKey = "pull-request-identity";

    /// <summary>
    /// The id of whoever the credential is for, which the searches name as reviewer and creator.
    /// Asked once and remembered until the pipelines are discovered again. A new credential is not a
    /// new poller: the one polling the connection keeps its memory, and remembered for as long as it
    /// polled, the id of the user signed out went on listing that user's pull requests under the
    /// one signed in. The poller discovers at once with another credential, ahead of the pull
    /// requests, so forgetting it there asks again for whoever the new one is for.
    /// </summary>
    static async Task<string> Me(ProviderContext context, Cancel cancel)
    {
        if (context.Memory.TryGet<string>(identityKey, out var known))
        {
            return known;
        }

        var data = await context.Http.Get("_apis/connectionData", AzureDevOpsContext.Default.AzureDevOpsConnectionData, cancel);
        if (data.AuthenticatedUser?.Id is not {Length: > 0} id)
        {
            throw new HttpRequestException("Azure DevOps did not say who the credential is for, so whose pull requests to list is unknown");
        }

        context.Memory.Set(identityKey, id);
        return id;
    }

    static async Task<(PullRequest PullRequest, AzureDevOpsActivity Activity)> PullRequestOf(ProviderContext context, AzureDevOpsPullRequest raw, PullRequestRole role, AzureDevOpsActivity? known, DateTimeOffset now, Cancel cancel)
    {
        var repository = raw.Repository!;
        var project = repository.Project!;
        var number = raw.PullRequestId.ToString(CultureInfo.InvariantCulture);
        var artifact = $"vstfs:///CodeReview/CodeReviewId/{project.Id}/{number}";
        // A 404 for either is a pull request gone since it was listed, or a project the token sees
        // the repositories of and not the policies: the row still shows, without checks.
        var evaluationsTask = GetOrNone(
            context,
            $"{Encode(project.Name)}/_apis/policy/evaluations?artifactId={Encode(artifact)}&api-version=7.1-preview.1",
            AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsPolicyEvaluation,
            cancel);
        var activityTask = Activity(
            context,
            raw,
            $"{Encode(project.Name)}/_apis/git/repositories/{Encode(repository.Id!)}/pullRequests/{number}/threads?{apiVersion}",
            known,
            now,
            cancel);
        await Task.WhenAll(evaluationsTask, activityTask);
        var evaluations = (await evaluationsTask)?.Value ?? [];
        var activity = await activityTask;
        var pullRequest = Mapped(context, raw, role, ChecksOf(evaluations), ReviewOf(raw, evaluations), activity.Updated, activity.Modified);
        return (pullRequest, activity);
    }

    /// <summary>
    /// The repository's page, as a build of it names it in <see cref="RepositoryLinks"/>, so
    /// others' pull requests are kept to the repositories whose builds are watched by comparing the
    /// two.
    /// </summary>
    static string RepoUrl(ProviderContext context, AzureDevOpsRepository repository) =>
        $"{context.Http.BaseAddress}{Encode(repository.Project!.Name)}/_git/{Encode(repository.Name!)}";

    static PullRequest Mapped(ProviderContext context, AzureDevOpsPullRequest raw, PullRequestRole role, PullRequestChecks checks, PullRequestReview review, DateTimeOffset updated, DateTimeOffset modified)
    {
        var repository = raw.Repository!;
        var project = repository.Project!;
        var number = raw.PullRequestId.ToString(CultureInfo.InvariantCulture);
        var repoUrl = RepoUrl(context, repository);
        context.Identities.Add(raw.CreatedBy?.Id, raw.CreatedBy?.DisplayName);
        return new(
            context.Connection.Id,
            role,
            $"{project.Name}/{repository.Name}",
            repoUrl,
            number,
            raw.Title ?? "",
            $"{repoUrl}/pullrequest/{number}",
            raw.CreatedBy?.DisplayName,
            raw.IsDraft,
            checks,
            review,
            raw.MergeStatus == "conflicts",
            HeadName(raw.SourceRefName ?? ""),
            ForkOf(raw, repository),
            HeadName(raw.TargetRefName ?? ""),
            raw.CreationDate,
            updated,
            modified,
            // The policies are all Azure DevOps reports on: a team that builds every push rather
            // than through a build validation has its runs counted from the tray's own builds.
            raw.LastMergeSourceCommit?.CommitId);
    }

    /// <summary>
    /// The pull request's dates from <paramref name="known"/> while that still holds, and from its
    /// threads, read again, once it does not.
    /// </summary>
    static async Task<AzureDevOpsActivity> Activity(ProviderContext context, AzureDevOpsPullRequest raw, [Uri] string threadsPath, AzureDevOpsActivity? known, DateTimeOffset now, Cancel cancel)
    {
        var change = ChangeOf(raw);
        if (known is not null &&
            known.Holds(change, now))
        {
            return known;
        }

        var threads = (await GetOrNone(context, threadsPath, AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsThread, cancel))?.Value ?? [];
        var (updated, modified) = ActivityOf(raw.CreationDate, threads);
        return new(change, now, updated, modified);
    }

    /// <summary>
    /// What the list shows of a pull request that a thread is written for: the head of its branch,
    /// which a push moves, and who reviews it and how each voted. A change to either is a thread
    /// the dates last read do not count, so they are read again.
    /// </summary>
    static string ChangeOf(AzureDevOpsPullRequest raw) =>
        Signature(raw, raw.Reviewers);

    /// <summary>
    /// What the list shows of another's pull request that dates it: the head of its branch and the
    /// votes cast on it. A reviewer added who has not voted is left out, as the user's own pull
    /// requests' dates leave out the thread Azure DevOps writes for one: nothing was done to the
    /// pull request.
    /// </summary>
    static string VotesOf(AzureDevOpsPullRequest raw) =>
        Signature(raw, raw.Reviewers.Where(_ => _.Vote != 0 || _.HasDeclined));

    static string Signature(AzureDevOpsPullRequest raw, IEnumerable<AzureDevOpsReviewer> reviewers)
    {
        var builder = new StringBuilder(raw.LastMergeSourceCommit?.CommitId);
        foreach (var reviewer in reviewers.OrderBy(_ => _.Id, StringComparer.OrdinalIgnoreCase))
        {
            builder.Append(CultureInfo.InvariantCulture, $"|{reviewer.Id}:{reviewer.Vote}");
            if (reviewer.HasDeclined)
            {
                builder.Append(":declined");
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// How the build validations and required statuses stand together: any failed is failing, then
    /// any still to finish is pending. One queued and never run, as a build validation that waits
    /// to be queued by hand or has expired since a push, counts as still to finish, since the pull
    /// request cannot complete until it does.
    /// </summary>
    static PullRequestChecks ChecksOf(List<AzureDevOpsPolicyEvaluation> evaluations)
    {
        var statuses = evaluations
            .Where(_ => _.Configuration?.Type?.Id is { } type && checkPolicies.Contains(type))
            .Select(_ => _.Status)
            .ToList();
        if (statuses.Any(_ => _ is "rejected" or "broken"))
        {
            return PullRequestChecks.Failing;
        }

        if (statuses.Any(_ => _ is "queued" or "running"))
        {
            return PullRequestChecks.Pending;
        }

        if (statuses.Contains("approved"))
        {
            return PullRequestChecks.Passing;
        }

        return PullRequestChecks.None;
    }

    /// <summary>
    /// Where the review stands. A vote of waiting for the author is as much sent back as a
    /// rejection: either way the next move is the author's. Then a reviewer policy not yet met, or
    /// a required reviewer who has not approved, is a review still required. Without a policy and
    /// with nobody required, as GitHub says nothing of a repository that requires no review, an
    /// approval is approved and anything else is nothing to say.
    /// </summary>
    static PullRequestReview ReviewOf(AzureDevOpsPullRequest raw, List<AzureDevOpsPolicyEvaluation> evaluations)
    {
        var reviewers = raw.Reviewers.Where(_ => !_.HasDeclined).ToList();
        if (reviewers.Any(_ => _.Vote < 0))
        {
            return PullRequestReview.ChangesRequested;
        }

        var policies = evaluations
            .Where(_ => _.Configuration?.Type?.Id is { } type && reviewPolicies.Contains(type))
            .Select(_ => _.Status)
            .ToList();
        if (policies.Any(_ => _ is "queued" or "running" or "rejected") ||
            reviewers.Any(_ => _ is {IsRequired: true, Vote: <= 0}))
        {
            return PullRequestReview.Required;
        }

        if (policies.Contains("approved") ||
            reviewers.Any(_ => _.Vote > 0))
        {
            return PullRequestReview.Approved;
        }

        return PullRequestReview.None;
    }

    /// <summary>
    /// When anything last happened to it, and when it last got a push, a comment or a vote: the
    /// threads hold all three, beside the entries Azure DevOps writes for a reviewer added or a
    /// policy rerun, which move only the first, as a label moves GitHub's updatedAt. Neither is
    /// before it was opened.
    /// </summary>
    static (DateTimeOffset Updated, DateTimeOffset Modified) ActivityOf(DateTimeOffset created, List<AzureDevOpsThread> threads)
    {
        var updated = created;
        var modified = created;
        foreach (var thread in threads)
        {
            if ((thread.LastUpdatedDate ?? thread.PublishedDate) is not { } date)
            {
                continue;
            }

            if (date > updated)
            {
                updated = date;
            }

            if (date > modified &&
                Modifies(thread))
            {
                modified = date;
            }
        }

        return (updated, modified);
    }

    static bool Modifies(AzureDevOpsThread thread) =>
        thread.Comments.Any(_ => _.CommentType == "text") ||
        thread.Property("CodeReviewThreadType") is "RefUpdate" or "VoteUpdate";

    /// <summary>
    /// The pull request's threads, all of them in one answer, less what is not a person's: Azure
    /// DevOps writes a thread itself for each push, vote and change of reviewers, whose comments say
    /// they are the system's, and keeps a deleted comment without its text. Told by being the
    /// system's rather than by being text, since what a bot posts without saying which it is comes
    /// back as unknown.
    /// </summary>
    public override async Task<PullRequestComments> FetchComments(ProviderContext context, PullRequest pullRequest, Cancel cancel)
    {
        if (RepositoryPath(context, pullRequest.RepoUrl)?.Split('/') is not [var project, "_git", var name])
        {
            throw new InvalidOperationException($"{pullRequest.RepoUrl} is not a repository of {context.Connection.Name}");
        }

        //language=uri
        var path = $"{Encode(project)}/_apis/git/repositories/{Encode(name)}/pullRequests/{Encode(pullRequest.Number)}/threads?{apiVersion}";
        var discussions = await context.Http.Get(path, PullRequestCommentsContext.Default.AzureDevOpsListAzureDevOpsDiscussion, cancel);
        var threads = new List<PullRequestThread>();
        foreach (var discussion in discussions.Value)
        {
            if (discussion.IsDeleted)
            {
                continue;
            }

            List<PullRequestComment> comments =
            [
                .. discussion.Comments
                    .Where(_ => !_.IsDeleted &&
                                _.CommentType != "system" &&
                                !string.IsNullOrWhiteSpace(_.Content))
                    .Select(_ => new PullRequestComment(_.Author?.DisplayName, _.PublishedDate, _.Content!))
            ];
            if (comments.Count == 0)
            {
                continue;
            }

            var place = discussion.ThreadContext;
            threads.Add(
                new(
                    comments,
                    place?.FilePath?.TrimStart('/'),
                    (place?.RightFileStart ?? place?.LeftFileStart)?.Line,
                    OnBase: place is {RightFileStart: null, LeftFileStart: not null},
                    Resolved: ResolvedOf(discussion.Status)));
        }

        return new(threads);
    }

    /// <summary>
    /// Whether a thread's status leaves nothing to do, however it was settled. Null for unknown,
    /// which is no answer, so the thread is shown rather than taken for done.
    /// </summary>
    static bool? ResolvedOf(string? status) =>
        status switch
        {
            "active" or "pending" => false,
            "fixed" or "wontFix" or "closed" or "byDesign" => true,
            _ => null
        };

    /// <summary>
    /// The fork the branch is in, as project/name, or null for a branch of the repository itself.
    /// </summary>
    static string? ForkOf(AzureDevOpsPullRequest raw, AzureDevOpsRepository repository)
    {
        if (raw.ForkSource?.Repository is not {Name.Length: > 0} fork ||
            string.Equals(fork.Id, repository.Id, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var project = fork.Project?.Name;
        if (string.IsNullOrEmpty(project))
        {
            project = repository.Project!.Name;
        }

        return $"{project}/{fork.Name}";
    }

    public override Task Retry(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Send(HttpMethod.Patch, $"{Encode(parts[0])}/_apis/build/builds/{parts[1]}?retry=true&{apiVersion}", HttpJson.Json("{}"), cancel);
    }

    public override Task Cancel(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Send(HttpMethod.Patch, $"{Encode(parts[0])}/_apis/build/builds/{parts[1]}?{apiVersion}", HttpJson.Json("""{"status":"cancelling"}"""), cancel);
    }

    /// <summary>
    /// Moves the queued build to the front of the queue, which is what the run's own page calls
    /// Run next. Azure DevOps documents no call of its own for it, only the position as a field of
    /// the build that Update Build will take, so this writes the position the button is seen to
    /// leave behind rather than a verb.
    /// </summary>
    public override Task RunNext(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Send(HttpMethod.Patch, $"{Encode(parts[0])}/_apis/build/builds/{parts[1]}?{apiVersion}", HttpJson.Json("""{"queuePosition":1}"""), cancel);
    }

    /// <summary>
    /// The logs of the failed tasks, each under its job, from the build's timeline. A job that failed
    /// with no task failing, as one whose agent was lost does, gives its own log instead. Asked for
    /// as plain text: accepting JSON, a log comes back as an array of its lines, or not at all.
    /// <para>
    /// A build that partially succeeded, which shows as failed, failed no task: the tasks that
    /// failed were allowed to, and the timeline marks them as succeeded with issues. Read for failed
    /// ones alone, its log was empty, so where nothing failed those are read instead.
    /// </para>
    /// </summary>
    public override async Task<string> FetchLog(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var builds = $"{Encode(parts[0])}/_apis/build/builds/{parts[1]}";
        var timeline = await context.Http.Get($"{builds}/timeline?{apiVersion}", AzureDevOpsContext.Default.AzureDevOpsTimeline, cancel);
        var byId = timeline.Records.ToDictionary(_ => _.Id);
        var failed = timeline.Records.Where(_ => _ is {Result: "failed", Log: not null}).ToList();
        if (failed.Count == 0)
        {
            failed = timeline.Records.Where(_ => _ is {Result: "succeededWithIssues", Log: not null}).ToList();
        }

        var tasks = failed.Where(_ => _.Type == "Task").ToList();
        var chosen = tasks.Count > 0 ? tasks : failed.Where(_ => _.Type == "Job").ToList();
        var logs = new List<(string Name, string Log)>();
        // Log ids are handed out as the logs are written, so this is the order the build ran in.
        foreach (var record in chosen.OrderBy(_ => _.Log!.Id))
        {
            var name = record is
                       {
                           Type: "Task",
                           ParentId: { } parent
                       } &&
                       byId.TryGetValue(parent, out var job)
                ? $"{job.Name} / {record.Name}"
                : record.Name ?? "";
            logs.Add((name, await context.Http.GetLog($"{builds}/logs/{record.Log!.Id}?{apiVersion}", cancel, "text/plain")));
        }

        return Sections(logs);
    }

    /// <summary>
    /// The build's published artifacts, each fetched as a zip whatever kind it is.
    /// <para>
    /// The size comes from a property the documented schema does not mention, so an artifact whose
    /// resource does not carry it is listed with no size and held to the per file cap instead.
    /// </para>
    /// </summary>
    public override async Task<IReadOnlyList<BuildArtifact>> ListArtifacts(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var listed = await context.Http.Get(
            $"{Encode(parts[0])}/_apis/build/builds/{parts[1]}/artifacts?{apiVersion}",
            AzureDevOpsContext.Default.AzureDevOpsListAzureDevOpsArtifact,
            cancel);
        return listed.Value
            // The name is what the download is asked for by, so it is the id as well as the label.
            .Select(_ => new BuildArtifact(_.Name, $"{_.Name}.zip", _.Bytes()))
            .ToList();
    }

    /// <summary>
    /// Through the connection's own address with <c>$format=zip</c> rather than the resource's
    /// downloadUrl, so that one shape of URL covers a container artifact and a pipeline artifact
    /// alike.
    /// <para>
    /// It does not avoid the artifacts host: Azure DevOps answers this with a redirect to the same
    /// place the downloadUrl names, and that host wants the personal access token too. Nothing here
    /// makes that work, <see cref="RedirectingHandler"/> does, and without it every download landed
    /// anonymous and was answered with a sign in page.
    /// </para>
    /// </summary>
    public override Task<long> DownloadArtifact(ProviderContext context, Build build, BuildArtifact artifact, Stream destination, long maxBytes, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Download(
            $"{Encode(parts[0])}/_apis/build/builds/{parts[1]}/artifacts?artifactName={Encode(artifact.Id)}&$format=zip&{apiVersion}",
            destination,
            maxBytes,
            cancel);
    }

    public override async Task<ConnectionTest> Test(ProviderContext context, Cancel cancel)
    {
        var projects = await AllProjects(context, cancel);
        return new(true, $"{projects.Count} projects");
    }
}
