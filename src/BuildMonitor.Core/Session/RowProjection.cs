/// <summary>
/// The one rule about which builds are rows and in what order. Every reader of a row index
/// goes through here, so the selection, the menu, the tray and the screen agree.
/// <para>
/// One list across every connection: grouping by connection split what needs attention into as
/// many lists as there were services. Passing builds of one project, or of one prefix named in
/// <see cref="Settings.GroupPrefixes"/>, share a closed group instead,
/// where its most recent member would have been, because a repository with a handful of passing
/// workflows otherwise buries the red and running rows under ones that need nothing. A failure is
/// never grouped: each one wants reading, and a group is a line that hides its members. The most
/// recent passes, as many as <see cref="Settings.RecentPasses"/> says, keep a row of their own too,
/// since a pass that folded the moment it went green left no sign of what had just passed.
/// </para>
/// <para>
/// The running and queued runs of one push share a run set the same way, where the first of them
/// would have been: a pull request with a workflow per check took a row each, every one naming
/// the same repository and branch, and pushed everything else off the screen. A run leaves the set
/// as it finishes, a failure for its own row and a pass for its repository's group, and the set's
/// row counts both.
/// </para>
/// <para>
/// A push whose every run passed comes back together, and takes one of the recent passes' rows for
/// all of its runs rather than one each: a pull request with a workflow per check went green as
/// that many passes, which took every one of those rows and pushed the passes of everything else
/// into their groups. Once newer passes take its place, its runs go to their repository's group as
/// any pass does, since a finished push is only worth a row of its own while it is recent.
/// </para>
/// <para>
/// The last projection is handed back while a state holds the same instances of what it reads. A
/// poll projected the rows before and after it to keep the selection, and the screen then projected
/// them again, each a sort and a grouping of every build. The state before a poll is the one the
/// screen last drew, and the state a transition returns differs from the one it projected only in
/// what a projection does not read. Compared by reference, the state being immutable, and swapped
/// whole, so a reader on another thread at worst projects again.
/// </para>
/// </summary>
static class RowProjection
{
    static SortedBuilds? lastBuilds;
    static ProjectedRows? lastRows;

    public static ImmutableArray<Row> Rows(SessionState state) =>
        Rows(state, Pipelines(state));

    /// <summary>
    /// The rows from <paramref name="pipelines"/>, which is this state's <see cref="Pipelines"/>,
    /// for a caller that has them already. Sorting them is most of the time a projection takes,
    /// and a screen rebuild used to take it three times, four with a filter typed.
    /// </summary>
    public static ImmutableArray<Row> Rows(SessionState state, ImmutableArray<PipelineBuilds> pipelines) =>
        Projected(state, pipelines).Rows;

    /// <summary>
    /// The rows with what they were projected from, for a caller that keeps something read from
    /// them for as long as they stand.
    /// </summary>
    public static ProjectedRows Projected(SessionState state, ImmutableArray<PipelineBuilds> pipelines)
    {
        if (lastRows is { } last &&
            last.IsFor(state, pipelines))
        {
            return last;
        }

        var projected = new ProjectedRows(pipelines, state.Settings.Connections, state.Settings.OpenGroups, state.Search, state.Settings.GroupPrefixes, state.Settings.GroupByOrg, state.Settings.RecentPasses, Project(state, pipelines));
        lastRows = projected;
        return projected;
    }

    static ImmutableArray<Row> Project(SessionState state, ImmutableArray<PipelineBuilds> pipelines)
    {
        // Narrowed before grouping, so a group holds only the members that match: a closed group
        // left whole would hide the one build the filter was typed to find.
        var search = state.Search.Trim();
        var sorted = Sorted(state);
        var builds = sorted.Sorted;
        if (search.Length > 0)
        {
            builds = [..builds.Where(_ => Matches(_, search))];
        }

        // What each pipeline's own run folds away, for its hover. By reference, since two runs can
        // be equal as records.
        var folded = new Dictionary<Build, ImmutableArray<FoldedBranch>>(ReferenceEqualityComparer.Instance);
        // And what each queued one waits on, which few pipelines have at any moment.
        var blockers = new Dictionary<Build, Build>(ReferenceEqualityComparer.Instance);
        foreach (var pipeline in pipelines)
        {
            if (pipeline.Head is { } head)
            {
                folded[head] = pipeline.Folded;
                if (pipeline.Blocker is { } blocker)
                {
                    blockers[head] = blocker;
                }
            }
        }

        var connections = state.Settings.Connections.ToDictionary(_ => _.Id);
        // Each build's group id once, and a key only for a group's row. Making a key for every
        // passing build at every step cost each of them a handful of strings a projection.
        var prefixes = state.Settings.GroupPrefixes;
        var byOrg = state.Settings.GroupByOrg;
        var ids = new string?[builds.Length];
        var sharing = new Dictionary<string, List<Build>>();
        // The builds are newest first within their status, so the first passes met are the most
        // recent, and those keep a row of their own, a passed push one for all of its runs.
        var ungrouped = state.Settings.RecentPasses;
        var passedPushes = PassedPushes(sorted.Sorted, pipelines, sorted.Withheld, ungrouped);
        var kept = new HashSet<string>();
        for (var index = 0; index < builds.Length; index++)
        {
            var build = builds[index];
            var id = KeptPush(build, passedPushes, kept, ref ungrouped);
            if (id is null)
            {
                if (ungrouped > 0 &&
                    build.Status == BuildStatus.Succeeded)
                {
                    ungrouped--;
                    continue;
                }

                id = GroupKey.RunSetOf(build) ?? GroupKey.IdOf(build, prefixes, byOrg);
                if (id is null)
                {
                    continue;
                }
            }

            ids[index] = id;
            if (!sharing.TryGetValue(id, out var sharers))
            {
                sharers = [];
                sharing[id] = sharers;
            }

            sharers.Add(build);
        }

        var groups = new Dictionary<string, ImmutableArray<Build>>();
        foreach (var (id, sharers) in sharing)
        {
            if (sharers.Count > 1)
            {
                groups[id] = ByRepository(sharers);
            }
        }

        var rows = ImmutableArray.CreateBuilder<Row>();
        var added = new HashSet<string>();
        // Only once a run set needs it: most projections have none.
        Dictionary<string, (int Passed, int Failed)>? finished = null;
        for (var index = 0; index < builds.Length; index++)
        {
            var build = builds[index];
            // A group of one saves nothing and hides that build's links.
            if (ids[index] is not { } id ||
                !groups.TryGetValue(id, out var members))
            {
                rows.Add(new(RowKind.Build, connections[build.ConnectionId], build, null, false, [], FoldedOf(folded, build), Blocker: blockers.GetValueOrDefault(build)));
                continue;
            }

            if (!added.Add(id))
            {
                continue;
            }

            GroupKey key;
            var (passed, failed) = (0, 0);
            if (id.StartsWith(GroupKey.RunSetPrefix, StringComparison.Ordinal))
            {
                key = new(build.ShortRepoName(), id);
                finished ??= Finished(pipelines);
                finished.TryGetValue(id, out var tally);
                (passed, failed) = tally;
            }
            else
            {
                key = GroupKey.Name(members, prefixes, byOrg);
            }

            var expanded = IsExpanded(state, key);
            rows.Add(new(RowKind.Group, null, null, key, expanded, members, [], Passed: passed, Failed: failed));
            if (!expanded)
            {
                continue;
            }

            var fullNames = SharesItsName(members, key.Project);
            string? above = null;
            foreach (var member in members)
            {
                var namedAbove = string.Equals(above, member.RepoName, StringComparison.OrdinalIgnoreCase);
                rows.Add(new(RowKind.Member, connections[member.ConnectionId], member, key, false, [], FoldedOf(folded, member), namedAbove, FullName: fullNames));
                above = member.RepoName;
            }
        }

        return rows.ToImmutable();
    }

    /// <summary>
    /// Whether two of a group's members named as the group is are of different repositories, as
    /// VerifyTests/Verify and a fork's Verify are, so a cell left blank under the group's name could
    /// not say which. A name with no owner in it is taken as the one the others name, since one
    /// project watched on a service that names only the repository is what grouping by the short
    /// name is for.
    /// </summary>
    static bool SharesItsName(ImmutableArray<Build> members, string project)
    {
        string? owned = null;
        foreach (var member in members)
        {
            var name = member.RepoName;
            if (!name.Contains('/') ||
                !BuildExtensions.ShortRepoName(name.AsSpan()).Equals(project, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (owned is null)
            {
                owned = name;
                continue;
            }

            if (!string.Equals(owned, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// A repository's pipelines together, in the order its most recent one came, so under a prefix
    /// group each repository is named once, on the first of its rows. Most groups are one
    /// repository's workflows, which are together as they stand.
    /// </summary>
    static ImmutableArray<Build> ByRepository(List<Build> builds)
    {
        var together = true;
        foreach (var build in builds)
        {
            if (!string.Equals(build.RepoName, builds[0].RepoName, StringComparison.OrdinalIgnoreCase))
            {
                together = false;
                break;
            }
        }

        if (together)
        {
            return [..builds];
        }

        return
        [
            ..builds
                .GroupBy(_ => _.RepoName, StringComparer.OrdinalIgnoreCase)
                .SelectMany(_ => _)
        ];
    }

    /// <summary>
    /// The pushes whose every run has passed and which more than one row shows, by the parts of
    /// <see cref="GroupKey.PushOf"/>, so a build is looked up without making its id. A run with no
    /// row counts too: a push with a run that failed on a branch since gone, or that was cancelled,
    /// did not pass, and one green row would say it had. None where no pass keeps a row of its own,
    /// since a passed push is held together only as one of those. From every row's build rather
    /// than those the filter box matches, so typing does not change which pushes passed. A run a
    /// deferral hides, in <paramref name="withheld"/>, still failed.
    /// </summary>
    static HashSet<(string ConnectionId, string RepoName, string? Branch, string? Commit)> PassedPushes(ImmutableArray<Build> builds, ImmutableArray<PipelineBuilds> pipelines, ImmutableArray<Build> withheld, int recentPasses)
    {
        if (recentPasses == 0)
        {
            return [];
        }

        var passing = new Dictionary<(string ConnectionId, string RepoName, string? Branch, string? Commit), int>();
        foreach (var build in builds)
        {
            if (build is {Status: BuildStatus.Succeeded, CommitSha.Length: > 0})
            {
                var parts = PartsOf(build);
                passing[parts] = passing.GetValueOrDefault(parts) + 1;
            }
        }

        var pushes = new HashSet<(string ConnectionId, string RepoName, string? Branch, string? Commit)>();
        foreach (var (parts, rows) in passing)
        {
            if (rows > 1)
            {
                pushes.Add(parts);
            }
        }

        if (pushes.Count == 0)
        {
            return pushes;
        }

        // The head and lanes rather than Shown, whose iterator is an allocation a pipeline.
        foreach (var pipeline in pipelines)
        {
            if (pipeline.Head is {Status: not BuildStatus.Succeeded} head)
            {
                pushes.Remove(PartsOf(head));
            }

            foreach (var lane in pipeline.Lanes)
            {
                pushes.Remove(PartsOf(lane));
            }

            foreach (var folded in pipeline.Folded)
            {
                if (folded.Build.Status != BuildStatus.Succeeded)
                {
                    pushes.Remove(PartsOf(folded.Build));
                }
            }
        }

        foreach (var build in withheld)
        {
            if (build.Status != BuildStatus.Succeeded)
            {
                pushes.Remove(PartsOf(build));
            }
        }

        return pushes;
    }

    /// <summary>
    /// The push of a passing build that keeps one of the recent passes' rows for all of its runs,
    /// or null for any other build. The first of its runs met takes the row, while one is left, and
    /// the rest join it; met once none is left, its runs go to their group as any pass would.
    /// </summary>
    static string? KeptPush(Build build, HashSet<(string ConnectionId, string RepoName, string? Branch, string? Commit)> passedPushes, HashSet<string> kept, ref int ungrouped)
    {
        if (passedPushes.Count == 0 ||
            build.Status != BuildStatus.Succeeded ||
            !passedPushes.Contains(PartsOf(build)))
        {
            return null;
        }

        var push = GroupKey.PushOf(build)!;
        if (kept.Contains(push))
        {
            return push;
        }

        if (ungrouped == 0)
        {
            return null;
        }

        ungrouped--;
        kept.Add(push);
        return push;
    }

    /// <summary>
    /// What <see cref="GroupKey.PushOf"/> names a push by, as parts rather than the id it builds,
    /// which is two strings a build. Compared as given rather than ignoring case: one service names
    /// the runs of one push alike.
    /// </summary>
    static (string ConnectionId, string RepoName, string? Branch, string? Commit) PartsOf(Build build) =>
        (build.ConnectionId, build.RepoName, build.Branch, build.CommitSha);

    /// <summary>
    /// How many runs of each push have passed and failed, by <see cref="GroupKey.PushOf"/>,
    /// for the run set still running at it. From the pipelines rather than the rows, since a pull
    /// request's passed runs fold away and get none, and before the filter box narrows anything,
    /// so a set's count does not drop while a filter is typed.
    /// </summary>
    static Dictionary<string, (int Passed, int Failed)> Finished(ImmutableArray<PipelineBuilds> pipelines)
    {
        var finished = new Dictionary<string, (int Passed, int Failed)>();
        foreach (var pipeline in pipelines)
        {
            foreach (var build in pipeline.Shown.Concat(pipeline.Folded.Select(_ => _.Build)))
            {
                if (build.Status is not (BuildStatus.Succeeded or BuildStatus.Failed) ||
                    GroupKey.PushOf(build) is not { } id)
                {
                    continue;
                }

                finished.TryGetValue(id, out var tally);
                if (build.Status == BuildStatus.Succeeded)
                {
                    tally.Passed++;
                }
                else
                {
                    tally.Failed++;
                }

                finished[id] = tally;
            }
        }

        return finished;
    }

    static ImmutableArray<FoldedBranch> FoldedOf(Dictionary<Build, ImmutableArray<FoldedBranch>> folded, Build build)
    {
        if (folded.TryGetValue(build, out var branches))
        {
            return branches;
        }

        return [];
    }

    /// <summary>
    /// A group is closed until someone opens it, and <see cref="Settings.OpenGroups"/> holds the
    /// ones they did.
    /// </summary>
    public static bool IsExpanded(SessionState state, GroupKey key) =>
        state.Settings.OpenGroups.Contains(key.Id);

    /// <summary>
    /// Whether the build's organisation, project, pipeline or branch contains the text, ignoring
    /// case. A row names only the short repository, so without the organisation there was no way to
    /// narrow the list to one owner's. It is the one <see cref="GroupKey.Org"/> names a group after
    /// rather than the front of the full repository name, so an Azure DevOps project, which that
    /// name leaves out, is matched too. The branch by the short name a row shows: a Dependabot
    /// branch's full name kept every update in an ecosystem, on rows showing nothing that matched.
    /// </summary>
    public static bool Matches(Build build, string search) =>
        search.Length == 0 ||
        GroupKey.Org(build)
            .Contains(search, StringComparison.OrdinalIgnoreCase) ||
        BuildExtensions.ShortRepoName(build.RepoName.AsSpan())
            .Contains(search, StringComparison.OrdinalIgnoreCase) ||
        build.PipelineName
            .Contains(search, StringComparison.OrdinalIgnoreCase) ||
        build.ShortBranchName()
            .Contains(search, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Every connection's builds that get a row, each sorted by its own status: running, queued,
    /// failed, then the rest by age. A pipeline's other branches sort among the rest rather than
    /// under their pipeline's own run, which put a failed pull request under a green main, and a
    /// green main up among the running rows. Not narrowed by the filter box, so the tray, the
    /// header's counts and the MCP tools still describe everything watched while a filter is typed.
    /// </summary>
    public static ImmutableArray<Build> Builds(SessionState state) =>
        Sorted(state).Sorted;

    /// <summary>
    /// Every connection's pipelines: filtered, reduced to the runs worth a row, and sorted so what
    /// is happening now sits at the top.
    /// </summary>
    public static ImmutableArray<PipelineBuilds> Pipelines(SessionState state) =>
        Sorted(state).Pipelines;

    static SortedBuilds Sorted(SessionState state)
    {
        if (lastBuilds is { } last &&
            last.IsFor(state))
        {
            return last;
        }

        var withheld = new List<Build>();
        var pipelines = Sort(state, withheld);
        ImmutableArray<Build> builds =
        [
            ..pipelines
                .SelectMany(_ => _.Shown)
                .OrderBy(_ => _.Rank())
                .ThenByDescending(_ => _.Ordering ?? DateTimeOffset.MinValue)
                .ThenBy(_ => _.PipelineName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(_ => _, Build.ByKey)
        ];
        var sorted = SortedBuilds.Of(state, pipelines, builds, [.. withheld]);
        lastBuilds = sorted;
        return sorted;
    }

    /// <summary>
    /// By each pipeline's own run, for the readers that walk pipelines rather than rows. What a
    /// deferral took out goes to <paramref name="withheld"/>.
    /// </summary>
    static ImmutableArray<PipelineBuilds> Sort(SessionState state, List<Build> withheld)
    {
        var askable = BranchHosts.Askable(state.Connections.Select(_ => _.Connection));
        var selected = new List<PipelineBuilds>();
        foreach (var connection in state.Connections)
        {
            Select(state, connection.Connection.Id, askable, selected, withheld);
        }

        return
        [
            ..selected
                .Select(_ => (Pipeline: _, Lead: Lead(_)))
                .OrderBy(_ => _.Lead.Rank())
                .ThenByDescending(_ => _.Lead.Ordering ?? DateTimeOffset.MinValue)
                .ThenBy(_ => _.Lead.PipelineName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(_ => _.Lead, Build.ByKey)
                .Select(_ => _.Pipeline)
        ];
    }

    /// <summary>
    /// The row a pipeline sorts by: its own run, or, where a deferral hid that, the first lane,
    /// which names the pipeline in its place.
    /// </summary>
    static Build Lead(PipelineBuilds pipeline) =>
        pipeline.Head ?? pipeline.Lanes[0];

    /// <summary>
    /// A deferral drops a row after the selection rather than before it: dropped first, the run
    /// before the failure would take the row, and a green row would say the pipeline passed. A
    /// deferred lane goes on its own, and a pipeline goes only once nothing of it is left.
    /// <para>
    /// What it drops is kept in <paramref name="withheld"/>, the other branches a dropped pipeline
    /// folded with it, for <see cref="PassedPushes"/>: a push whose failure was deferred has not
    /// passed, and with that run gone from every pipeline, its passes made one green row that said
    /// it had.
    /// </para>
    /// </summary>
    static void Select(SessionState state, string connectionId, Func<Build, bool> askable, List<PipelineBuilds> selected, List<Build> withheld)
    {
        var deferrals = state.Settings.Deferrals;
        foreach (var pipeline in Selection(state, connectionId, askable))
        {
            if (deferrals.Length == 0)
            {
                selected.Add(pipeline);
                continue;
            }

            var head = pipeline.Head;
            if (head is not null &&
                Deferrals.Hides(deferrals, head))
            {
                withheld.Add(head);
                head = null;
            }

            var lanes = pipeline.Lanes;
            var hidLane = false;
            foreach (var lane in pipeline.Lanes)
            {
                if (Deferrals.Hides(deferrals, lane))
                {
                    withheld.Add(lane);
                    hidLane = true;
                }
            }

            if (hidLane)
            {
                lanes = lanes.RemoveAll(_ => Deferrals.Hides(deferrals, _));
            }

            if (head is null &&
                lanes.Length == 0)
            {
                withheld.AddRange(pipeline.Folded.Select(_ => _.Build));
                continue;
            }

            if (ReferenceEquals(head, pipeline.Head) &&
                lanes == pipeline.Lanes)
            {
                selected.Add(pipeline);
                continue;
            }

            selected.Add(pipeline with
            {
                Head = head,
                Lanes = lanes
            });
        }
    }

    /// <summary>
    /// Every connection's pipelines before a deferral drops any, for what must hold whether or not
    /// a row is shown. A pipeline whose own failure was deferred and whose failed branches had all
    /// folded went from <see cref="Pipelines"/>, its folded branches with it, so the answers that
    /// folded them were dropped as no longer failing, and the rows came back until asked again.
    /// </summary>
    public static IEnumerable<PipelineBuilds> Undeferred(SessionState state)
    {
        var askable = BranchHosts.Askable(state.Connections.Select(_ => _.Connection));
        return state.Connections.SelectMany(_ => Selection(state, _.Connection.Id, askable));
    }

    static ImmutableArray<PipelineBuilds> Selection(SessionState state, string connectionId, Func<Build, bool> askable) =>
        BuildSelection.Select(
            Filters.Apply(state.Settings.Filters, state.Builds.Where(_ => _.ConnectionId == connectionId)),
            state.Settings.ShowOtherBranches,
            state.Verdicts,
            askable);
}
