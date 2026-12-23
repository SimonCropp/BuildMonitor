/// <summary>
/// https://octopus.com/docs/api
/// <para>
/// A row is a deployment: the project is the pipeline, the environment stands in for the
/// branch, and the release version for the run number.
/// </para>
/// </summary>
sealed class OctopusProvider : ProviderBase
{
    public override ProviderDescriptor Descriptor => ProviderDescriptors.Octopus;

    // The project limit a dashboard reported, and the space's environments, both kept until the
    // projects are listed again.
    const string dashboardLimit = "octopus.dashboard-limit";
    const string environmentNames = "octopus.environments";

    // The grants of TaskCancel in the connection's space, as the last check found them.
    const string taskCancel = "octopus.task-cancel";

    // The user id each release's notes name, by release id, for as long as the tray runs.
    const string releaseTriggers = "octopus.release-triggers";

    /// <summary>
    /// The key a release's notes name whoever it was created for under. Octopus knows nothing of
    /// the id: a pipeline that creates the release writes it, and it belongs to the service that
    /// pipeline ran on, so only <see cref="IdentityNames"/> can turn it into a name.
    /// </summary>
    const string requestedForId = "AzureDevOpsRequestedForId";

    public override Uri BaseAddress(Connection connection) =>
        new(base.BaseAddress(connection), "api/");

    public override async Task<IReadOnlyList<Pipeline>> DiscoverPipelines(ProviderContext context, Cancel cancel)
    {
        // A listing may have found projects a limited dashboard now has room for, or a space with
        // environments added since.
        context.Memory.Remove(dashboardLimit);
        context.Memory.Remove(environmentNames);
        var space = await Space(context, cancel);
        var server = context.Http.BaseAddress.GetLeftPart(UriPartial.Authority);
        var projects = await All(context, $"{space.Id}/projects?take={pageSize}", OctopusContext.Default.OctopusPageOctopusProject, _ => _.Id, "projects", cancel);
        var groups = await ProjectGroups(context, space.Id, cancel);
        // The project stands in for the repository. The space did before, and grouped every finished
        // deployment in it under the space's name.
        return projects
            .Select(_ => new Pipeline(
                _.Id,
                _.Name,
                _.Name,
                space.Id,
                $"{server}{_.Links?.Web ?? ""}",
                ProjectGroup: Named(groups, _.ProjectGroupId)))
            .ToList();
    }

    const int pageSize = 100;

    /// <summary>
    /// The most pages of a listing read. One page was all discovery read, and a space of a hundred
    /// and forty projects showed the first hundred and nothing of the rest. Past this a listing is
    /// cut, and says so in the log.
    /// </summary>
    const int maxPages = 20;

    /// <summary>
    /// Every page of a listing whose address asks for <see cref="pageSize"/>, up to
    /// <see cref="maxPages"/>. The first page's address is the listing's own, as it was before there
    /// were others. An item is kept once: one created between two requests moves the rest down a
    /// place, and lists the last of a page again at the top of the next.
    /// </summary>
    static async Task<List<T>> All<T>(ProviderContext context, string listing, JsonTypeInfo<OctopusPage<T>> info, Func<T, string> id, string what, Cancel cancel)
    {
        var all = new List<T>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var read = 0;
        for (var page = 0; page < maxPages; page++)
        {
            var path = listing;
            if (read > 0)
            {
                path = $"{listing}&skip={read}";
            }

            var found = await context.Http.Get(path, info, cancel);
            all.AddRange(found.Items.Where(_ => seen.Add(id(_))));
            read += found.Items.Count;
            if (Last(found, read, pageSize))
            {
                return all;
            }
        }

        Log.Warning("{Connection} lists more than {Count} Octopus {What}; only those are read", context.Connection.Name, all.Count, what);
        return all;
    }

    /// <summary>
    /// Whether a page asked for <paramref name="take"/> was the listing's last, once
    /// <paramref name="read"/> items have come back in all: by the total, where the server sends one,
    /// and otherwise by a page that came back short.
    /// </summary>
    static bool Last<T>(OctopusPage<T> page, int read, int take)
    {
        if (page.Items.Count == 0)
        {
            return true;
        }

        if (page.TotalResults is { } total)
        {
            return read >= total;
        }

        return page.Items.Count < take;
    }

    /// <summary>
    /// The space's project group names by id, which the rows group passing deployments by. Read
    /// with the projects rather than every poll: a project moves between groups about as often as
    /// it is created.
    /// <para>
    /// A server that will not list them is not a discovery failure. The names are what the rows
    /// would have read better as, and a key without ProjectGroupView would otherwise lose every
    /// pipeline over a grouping.
    /// </para>
    /// </summary>
    static async Task<IReadOnlyDictionary<string, string>> ProjectGroups(ProviderContext context, string spaceId, Cancel cancel)
    {
        try
        {
            var groups = await All(context, $"{spaceId}/projectgroups?take={pageSize}", OctopusContext.Default.OctopusPageOctopusProjectGroup, _ => _.Id, "project groups", cancel);
            return groups.ToDictionary(_ => _.Id, _ => _.Name);
        }
        catch (HttpRequestException exception)
        {
            Log.Warning(exception, "Listing the Octopus project groups of {Connection} failed; its deployments group by project", context.Connection.Name);
            return new Dictionary<string, string>();
        }
    }

    /// <summary>
    /// The group's name, or null for a project in none and for one whose group the listing did not
    /// name: an id on a row would group by something nobody recognises.
    /// </summary>
    static string? Named(IReadOnlyDictionary<string, string> groups, string? groupId)
    {
        if (groupId is null ||
            !groups.TryGetValue(groupId, out var name))
        {
            return null;
        }

        return name;
    }

    static async Task<OctopusSpace> Space(ProviderContext context, Cancel cancel)
    {
        var spaces = await All(context, $"spaces?take={pageSize}", OctopusContext.Default.OctopusPageOctopusSpace, _ => _.Id, "spaces", cancel);
        var wanted = context.Scope("space");
        var space = wanted.Length == 0
            ? spaces.FirstOrDefault(_ => _.IsDefault) ?? spaces.FirstOrDefault()
            : spaces.FirstOrDefault(_ => string.Equals(_.Name, wanted, StringComparison.OrdinalIgnoreCase) || _.Id == wanted);
        return space ?? throw new InvalidOperationException(wanted.Length == 0 ? "No spaces" : $"No space named {wanted}");
    }

    /// <summary>
    /// One dashboard request returns the current and previous deployment of every project to every
    /// environment, where the separate listings took three requests, plus one for the deployments
    /// whose tasks fell outside the tasks page. A large server can limit the projects its dashboard
    /// returns; then the separate listings are used, so no project goes missing, and the limit is
    /// remembered until the projects are listed again, as the dashboard was otherwise downloaded
    /// every poll only to be thrown away.
    /// </summary>
    public override async Task<IReadOnlyList<Build>> FetchBuilds(ProviderContext context, IReadOnlyList<Pipeline> pipelines, int perPipeline, Cancel cancel)
    {
        if (pipelines.Count == 0 ||
            pipelines[0].Group is not { } spaceId)
        {
            return [];
        }

        if (context.Memory.TryGet<int>(dashboardLimit, out var known) &&
            known < pipelines.Count)
        {
            return await Separately(context, spaceId, pipelines, perPipeline, cancel);
        }

        var projects = string.Join(',', pipelines.Select(_ => _.Id));
        // A project deleted since discovery can make the dashboard answer with a 404, which would
        // fail the whole fetch. The space's deployments name only projects that are still there,
        // so the rest keep their builds and the deleted one has none until the next discovery.
        var dashboard = await GetOrNone(context, $"{spaceId}/dashboard/dynamic?projects={projects}&includePrevious=true", OctopusContext.Default.OctopusDashboard, cancel);
        if (dashboard is null)
        {
            return await Separately(context, spaceId, pipelines, perPipeline, cancel);
        }

        if (dashboard.ProjectLimit is { } limit &&
            limit < pipelines.Count)
        {
            context.Memory.Set(dashboardLimit, limit);
            return await Separately(context, spaceId, pipelines, perPipeline, cancel);
        }

        var web = new Uri(context.Http.BaseAddress, "..").ToString();
        var byProject = pipelines.ToDictionary(_ => _.Id);
        var environments = dashboard.Environments.ToDictionary(_ => _.Id, _ => _.Name);
        var grants = CancelGrants(context, spaceId);
        var builds = new List<Build>();
        var taken = new Dictionary<string, int>();
        var shown = new List<(Pipeline Pipeline, OctopusDashboardItem Item)>();
        foreach (var item in dashboard.Items.OrderByDescending(_ => _.QueueTime))
        {
            if (!byProject.TryGetValue(item.ProjectId, out var pipeline))
            {
                continue;
            }

            taken.TryGetValue(item.ProjectId, out var soFar);
            if (soFar >= perPipeline)
            {
                continue;
            }

            taken[item.ProjectId] = soFar + 1;
            shown.Add((pipeline, item));
        }

        // Once the rows are settled, so the releases behind them are read together rather than one
        // at a time down the loop.
        var triggers = await Triggers(context, spaceId, shown.Select(_ => _.Item.ReleaseId), cancel);
        foreach (var (pipeline, item) in shown)
        {
            environments.TryGetValue(item.EnvironmentId, out var environment);
            var estimate = item.State == "Executing"
                ? await Progress(context, $"{spaceId}/tasks/{item.TaskId}/details?verbose=false&tail=1", cancel)
                : null;
            var status = Status(item.State);
            builds.Add(new(
                context.Connection.Id,
                pipeline.Id,
                pipeline.Name,
                pipeline.RepoName,
                environment,
                item.ReleaseVersion ?? "",
                status,
                item.State?.ToLowerInvariant(),
                item.QueueTime,
                item.StartTime ?? item.QueueTime,
                item.CompletedTime,
                estimate,
                $"{web}app#/{spaceId}/deployments/{item.DeploymentId}",
                null,
                null,
                null,
                null,
                $"Deploy {pipeline.Name} release {item.ReleaseVersion} to {environment}",
                Author(context, triggers, item.ReleaseId),
                CanRetry: false,
                CanCancel: status is BuildStatus.Running or BuildStatus.Queued &&
                           MayCancel(grants, item.ProjectId, item.EnvironmentId),
                Join(item.TaskId, $"{spaceId}/tasks/rerun/{item.TaskId}", $"{spaceId}/tasks/{item.TaskId}/cancel", $"{spaceId}/tasks/{item.TaskId}/raw", spaceId),
                pipeline.Url,
                ProjectGroup: pipeline.ProjectGroup));
        }

        return builds;
    }

    static async Task<IReadOnlyList<Build>> Separately(ProviderContext context, string spaceId, IReadOnlyList<Pipeline> pipelines, int perPipeline, Cancel cancel)
    {
        var server = context.Http.BaseAddress.GetLeftPart(UriPartial.Authority);
        var environments = await Environments(context, spaceId, cancel);
        var grants = CancelGrants(context, spaceId);
        var take = Math.Min(pageSize, perPipeline * pipelines.Count);
        var chosen = await Deployments(context, spaceId, pipelines, perPipeline, take, cancel);
        var tasks = await context.Http.Get($"{spaceId}/tasks?take={take}&name=Deploy", OctopusContext.Default.OctopusPageOctopusTask, cancel);
        var byTask = tasks.Items.ToDictionary(_ => _.Id);

        // Together, where each was a request of its own, and from the space: a route without it
        // reads the default space only. Fifty ids at a time, which keeps the address short however
        // many pages of deployments were read.
        var missing = chosen
            .Select(_ => _.Deployment.TaskId)
            .Where(_ => !byTask.ContainsKey(_))
            .Distinct()
            .ToList();
        foreach (var ids in missing.Chunk(taskIdsPerRequest))
        {
            var fetched = await context.Http.Get($"{spaceId}/tasks?ids={string.Join(',', ids)}&take={ids.Length}", OctopusContext.Default.OctopusPageOctopusTask, cancel);
            foreach (var task in fetched.Items)
            {
                byTask[task.Id] = task;
            }
        }

        var triggers = await Triggers(context, spaceId, chosen.Select(_ => _.Deployment.ReleaseId), cancel);
        var builds = new List<Build>();
        foreach (var (pipeline, deployment) in chosen)
        {
            // A task the server no longer has leaves nothing to show for its deployment.
            if (!byTask.TryGetValue(deployment.TaskId, out var task))
            {
                continue;
            }

            var estimate = task.State == "Executing" && task.Links?.Details is { } details
                ? await Progress(context, Link(details, "verbose=false&tail=1"), cancel)
                : null;
            environments.TryGetValue(deployment.EnvironmentId, out var environment);
            var mayCancel = MayCancel(grants, deployment.ProjectId, deployment.EnvironmentId);
            builds.Add(Convert(context.Connection.Id, server, spaceId, pipeline, deployment, task, environment, estimate, mayCancel, Author(context, triggers, deployment.ReleaseId)));
        }

        return builds;
    }

    const int taskIdsPerRequest = 50;

    /// <summary>
    /// The most pages of the space's deployments read for one fetch, past the first.
    /// </summary>
    const int maxDeploymentPages = 10;

    /// <summary>
    /// Up to <paramref name="perPipeline"/> of each project's newest deployments, from the space's
    /// listing, newest first. One page of at most a hundred was all that was read, shared by every
    /// project, so a space of fifty projects asked for five each got the hundred newest deployments,
    /// which a project deploying to many environments could fill on its own, and the rest showed
    /// nothing. Pages are read until every project has its share, the listing runs out, a page
    /// reaches back past the history cutoff, or <see cref="maxDeploymentPages"/> more have been read.
    /// The first page's address is the one it always was, and the rest ask for a whole page each.
    /// </summary>
    static async Task<List<(Pipeline Pipeline, OctopusDeployment Deployment)>> Deployments(ProviderContext context, string spaceId, IReadOnlyList<Pipeline> pipelines, int perPipeline, int take, Cancel cancel)
    {
        var byProject = pipelines.ToDictionary(_ => _.Id);
        var chosen = new List<(Pipeline Pipeline, OctopusDeployment Deployment)>();
        var taken = new Dictionary<string, int>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var read = 0;
        for (var page = 0; page <= maxDeploymentPages; page++)
        {
            var asked = take;
            var path = $"{spaceId}/deployments?take={take}";
            if (read > 0)
            {
                asked = pageSize;
                path = $"{spaceId}/deployments?take={pageSize}&skip={read}";
            }

            var found = await context.Http.Get(path, OctopusContext.Default.OctopusPageOctopusDeployment, cancel);
            read += found.Items.Count;
            foreach (var deployment in found.Items)
            {
                if (!seen.Add(deployment.Id) ||
                    !byProject.TryGetValue(deployment.ProjectId, out var pipeline))
                {
                    continue;
                }

                taken.TryGetValue(deployment.ProjectId, out var soFar);
                if (soFar >= perPipeline)
                {
                    continue;
                }

                taken[deployment.ProjectId] = soFar + 1;
                chosen.Add((pipeline, deployment));
            }

            if (Last(found, read, asked) ||
                byProject.Keys.All(_ => taken.GetValueOrDefault(_) >= perPipeline) ||
                PastCutoff(found.Items, context.Since))
            {
                return chosen;
            }
        }

        return chosen;
    }

    /// <summary>
    /// Whether a page of deployments, newest first, reaches back before <paramref name="since"/>, so
    /// the pages after it hold none the history would show.
    /// </summary>
    static bool PastCutoff(List<OctopusDeployment> deployments, DateTimeOffset? since) =>
        since is { } cutoff &&
        deployments is [.., {Created: { } oldest}] &&
        oldest < cutoff;

    /// <summary>
    /// The space's environment names by id, read once until the projects are listed again. Read
    /// every poll, they changed no more often than the projects do.
    /// </summary>
    static async Task<IReadOnlyDictionary<string, string>> Environments(ProviderContext context, string spaceId, Cancel cancel)
    {
        if (context.Memory.TryGet<IReadOnlyDictionary<string, string>>(environmentNames, out var known))
        {
            return known;
        }

        var environments = await context.Http.Get($"{spaceId}/environments/all", OctopusContext.Default.ListOctopusEnvironment, cancel);
        var names = environments.ToDictionary(_ => _.Id, _ => _.Name);
        context.Memory.Set(environmentNames, names);
        return names;
    }

    /// <summary>
    /// Only the progress is wanted, not the activity log the details carry by default.
    /// </summary>
    static async Task<ProviderEstimate?> Progress(ProviderContext context, string path, Cancel cancel)
    {
        // A task deleted with its project since it was listed has no progress to show.
        var detail = await GetOrNone(context, path, OctopusContext.Default.OctopusTaskDetails, cancel);
        if (detail?.Progress is not { } progress)
        {
            return null;
        }

        return new(
            null,
            progress.ProgressPercentage,
            TimeSpan.TryParse(progress.EstimatedTimeRemaining, CultureInfo.InvariantCulture, out var remaining) ? remaining : null);
    }

    /// <summary>
    /// Octopus links are URI templates, such as <c>/api/Spaces-1/tasks/ServerTasks-1/details{?verbose,tail,ranges}</c>.
    /// Requested as they stand, the braces are escaped into the path and the server does not
    /// recognise it, which failed every poll while a deployment was executing. The template is cut
    /// off, and the query the caller wants is appended.
    /// </summary>
    static string Link(string link, string? query = null)
    {
        var template = link.IndexOf('{');
        var path = template < 0 ? link : link[..template];
        if (query is null)
        {
            return path;
        }

        if (path.Contains('?'))
        {
            return $"{path}&{query}";
        }

        return $"{path}?{query}";
    }

    static BuildStatus Status(string? state) =>
        state switch
        {
            "Queued" => BuildStatus.Queued,
            "Executing" or "Cancelling" => BuildStatus.Running,
            "Success" => BuildStatus.Succeeded,
            "Failed" or "TimedOut" => BuildStatus.Failed,
            "Canceled" => BuildStatus.Cancelled,
            _ => BuildStatus.Unknown
        };

    static Build Convert(string connectionId, string server, string spaceId, Pipeline pipeline, OctopusDeployment deployment, OctopusTask task, string? environment, ProviderEstimate? estimate, bool mayCancel, string? author)
    {
        var status = Status(task.State);
        var rerun = task.Links?.Rerun is { } rerunLink ? Link(rerunLink) : null;
        var cancel = task.Links?.Cancel is { } cancelLink ? Link(cancelLink) : null;
        return new(
            connectionId,
            pipeline.Id,
            pipeline.Name,
            pipeline.RepoName,
            environment,
            Release(task.Description),
            status,
            task.State?.ToLowerInvariant(),
            task.QueueTime,
            task.StartTime ?? task.QueueTime,
            task.CompletedTime,
            estimate,
            $"{server}{deployment.Links?.Web ?? task.Links?.Web ?? ""}",
            null,
            null,
            null,
            null,
            task.Description,
            author,
            CanRetry: false,
            CanCancel: mayCancel && cancel is not null && status is BuildStatus.Running or BuildStatus.Queued,
            Join(task.Id, rerun, cancel, task.Links?.Raw is { } raw ? Link(raw) : $"{spaceId}/tasks/{task.Id}/raw", spaceId),
            pipeline.Url,
            ProjectGroup: pipeline.ProjectGroup);
    }

    /// <summary>
    /// The user id each of the named releases was created for, by release id, read from the notes
    /// of whichever are not already known. A release's notes are written when the pipeline creates
    /// it and do not change, so this costs one request per release for as long as the tray runs,
    /// and nothing at all for a space whose releases carry no such notes. A release that names
    /// nobody is remembered as such, so it is read once rather than every poll.
    /// </summary>
    static async Task<ImmutableDictionary<string, string>> Triggers(ProviderContext context, string spaceId, IEnumerable<string?> releaseIds, Cancel cancel)
    {
        var known = ImmutableDictionary<string, string>.Empty;
        if (context.Memory.TryGet<ImmutableDictionary<string, string>>(releaseTriggers, out var remembered))
        {
            known = remembered;
        }

        var wanted = releaseIds
            .Where(_ => _ is { Length: > 0 } && !known.ContainsKey(_))
            .Select(_ => _!)
            .Distinct()
            .ToList();
        if (wanted.Count == 0)
        {
            return known;
        }

        // Concurrently, as a release at a time held the poll for a request each on a first one,
        // where a space of a few dozen projects has a release per row.
        var notes = await Concurrently.Map(
            wanted,
            async (releaseId, token) =>
            {
                // A release deleted with its project since the dashboard was read names no one.
                var release = await GetOrNone(context, $"{spaceId}/releases/{Encode(releaseId)}", OctopusContext.Default.OctopusRelease, token);
                return TriggeredBy(release?.ReleaseNotes);
            },
            cancel);
        var found = known.ToBuilder();
        for (var index = 0; index < wanted.Count; index++)
        {
            found[wanted[index]] = notes[index] ?? "";
        }

        var triggers = found.ToImmutable();
        context.Memory.Set(releaseTriggers, triggers);
        return triggers;
    }

    /// <summary>
    /// The user id a release's notes name, where a pipeline wrote them as JSON, such as
    /// <c>{"AzureDevOpsRequestedForId":"d1a80549-…"}</c>. Notes that are anything else, as a
    /// person's are, name nobody, and are not read as far as parsing them.
    /// </summary>
    static string? TriggeredBy(string? notes)
    {
        if (notes is null ||
            !notes.TrimStart().StartsWith('{'))
        {
            return null;
        }

        return JsonStrings.Find(notes, requestedForId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Who the row names: whoever the release was created for, once something has named that id.
    /// Until then, and for a release that names nobody, the row names no one, as every Octopus row
    /// did before.
    /// </summary>
    static string? Author(ProviderContext context, ImmutableDictionary<string, string> triggers, string? releaseId)
    {
        if (releaseId is null ||
            !triggers.TryGetValue(releaseId, out var id) ||
            id.Length == 0)
        {
            return null;
        }

        if (context.Identities.Name(id) is { } name)
        {
            Log.Debug("Release {Release} is for {Author}, as its {Property} names", releaseId, name, requestedForId);
            return name;
        }

        Log.Debug("Release {Release} is for {Property} {Identity}, which nothing has named", releaseId, requestedForId, id);
        return null;
    }

    /// <summary>
    /// "Deploy Web release 1.2.3 to Production": the version is the run number.
    /// </summary>
    static string Release(string? description)
    {
        if (description is null)
        {
            return "";
        }

        var index = description.IndexOf(" release ", StringComparison.Ordinal);
        if (index < 0)
        {
            return "";
        }

        var rest = description[(index + 9)..];
        var end = rest.IndexOf(" to ", StringComparison.Ordinal);
        if (end < 0)
        {
            return rest.Trim();
        }

        return rest[..end].Trim();
    }

    /// <summary>
    /// Never offered: Octopus answers a rerun of a deployment task with 400 "This task cannot be
    /// re-run". Deploying the release again would be a new deployment, not a retry of this one.
    /// </summary>
    public override Task Retry(ProviderContext context, Build build, Cancel cancel) =>
        throw new NotSupportedException("Octopus deployments can not be retried");

    public override Task Cancel(ProviderContext context, Build build, Cancel cancel) =>
        context.Http.Send(HttpMethod.Post, Split(build)[2], null, cancel);

    /// <summary>
    /// The deployment task's whole log, the one log Octopus keeps for it, read from the task's own
    /// space: the route without a space reads the default space only. Asked for as a file, because
    /// the call can also answer in JSON.
    /// </summary>
    public override Task<string> FetchLog(ProviderContext context, Build build, Cancel cancel) =>
        context.Http.GetLog(Split(build)[3], cancel, "application/octet-stream");

    /// <summary>
    /// The files the deployment task produced, from the task's own space.
    /// <para>
    /// The space is carried as its own part of the reference rather than read back out of one of
    /// the links: the raw link is the server's own where it sent one and a composed path where it
    /// did not, so the space could only be recovered from it by guessing at its shape.
    /// </para>
    /// </summary>
    public override async Task<IReadOnlyList<BuildArtifact>> ListArtifacts(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var listed = await context.Http.Get(
            $"{parts[4]}/artifacts?regarding={Encode(parts[0])}",
            OctopusContext.Default.OctopusPageOctopusArtifact,
            cancel);
        return listed.Items
            .Select(_ => new BuildArtifact(_.Id, _.Filename, null))
            .ToList();
    }

    /// <summary>
    /// Asked for as a file, as the log is: the call can also answer in JSON.
    /// </summary>
    public override Task<long> DownloadArtifact(ProviderContext context, Build build, BuildArtifact artifact, Stream destination, long maxBytes, Cancel cancel) =>
        context.Http.Download($"{Split(build)[4]}/artifacts/{Encode(artifact.Id)}/content", destination, maxBytes, cancel, "application/octet-stream");

    public override async Task<ConnectionTest> Test(ProviderContext context, Cancel cancel)
    {
        var user = await context.Http.Get("users/me", OctopusContext.Default.OctopusUser, cancel);
        return new(true, $"Signed in as {user.DisplayName ?? user.Username}", await AccessOrUnknown(context, cancel));
    }

    /// <summary>
    /// An API key acts with its user's permissions, which users/{id}/permissions lists with where
    /// each grant applies. Cancelling a deployment needs TaskCancel, and a retry is never offered.
    /// The grants in the connection's space are kept for the fetch, which applies those limited to
    /// projects or environments per deployment. An answer the server marks incomplete decides
    /// nothing, and neither does a system administrator's, whose rights in a space it may not list.
    /// </summary>
    public override async Task<BuildAccess> Access(ProviderContext context, Cancel cancel)
    {
        var user = await context.Http.Get("users/me", OctopusContext.Default.OctopusUser, cancel);
        var space = await Space(context, cancel);
        var permissions = await context.Http.Get(
            $"users/{Encode(user.Id)}/permissions?spaces={Encode(space.Id)}&includeSystem=true",
            OctopusContext.Default.OctopusPermissions,
            cancel);
        if (!permissions.IsPermissionsComplete ||
            (permissions.SystemPermissions?.Contains("AdministerSystem") ?? false))
        {
            context.Memory.Remove(taskCancel);
            return BuildAccess.Unknown;
        }

        List<OctopusGrant> grants = [];
        if (permissions.SpacePermissions?.GetValueOrDefault("TaskCancel") is { } granted)
        {
            grants = [..granted.Where(_ => _.SpaceId is null || _.SpaceId == space.Id)];
        }

        context.Memory.Set(taskCancel, (space.Id, grants));
        if (grants.Count == 0)
        {
            return BuildAccess.Watch;
        }

        if (grants.Any(Unrestricted))
        {
            return BuildAccess.Change;
        }

        return BuildAccess.Unknown;
    }

    /// <summary>
    /// The ids Octopus answers an unrestricted grant with. It does not leave the list empty: a
    /// permission that reaches every project comes back restricted to <c>projects-all</c>, and one
    /// that project groups do not scope at all to <c>projectgroups-unrelated</c>. Read as ids of
    /// their own, every grant looked restricted to something no deployment is, so the row offered
    /// no cancel and a key that may cancel anything reported Unknown rather than Change.
    /// </summary>
    static ImmutableHashSet<string> sentinels =
    [
        "projects-all",
        "environments-all",
        "tenants-all",
        "projectgroups-all",
        "projectgroups-unrelated"
    ];

    static bool Anything(List<string> restriction) =>
        restriction.All(sentinels.Contains);

    static bool Restricts(List<string>? restriction) =>
        restriction is { Count: > 0 } &&
        !Anything(restriction);

    static bool Unrestricted(OctopusGrant grant) =>
        !Restricts(grant.RestrictedToProjectIds) &&
        !Restricts(grant.RestrictedToEnvironmentIds) &&
        !Restricts(grant.RestrictedToTenantIds) &&
        !Restricts(grant.RestrictedToProjectGroupIds);

    /// <summary>
    /// The grants of TaskCancel the last check found in the space, or null when it found nothing
    /// to go by.
    /// </summary>
    static List<OctopusGrant>? CancelGrants(ProviderContext context, string spaceId)
    {
        if (context.Memory.TryGet<(string SpaceId, List<OctopusGrant> Grants)>(taskCancel, out var known) &&
            known.SpaceId == spaceId)
        {
            return known.Grants;
        }

        return null;
    }

    /// <summary>
    /// Whether a grant applies to a deployment of the project to the environment. A grant limited
    /// to tenants or project groups is taken to, as which a deployment belongs to is not known here.
    /// </summary>
    static bool MayCancel(List<OctopusGrant>? grants, string projectId, string environmentId) =>
        grants is null ||
        grants.Any(_ => Covers(_.RestrictedToProjectIds, projectId) &&
                        Covers(_.RestrictedToEnvironmentIds, environmentId));

    static bool Covers(List<string>? restriction, string id)
    {
        if (restriction is not { Count: > 0 } ||
            Anything(restriction))
        {
            return true;
        }

        return restriction.Contains(id);
    }
}
