/// <summary>
/// https://api.gocd.org/current/
/// <para>
/// A GoCD pipeline is a sequence of stages; the row folds them into one status, and a retry
/// re-runs the failed jobs of the stage that failed, or schedules the pipeline again when
/// nothing did.
/// </para>
/// </summary>
sealed class GoCdProvider : ProviderBase
{
    public override ProviderDescriptor Descriptor => ProviderDescriptors.GoCd;

    static KeyValuePair<string, string> confirm = new("X-GoCD-Confirm", "true");

    /// <summary>
    /// GoCD rejects a history page_size outside 10 to 100 with a 400, so asking for just the five
    /// builds a row needs failed every poll. It asks for at least this many and keeps the newest.
    /// </summary>
    const int minimumPageSize = 10;

    // Each dashboard pipeline's rights, as of the last discovery. See Rights.
    const string rights = "gocd.rights";

    // Ahead of a pipeline's name, when each of its finished instances finished. See Finished.
    const string finishes = "gocd.finishes:";

    public override Uri BaseAddress(Connection connection) =>
        new(base.BaseAddress(connection), "go/api/");

    public override IEnumerable<KeyValuePair<string, string>> Headers =>
    [
        new("Accept", "application/vnd.go.cd+json")
    ];

    public override async Task<IReadOnlyList<Pipeline>> DiscoverPipelines(ProviderContext context, Cancel cancel)
    {
        var dashboard = await Dashboard(context, cancel);
        context.Memory.Set(rights, Rights(dashboard));
        var pipelines = new List<Pipeline>();
        var server = Server(context);
        foreach (var group in dashboard.PipelineGroups)
        {
            if (group.Pipelines is null)
            {
                continue;
            }

            pipelines.AddRange(group.Pipelines.Select(_ => new Pipeline(_, _, group.Name, group.Name, $"{server}/go/pipeline/activity/{Encode(_)}")));
        }

        return pipelines;
    }

    /// <summary>
    /// Whether the user may operate each pipeline's group and its first stage. Every change the
    /// API makes needs the group, which the dashboard gives as can_pause, and each needs a stage
    /// too: scheduling the pipeline needs its first, the dashboard's can_operate, while re-running
    /// a stage's failed jobs or cancelling it needs that stage, which the history gives. A pipeline
    /// the dashboard leaves out, or a flag an older GoCD does not send, takes nothing away.
    /// </summary>
    static ImmutableDictionary<string, (bool Group, bool FirstStage)> Rights(GoCdDashboardEmbedded dashboard)
    {
        var builder = ImmutableDictionary.CreateBuilder<string, (bool Group, bool FirstStage)>(StringComparer.OrdinalIgnoreCase);
        foreach (var pipeline in dashboard.Pipelines)
        {
            builder[pipeline.Name] = (pipeline.CanPause != false, pipeline.CanOperate != false);
        }

        return builder.ToImmutable();
    }

    static (bool Group, bool FirstStage) Rights(ProviderContext context, Pipeline pipeline)
    {
        if (context.Memory.TryGet<ImmutableDictionary<string, (bool Group, bool FirstStage)>>(rights, out var known) &&
            known.TryGetValue(pipeline.Id, out var pipelineRights))
        {
            return pipelineRights;
        }

        return (true, true);
    }

    /// <summary>
    /// Until its cache has loaded after a restart, GoCD answers the dashboard with a 202 and a
    /// message in place of pipelines. Read as an empty server, every row vanished for a poll;
    /// failing the poll instead keeps the rows until the dashboard is ready.
    /// </summary>
    static async Task<GoCdDashboardEmbedded> Dashboard(ProviderContext context, Cancel cancel)
    {
        var dashboard = await context.Http.Get("dashboard", GoCdContext.Default.GoCdDashboard, cancel);
        return dashboard.Embedded ?? throw new HttpRequestException("GoCD is still loading its dashboard");
    }

    /// <summary>
    /// The dashboard discovery reads, with each pipeline's instance counters and stage statuses
    /// as its token. Its ETag changes only when something visible does, so an unchanged dashboard is
    /// a 304, where fetching history for every pipeline returns a full response each time. Last
    /// updated times are not used: a configuration change bumps them on every pipeline. Progress
    /// inside a job does not change the dashboard, which the schedule covers.
    /// </summary>
    public override async Task<ImmutableDictionary<string, string>?> RecentActivity(ProviderContext context, ImmutableArray<PollGroup> groups, ImmutableDictionary<string, string> previous, Cancel cancel)
    {
        var dashboard = await Dashboard(context, cancel);
        var tokens = ImmutableDictionary.CreateBuilder<string, string>();
        foreach (var pipeline in dashboard.Pipelines)
        {
            var instances = pipeline.Embedded?.Instances;
            if (instances == null)
            {
                tokens[pipeline.Name] = "";
            }
            else
            {
                var instanceTokens = instances
                    .Select(_ => $"{_.Counter}:{StageTokens(_)}");
                tokens[pipeline.Name] = string.Join(';', instanceTokens);
            }
        }

        return tokens.ToImmutable();
    }

    static string StageTokens(GoCdDashboardInstance instance)
    {
        var stages = instance.Embedded?.Stages;
        if (stages is null)
        {
            return "";
        }

        return string.Join(',', stages.Select(_ => $"{_.Name}={_.Status}"));
    }

    static string Server(ProviderContext context) =>
        context.Http.BaseAddress.GetLeftPart(UriPartial.Authority);

    public override async Task<IReadOnlyList<Build>> FetchBuilds(ProviderContext context, IReadOnlyList<Pipeline> pipelines, int perPipeline, Cancel cancel)
    {
        var builds = new List<Build>();
        var server = Server(context);
        var pageSize = Math.Clamp(perPipeline, minimumPageSize, 100);
        foreach (var pipeline in pipelines)
        {
            // A pipeline deleted since discovery answers with a 404, which would fail the whole
            // fetch; it has no builds until the next discovery drops it.
            var history = await GetOrNone(context, $"pipelines/{Encode(pipeline.Id)}/history?page_size={pageSize}", GoCdContext.Default.GoCdHistory, cancel);
            if (history is null)
            {
                continue;
            }

            var pipelineRights = Rights(context, pipeline);
            var key = finishes + pipeline.Id;
            if (!context.Memory.TryGet<ImmutableDictionary<string, DateTimeOffset?>>(key, out var known))
            {
                known = ImmutableDictionary<string, DateTimeOffset?>.Empty;
            }

            var kept = ImmutableDictionary.CreateBuilder<string, DateTimeOffset?>();
            foreach (var instance in history.Pipelines.Take(perPipeline))
            {
                var finished = await Finished(context, pipeline, instance, known, kept, cancel);
                builds.Add(Convert(context.Connection.Id, server, pipeline, instance, pipelineRights, finished));
            }

            // Only the instances still shown, so what is kept does not grow with every one ever run.
            context.Memory.Set(key, kept.ToImmutable());
        }

        return builds;
    }

    /// <summary>
    /// When a finished instance finished: when the last stage it ran last changed. Pipeline history
    /// gives each job only when it was scheduled, and the latest of those, which stood in for this,
    /// is when the last job started: a pipeline of one job read as done the moment it began, every
    /// duration recorded for it was nothing, and its progress and its schedule ran on that.
    /// <para>
    /// The stage's own record has the time, at the cost of a request, so it is asked for once for
    /// each instance and kept, keyed by the stage's run so that a re-run of the stage is asked
    /// about again. A GoCD too old to have the stage API, or one that answers without the time,
    /// falls back to when the last job was scheduled, and that is kept too rather than asked for
    /// every poll.
    /// </para>
    /// </summary>
    static async Task<DateTimeOffset?> Finished(
        ProviderContext context,
        Pipeline pipeline,
        GoCdInstance instance,
        ImmutableDictionary<string, DateTimeOffset?> known,
        ImmutableDictionary<string, DateTimeOffset?>.Builder kept,
        Cancel cancel)
    {
        var stages = instance.Stages ?? [];
        if (Fold(stages).Status is BuildStatus.Running or BuildStatus.Queued ||
            stages.LastOrDefault(_ => _.Scheduled) is not { } last)
        {
            return null;
        }

        var key = $"{instance.Counter}/{last.Name}/{last.Counter}";
        if (!known.TryGetValue(key, out var finished))
        {
            var stage = await GetOrNone(
                context,
                $"stages/{Encode(pipeline.Id)}/{instance.Counter}/{Encode(last.Name)}/{last.Counter}",
                GoCdContext.Default.GoCdStageInstance,
                cancel);
            finished = FromMilliseconds(stage?.Finished()) ?? LastScheduled(stages);
        }

        kept[key] = finished;
        return finished;
    }

    static DateTimeOffset? LastScheduled(List<GoCdStage> stages) =>
        FromMilliseconds(stages
            .SelectMany(_ => _.Jobs ?? [])
            .Max(_ => _.ScheduledDate));

    static DateTimeOffset? FromMilliseconds(long? milliseconds)
    {
        if (milliseconds is { } value)
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(value);
        }

        return null;
    }

    /// <summary>
    /// The stages of an instance folded into one status. A stage GoCD calls Failing has a job that
    /// failed while others still run, and its result already reads Failed, so it showed as a failed
    /// build with jobs running: offered a retry rather than a cancel, given a finish time, and
    /// polled as a finished build is.
    /// </summary>
    static (BuildStatus Status, string Text) Fold(List<GoCdStage> stages)
    {
        if (stages.Any(_ => _.Status == "Failing"))
        {
            return (BuildStatus.Running, "failing");
        }

        if (stages.Any(_ => _.Status == "Building"))
        {
            return (BuildStatus.Running, "building");
        }

        if (stages.Any(_ => _.Result == "Failed"))
        {
            return (BuildStatus.Failed, "failed");
        }

        if (stages.Any(_ => _.Result == "Cancelled"))
        {
            return (BuildStatus.Cancelled, "cancelled");
        }

        var scheduled = stages.Count(_ => _.Scheduled);
        if (scheduled > 0 &&
            stages.Where(_ => _.Scheduled).All(_ => _.Result == "Passed"))
        {
            if (scheduled == stages.Count)
            {
                return (BuildStatus.Succeeded, "passed");
            }

            return (BuildStatus.Succeeded, "passed, awaiting approval");
        }

        return (BuildStatus.Queued, "scheduled");
    }

    static Build Convert(string connectionId, string server, Pipeline pipeline, GoCdInstance instance, (bool Group, bool FirstStage) rights, DateTimeOffset? finished)
    {
        // An instance with no stages is still a row, one that reads as scheduled.
        var stages = instance.Stages ?? [];

        var scheduled = stages.Where(_ => _.Scheduled).ToList();
        var (status, text) = Fold(stages);
        var failed = stages.FirstOrDefault(_ => _.Result == "Failed");
        var last = scheduled.LastOrDefault() ?? stages.LastOrDefault();
        // A retry re-runs the failed jobs of the stage that failed, which needs that stage, or
        // schedules the pipeline when none did, which needs its first. A cancel stops the last
        // stage scheduled, which needs that one.
        var retryStage = failed is null ? rights.FirstStage : failed.OperatePermission != false;
        var revisions = instance.BuildCause?.MaterialRevisions;
        var modification = revisions?
            .Select(_ => _.Modifications?.FirstOrDefault())
            .FirstOrDefault(_ => _ is not null);
        var branch = revisions?
            .Select(_ => Part(_.Material?.Description, "Branch: "))
            .FirstOrDefault(_ => _ is not null);
        var repo = revisions?
            .Select(_ => Part(_.Material?.Description, "URL: "))
            .FirstOrDefault(_ => _ is not null);
        var started = FromMilliseconds(instance.ScheduledDate);
        return new(
            connectionId,
            pipeline.Id,
            pipeline.Name,
            pipeline.RepoName,
            branch,
            instance.Counter.ToString(),
            status,
            text,
            started,
            started,
            finished,
            null,
            $"{server}/go/pipelines/value_stream_map/{Encode(pipeline.Id)}/{instance.Counter}",
            null,
            null,
            null,
            modification?.Revision,
            modification?.Comment,
            modification?.UserName,
            CanRetry: rights.Group &&
                      retryStage &&
                      status is not (BuildStatus.Running or BuildStatus.Queued),
            CanCancel: rights.Group &&
                       last?.OperatePermission != false &&
                       status == BuildStatus.Running,
            Join(pipeline.Id, instance.Counter.ToString(), failed?.Name, failed?.Counter, last?.Name, last?.Counter),
            pipeline.Url,
            repo);
    }

    /// <summary>
    /// One comma separated part of a material's own description, which a git material writes as
    /// "URL: https://host/owner/name, Branch: main". The repository is only ever named there, so a
    /// row whose material is of another kind has no name to link.
    /// </summary>
    static string? Part(string? description, string label)
    {
        if (description is null)
        {
            return null;
        }

        var index = description.IndexOf(label, StringComparison.Ordinal);
        if (index < 0)
        {
            return null;
        }

        var rest = description[(index + label.Length)..];
        var end = rest.IndexOf(',');
        if (end < 0)
        {
            return rest.Trim();
        }

        return rest[..end].Trim();
    }

    public override Task Retry(ProviderContext context, Build build, Cancel cancel)
    {
        var http = context.Http;

        var parts = Split(build);

        if (parts[2].Length > 0)
        {
            return http.Send(HttpMethod.Post, $"stages/{Encode(parts[0])}/{parts[1]}/{Encode(parts[2])}/{parts[3]}/run-failed-jobs", null, cancel, [confirm]);
        }

        return http.Send(HttpMethod.Post, $"pipelines/{Encode(parts[0])}/schedule", HttpJson.Json("{}"), cancel, [confirm]);
    }

    public override Task Cancel(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        return context.Http.Send(HttpMethod.Post, $"stages/{Encode(parts[0])}/{parts[1]}/{Encode(parts[4])}/{parts[5]}/cancel", null, cancel, [confirm]);
    }

    /// <summary>
    /// The consoles of the failed jobs of the failed stages. A console is an artifact file rather
    /// than an API resource, and GoCD answers a request whose Accept header it does not serve with a
    /// 404, so the console request accepts anything rather than the API's JSON.
    /// </summary>
    public override async Task<string> FetchLog(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var pipeline = Encode(parts[0]);
        var instance = await context.Http.Get($"pipelines/{pipeline}/{parts[1]}", GoCdContext.Default.GoCdInstance, cancel);
        var logs = new List<(string Name, string Log)>();
        if (instance.Stages is null)
        {
            return "";
        }

        foreach (var stage in instance.Stages.Where(_ => _.Result == "Failed"))
        {
            if (stage.Jobs is null)
            {
                continue;
            }

            foreach (var job in stage.Jobs.Where(_ => _.Result == "Failed"))
            {
                //language=uri
                var path = $"../files/{pipeline}/{parts[1]}/{Encode(stage.Name)}/{stage.Counter}/{Encode(job.Name)}/cruise-output/console.log";
                logs.Add(($"{stage.Name} / {job.Name}", await context.Http.GetLog(path, cancel, "*/*")));
            }
        }

        return Sections(logs);
    }

    /// <summary>
    /// The artifacts of the failed jobs of the failed stages, from the same file routes the console
    /// comes from. The listing accepts anything for the same reason the console does: GoCD answers
    /// an Accept it does not serve with a 404, and these routes do not serve the API's own type.
    /// <para>
    /// Everything under <c>cruise-output</c> is left out. That is where the console log lives, and
    /// the triage already has it as the build's log.
    /// </para>
    /// </summary>
    public override async Task<IReadOnlyList<BuildArtifact>> ListArtifacts(ProviderContext context, Build build, Cancel cancel)
    {
        var parts = Split(build);
        var pipeline = Encode(parts[0]);
        var instance = await context.Http.Get($"pipelines/{pipeline}/{parts[1]}", GoCdContext.Default.GoCdInstance, cancel);
        var artifacts = new List<BuildArtifact>();
        if (instance.Stages is null)
        {
            return artifacts;
        }

        foreach (var stage in instance.Stages.Where(_ => _.Result == "Failed"))
        {
            if (stage.Jobs is null)
            {
                continue;
            }

            foreach (var job in stage.Jobs.Where(_ => _.Result == "Failed"))
            {
                //language=uri
                var path = $"../files/{pipeline}/{parts[1]}/{Encode(stage.Name)}/{stage.Counter}/{Encode(job.Name)}.json";
                var listed = await context.Http.Get(path, GoCdContext.Default.ListGoCdArtifactEntry, cancel, "*/*");
                Collect(listed, $"{stage.Name}/{job.Name}", artifacts);
            }
        }

        return artifacts;
    }

    static void Collect(IEnumerable<GoCdArtifactEntry> entries, string prefix, List<BuildArtifact> artifacts)
    {
        foreach (var entry in entries)
        {
            if (entry.Name == "cruise-output")
            {
                continue;
            }

            var name = $"{prefix}/{entry.Name}";
            if (entry.Url is { Length: > 0 } url)
            {
                artifacts.Add(new(url, name, entry.Size));
                continue;
            }

            if (entry.Files is { } files)
            {
                Collect(files, name, artifacts);
            }
        }
    }

    /// <summary>
    /// From the URL the listing gave, which GoCD writes from its own site URL, moved onto the
    /// connection's address so the token goes where the user pointed it: see
    /// <see cref="OwnOrigin"/>.
    /// </summary>
    public override Task<long> DownloadArtifact(ProviderContext context, Build build, BuildArtifact artifact, Stream destination, long maxBytes, Cancel cancel)
    {
        // An artifact's id is whatever its own service fetches it by, which here is its URL.
        var url = artifact.Id;
        return context.Http.Download(OwnOrigin.Rebase(context.Http.BaseAddress, url), destination, maxBytes, cancel, "*/*");
    }

    public override async Task<ConnectionTest> Test(ProviderContext context, Cancel cancel)
    {
        var user = await context.Http.Get("current_user", GoCdContext.Default.GoCdUser, cancel);
        return new(true, $"Signed in as {user.LoginName}");
    }
}
