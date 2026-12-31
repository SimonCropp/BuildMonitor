/// <summary>
/// The DTOs for one moment, from the state and the clock.
/// </summary>
static class Snapshot
{
    /// <summary>
    /// The builds, not the rows: an open group lists its members twice, once behind its own row and
    /// once as member rows, and a closed one hides them. In the rows' order.
    /// </summary>
    public static List<BuildDto> Builds(SessionState state, DateTimeOffset now) =>
        Shown(state)
            .Select(_ => Build(state, state.Connection(_.Build.ConnectionId)!.Connection, _.Build, now, _.OtherBranch))
            .ToList();

    /// <summary>
    /// The pipelines whose own build failed, as the tray icon and the failing count have them: not
    /// a pull request or another branch, and not a failure the user deferred. Picked out here rather
    /// than from <see cref="Builds"/> by whoever asked, which sent every build of a large account,
    /// hundreds of kilobytes, for the handful that failed, and a session watching for failures asks
    /// every few seconds.
    /// </summary>
    public static List<BuildDto> Failing(SessionState state, DateTimeOffset now) =>
        Shown(state)
            .Where(_ => _.Build.Status == BuildStatus.Failed &&
                        !_.OtherBranch)
            .Select(_ => Build(state, state.Connection(_.Build.ConnectionId)!.Connection, _.Build, now, false))
            .ToList();

    /// <summary>
    /// What list_builds shows when nothing narrows it: the builds that are not passing, as rows, and
    /// how many passing ones were left out. Picked out here, as <see cref="Failing"/> is, rather
    /// than from <see cref="Builds"/> by whoever asked: on a large account nearly every build has
    /// passed, and each was sent in full, commit message and links and all, to be counted and
    /// dropped, every time an assistant asked what was building.
    /// </summary>
    public static BuildListDto Rows(SessionState state, DateTimeOffset now)
    {
        var passing = 0;
        var rows = new List<BuildRowDto>();
        foreach (var (build, otherBranch) in Shown(state))
        {
            if (build.Status == BuildStatus.Succeeded)
            {
                passing++;
                continue;
            }

            rows.Add(Row(state, build, now, otherBranch));
        }

        return new(passing, rows);
    }

    /// <summary>
    /// A row as list_builds has it, made from the build rather than from its whole DTO, with the
    /// values that DTO would have given it.
    /// </summary>
    static BuildRowDto Row(SessionState state, Build build, DateTimeOffset now, bool otherBranch)
    {
        var estimate = Estimator.Estimate(build, state.Medians);
        var (_, timing) = Progress.Compute(build, estimate, now);
        return new(
            build.Key,
            state.Connection(build.ConnectionId)!.Connection.Name,
            build.PipelineName,
            build.RepoName,
            build.Branch,
            build.RunNumber,
            build.Status.ToString(),
            build.Finished,
            timing,
            otherBranch ? true : null);
    }

    public static BuildDto? Find(SessionState state, string key, DateTimeOffset now)
    {
        foreach (var (build, otherBranch) in Shown(state))
        {
            if (build.HasKey(key))
            {
                return Build(state, state.Connection(build.ConnectionId)!.Connection, build, now, otherBranch);
            }
        }

        foreach (var (build, until) in Held(state, now))
        {
            if (build.HasKey(key))
            {
                return Build(state, state.Connection(build.ConnectionId)!.Connection, build, now, false, until);
            }
        }

        return null;
    }

    /// <summary>
    /// One run of the key by its number, as <see cref="Runs"/> lists it: the run the key shows,
    /// carrying what only the row knows, or else an older run on that key the tray still holds.
    /// Null when it holds no such run.
    /// </summary>
    public static BuildDto? Find(SessionState state, string key, string run, DateTimeOffset now)
    {
        if (Find(state, key, now) is { } shown &&
            shown.Run == run)
        {
            return shown;
        }

        if (RunOf(state, key, run) is not { } build)
        {
            return null;
        }

        return Build(state, state.Connection(build.ConnectionId)!.Connection, build, now, false);
    }

    /// <summary>
    /// The held run of the key with that number, from the builds <see cref="Runs"/> lists, so a
    /// run list_runs reported is one this finds.
    /// </summary>
    public static Build? RunOf(SessionState state, string key, string run) =>
        Filters.Apply(state.Settings.Filters, state.Builds)
            .FirstOrDefault(_ => _.HasKey(key) && _.RunNumber == run);

    /// <summary>
    /// The failures the user deferred, which <see cref="Builds"/> leaves out as the window does.
    /// Listed apart rather than mixed in, so the list of what needs attention stays that, and
    /// marked with when each one comes back.
    /// </summary>
    public static List<BuildDto> Deferred(SessionState state, DateTimeOffset now) =>
        Held(state, now)
            .Select(_ => Build(state, state.Connection(_.Build.ConnectionId)!.Connection, _.Build, now, false, _.Until))
            .ToList();

    /// <summary>
    /// Each standing deferral's latest run, where that is still a failure: the same rule as
    /// <see cref="Deferrals.Hides"/>, which is what took it off the rows. A deferral that is due
    /// is not held, though it stays in the settings until the next poll lifts it.
    /// </summary>
    static IEnumerable<(Build Build, DateTimeOffset Until)> Held(SessionState state, DateTimeOffset now)
    {
        if (state.Settings.Deferrals.Length == 0)
        {
            yield break;
        }

        var builds = Filters.Apply(state.Settings.Filters, state.Builds);
        foreach (var deferral in state.Settings.Deferrals)
        {
            if (deferral.Until <= now)
            {
                continue;
            }

            Build? latest = null;
            foreach (var build in builds)
            {
                if (build.HasKey(deferral.Key) &&
                    (latest is null ||
                     (build.Ordering ?? DateTimeOffset.MinValue) > (latest.Ordering ?? DateTimeOffset.MinValue)))
                {
                    latest = build;
                }
            }

            if (latest is { Status: BuildStatus.Failed })
            {
                yield return (latest, deferral.Until);
            }
        }
    }

    /// <summary>
    /// Every run with a row, and whether it is on another branch than its pipeline's own.
    /// </summary>
    static IEnumerable<(Build Build, bool OtherBranch)> Shown(SessionState state)
    {
        var heads = RowProjection.Pipelines(state)
            .Select(_ => _.Head)
            .OfType<Build>()
            .ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var build in RowProjection.Builds(state))
        {
            yield return (build, !heads.Contains(build));
        }
    }

    /// <summary>
    /// Every run of one pipeline the tray holds, newest first, which is what the rows collapse to
    /// the latest. Whether a failure is the first or the fourth in a row is the next thing a
    /// reader wants, and the poll fetched the runs that answer it already.
    /// <para>
    /// A build key and a pipeline key both resolve: the keys the other verbs hand out are build
    /// keys, and which branch a run was on is not what a history is about. Null when neither
    /// names a pipeline. Runs on one branch share a key and differ by run number.
    /// </para>
    /// </summary>
    public static List<BuildDto>? Runs(SessionState state, string key, DateTimeOffset now)
    {
        var builds = Filters.Apply(state.Settings.Filters, state.Builds);
        if (RunOf(builds, key) is not { } run)
        {
            return null;
        }

        return builds
            .Where(_ => _.SamePipeline(run))
            // A stable sort, so runs that started at the same moment keep the order the provider
            // listed them in, which is newest first.
            .OrderByDescending(_ => _.Ordering ?? DateTimeOffset.MinValue)
            .Select(_ => Build(state, state.Connection(_.ConnectionId)!.Connection, _, now, false))
            .ToList();
    }

    /// <summary>
    /// Every run of the push one run was part of, as <see cref="GroupKey.PushOf"/> names a push:
    /// each pipeline of its repository that ran its commit on its branch, whatever it ended in.
    /// "Did my push pass?" is about all of them, and each is a row of its own, under a key of its
    /// own, so no one key's runs answer it.
    /// <para>
    /// Runs the service skipped are left out: a GitHub workflow set off by each check of a push,
    /// with a condition only one of them meets, left a skipped run per check, which said nothing
    /// about the push and read as runs of unknown result. The run asked about stays, skipped or
    /// not, since it is what the push was found from.
    /// </para>
    /// <para>
    /// Null when the key has no run of that number. Empty when the run has no commit, as on a
    /// service that reports none: without one, its push cannot be told apart from the next.
    /// </para>
    /// </summary>
    public static List<BuildDto>? Push(SessionState state, string key, string run, DateTimeOffset now)
    {
        var builds = Filters.Apply(state.Settings.Filters, state.Builds);
        if (builds.FirstOrDefault(_ => _.HasKey(key) && _.RunNumber == run) is not { } build)
        {
            return null;
        }

        if (GroupKey.PushOf(build) is not { } push)
        {
            return [];
        }

        return builds
            .Where(_ => ReferenceEquals(_, build) ||
                        (!_.IsSkipped &&
                         GroupKey.PushOf(_) == push))
            .OrderBy(_ => _.PipelineName, StringComparer.OrdinalIgnoreCase)
            .Select(_ => Build(state, state.Connection(_.ConnectionId)!.Connection, _, now, false))
            .ToList();
    }

    /// <summary>
    /// A run of the pipeline the key names, as a build key or as a pipeline key.
    /// </summary>
    static Build? RunOf(ImmutableArray<Build> builds, string key) =>
        builds.FirstOrDefault(_ => _.HasKey(key)) ??
        builds.FirstOrDefault(_ => _.HasPipelineKey(key));

    public static List<PipelineDto> Pipelines(SessionState state)
    {
        var builds = Filters.Apply(state.Settings.Filters, state.Builds);
        // Counted in one pass over the builds. Counting each pipeline's by walking every build was
        // 1.7 million comparisons and 10 ms on a 588 pipeline account.
        var runs = new Dictionary<(string ConnectionId, string PipelineId), int>();
        foreach (var build in builds)
        {
            var key = (build.ConnectionId, build.PipelineId);
            runs[key] = runs.GetValueOrDefault(key) + 1;
        }

        return state.Connections
            .SelectMany(_ => _.Pipelines
                .Where(pipeline => !Filters.ExcludesPipeline(state.Settings.Filters, pipeline))
                .Select(pipeline => Pipeline(runs, _.Connection, pipeline, state.LocalRepos)))
            .ToList();
    }

    static PipelineDto Pipeline(Dictionary<(string ConnectionId, string PipelineId), int> runs, Connection connection, Pipeline pipeline, ImmutableDictionary<string, string> localRepos) =>
        new(
            $"{connection.Id}/{pipeline.Id}",
            connection.Name,
            pipeline.Name,
            pipeline.RepoName,
            pipeline.Group,
            pipeline.Url,
            runs.GetValueOrDefault((connection.Id, pipeline.Id)),
            LocalRepos.Find(localRepos, pipeline.RepoName));

    /// <param name="otherBranch">Whether the run is on another branch than its pipeline's own, which
    /// only a list of the rows can say: a history of one pipeline's runs leaves it out.</param>
    static BuildDto Build(SessionState state, Connection connection, Build build, DateTimeOffset now, bool otherBranch, DateTimeOffset? deferredUntil = null)
    {
        var estimate = Estimator.Estimate(build, state.Medians);
        var (fraction, timing) = Progress.Compute(build, estimate, now);
        return new(
            build.Key,
            connection.Name,
            build.PipelineName,
            build.RepoName,
            build.Branch,
            build.RunNumber,
            build.Status.ToString(),
            build.StatusText,
            build.Started,
            build.Finished,
            fraction,
            timing,
            build.BuildUrl,
            build.BranchUrl,
            build.PullRequestNumber,
            build.PullRequestUrl,
            build.CommitSha,
            build.CommitMessage,
            build.Author,
            build.Retryable(),
            build.CanCancel,
            build.CanRunNext(ProviderDescriptors.Get(connection.ProviderId)),
            LocalRepos.Find(state.LocalRepos, build),
            otherBranch ? true : null,
            deferredUntil);
    }

    /// <summary>
    /// The pull requests in the order the list shows them, and the connections that could not say
    /// what is waiting: one not polled yet, or whose last poll failed. Not others', which wait on
    /// nobody here: an assistant asked what to review would otherwise be handed every open pull
    /// request of every repository watched.
    /// </summary>
    public static PullRequestListDto PullRequests(SessionState state)
    {
        var watching = state.Settings.ShowPullRequests;
        var pullRequests = PullRequestList.Shown(state)
            .Where(_ => _.Role != PullRequestRole.Other)
            .Select(_ => PullRequest(state, _))
            .ToList();
        if (!watching)
        {
            return new(false, pullRequests);
        }

        var problems = Problems(
            state,
            _ => _.ListsPullRequests,
            _ => (state.PullRequestPolls.TryGetValue(_, out var poll), poll?.Error));
        return new(true, pullRequests, problems);
    }

    /// <summary>
    /// The alerts in the order the list shows them, and the connections that could not say, as
    /// <see cref="PullRequests"/> says of its own.
    /// </summary>
    public static CodeAlertListDto CodeAlerts(SessionState state)
    {
        if (!state.Settings.ShowCodeAlerts)
        {
            return new(false, []);
        }

        var problems = Problems(
            state,
            _ => _.ListsCodeAlerts,
            _ => (state.CodeAlertPolls.TryGetValue(_, out var poll), poll?.Error));
        return new(true, [.. AlertList.Shown(state).Select(_ => CodeAlert(state, _))], Problems: problems);
    }

    /// <summary>
    /// Why what a connection was asked for may not all be here: it has not been polled for it yet,
    /// or its last poll failed. Null where every connection <paramref name="lists"/> says could
    /// answer has.
    /// </summary>
    /// <param name="pollOf">Whether the connection of an id has been polled, and how that poll
    /// failed.</param>
    static List<string>? Problems(SessionState state, Func<ProviderDescriptor, bool> lists, Func<string, (bool Polled, string? Error)> pollOf)
    {
        var problems = new List<string>();
        foreach (var connection in state.Connections.Where(_ => lists(ProviderDescriptors.Get(_.Connection.ProviderId))))
        {
            var name = connection.Connection.Name;
            switch (pollOf(connection.Connection.Id))
            {
                case {Polled: false}:
                    problems.Add($"{name}: not polled yet");
                    break;
                case {Error: { } error}:
                    problems.Add($"{name}: {error}");
                    break;
            }
        }

        return problems.Count > 0 ? problems : null;
    }

    static CodeAlertDto CodeAlert(SessionState state, CodeAlert alert) =>
        new(
            alert.Severity.ToString(),
            state.Connection(alert.ConnectionId)?.Connection.Name ?? "",
            alert.RepoName,
            alert.Number,
            alert.Rule,
            alert.Title,
            alert.Tool,
            alert.Url,
            alert.Created,
            alert.Message,
            alert.Path,
            alert.Line,
            AlertChips.Directory(state, alert));

    static PullRequestDto PullRequest(SessionState state, PullRequest pullRequest) =>
        new(
            pullRequest.Role.ToString(),
            state.Connection(pullRequest.ConnectionId)?.Connection.Name ?? "",
            pullRequest.RepoName,
            pullRequest.Number,
            pullRequest.Title,
            pullRequest.Url,
            pullRequest.Author,
            pullRequest.Draft,
            pullRequest.Checks.ToString(),
            pullRequest.Review.ToString(),
            pullRequest.Conflicts,
            pullRequest.HeadBranch,
            pullRequest.BaseBranch,
            pullRequest.Created,
            pullRequest.Updated,
            pullRequest.Modified,
            pullRequest.HeadRepository,
            LocalRepos.Find(state.LocalRepos, pullRequest));

    public static List<ConnectionDto> Connections(SessionState state) =>
        state.Connections
            .Select(_ => new ConnectionDto(
                _.Connection.Id,
                _.Connection.Name,
                ProviderDescriptors.Get(_.Connection.ProviderId).Name,
                _.Health.ToString(),
                _.Error,
                _.LastPolled,
                _.Pipelines.Length,
                _.BlockedBy.Length > 0 ? _.BlockedBy : null))
            .ToList();

    /// <summary>
    /// Counted as the header and the tray count, so the summary an assistant reads says what the
    /// window does.
    /// <para>
    /// The icon and the footer through the two parts of the screen that make them, not the screen:
    /// a whole one laid out every row, menu and form field for the sake of two values, on every
    /// summary a session or the status verb asked for.
    /// </para>
    /// </summary>
    public static SummaryDto Summary(SessionState state, DateTimeOffset now)
    {
        var counts = BuildCounts.Of(RowProjection.Pipelines(state));
        return new(
            state.Connections.Length,
            counts.Pipelines,
            counts.Failing,
            counts.Running,
            ScreenBuilder.Tray(state).Icon.ToString(),
            ScreenBuilder.Status(state, now),
            Connections(state),
            Held(state, now).Count());
    }
}
