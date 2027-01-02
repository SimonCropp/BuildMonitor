/// <summary>
/// Projects a <see cref="SessionState"/> into the frame to draw. Pure, and the owner of every
/// composed string: what a row says, what the header counts, what the tray offers. The clock
/// is a parameter so the snapshots are the same every day.
/// </summary>
static class ScreenBuilder
{
    /// <summary>
    /// Border, title, separator, separator, footer, border: the lines around the body.
    /// </summary>
    public const int Chrome = 6;

    public const string Title = "BuildMonitor";

    public static Screen Build(SessionState state, DateTimeOffset now)
    {
        // Once for the tray, the rows and the columns, each of which used to sort every build itself.
        var pipelines = RowProjection.Pipelines(state);
        // Once for the header and the tray, each of which used to count every pipeline itself.
        var counts = BuildCounts.Of(pipelines);
        var tray = Tray(state, pipelines, counts);
        if (state.Page != Page.Builds)
        {
            return FormScreen(state, now, tray, Status(state, now, ""));
        }

        // Once for the rows drawn as selected and the footer's count of them, each of which used to
        // match every key picked out against every row itself.
        var marked = MonitorSession.Marked(state);
        var markedPullRequests = MonitorSession.MarkedPullRequests(state);
        var picked = marked.Length;
        if (state.ActivePane == Pane.PullRequests)
        {
            picked = markedPullRequests.Length;
        }

        var status = Status(state, now, Picked(state.ActivePane, picked));
        if (state.Hidden)
        {
            return WithPanes(state, now, HiddenScreen(state, now, counts, tray, status), markedPullRequests, hidden: true);
        }

        return WithPanes(state, now, BuildsScreen(state, now, pipelines, counts, tray, status, marked), markedPullRequests, hidden: false);
    }

    /// <summary>
    /// The builds page with its second list, where it has one. Left as it was where it holds the
    /// builds alone, so a head that predates the second list draws exactly what it always did.
    /// </summary>
    static Screen WithPanes(SessionState state, DateTimeOffset now, Screen screen, ImmutableArray<PullRequest> marked, bool hidden)
    {
        var arrangement = Panes.Arrangement(state);
        if (arrangement == PaneArrangement.Single)
        {
            return screen;
        }

        var pullRequests = PullRequestScreen.Page(state, now, marked, hidden);
        return screen with
        {
            Panes = PullRequestScreen.Layout(state, arrangement, screen.Builds!, pullRequests),
            PullRequests = pullRequests,
            Menu = screen.Menu ?? PullRequestScreen.Menu(state, pullRequests)
        };
    }

    /// <summary>
    /// The builds page without its rows while the window is hidden. No one sees them, and the tray
    /// and the notification, all that is read meanwhile, need none, yet every poll composed and
    /// sized each row of a large account. Showing the window changes the state, which rebuilds the
    /// page whole.
    /// </summary>
    static Screen HiddenScreen(SessionState state, DateTimeOffset now, BuildCounts counts, TrayModel tray, string status) =>
        new(
            Title,
            Page.Builds,
            new(Header(state, counts), [], 0, 0, -1, counts.Failing, counts.Running, [], [], [], false, state.Search, SearchTooltip, ""),
            null,
            Buttons(state),
            status,
            StatusTooltip(state, now),
            tray,
            state.Columns,
            state.Rows,
            null,
            state.Notification,
            state.Settings.Theme);

    static Screen BuildsScreen(SessionState state, DateTimeOffset now, ImmutableArray<PipelineBuilds> pipelines, BuildCounts counts, TrayModel tray, string status, ImmutableArray<Build> marked)
    {
        var columns = Columns(state, pipelines);
        var rows = columns.Projected.Rows;
        var body = MonitorSession.BodyRows(state);
        var top = Math.Clamp(state.ScrollTop, 0, Math.Max(0, rows.Length - body));
        var visible = rows.Skip(top).Take(body).ToList();
        var composed = new List<BuildRow>(visible.Count);
        // Every row picked out together draws as selected, which is all a head needs to show them:
        // the flag it already draws, rather than a second kind of highlight each head has to learn.
        HashSet<string>? keys = null;
        if (!marked.IsEmpty)
        {
            keys = marked.Select(_ => _.Key).ToHashSet(StringComparer.Ordinal);
        }

        for (var index = 0; index < visible.Count; index++)
        {
            var drawn = keys is null
                ? top + index == state.SelectedRow
                : visible[index].Build is { } build && keys.Contains(build.Key);
            composed.Add(Compose(state, visible[index], drawn, now, columns.Authors, columns.Siblings));
        }

        var selected = state.SelectedRow >= top && state.SelectedRow < top + visible.Count
            ? state.SelectedRow - top
            : -1;
        MenuOverlay? menu = null;
        if (state.Menu is {Pane: Pane.Builds} open &&
            open.Row >= top &&
            open.Row < top + visible.Count)
        {
            menu = new(open.Row - top, open.Items.Select(_ => new MenuEntry(_.Label, _.SeparatorAbove)).ToList(), open.Overflow);
        }

        var loading = Loading(state, rows.Length);
        return new(
            Title,
            Page.Builds,
            new(Header(state, counts), composed, top, rows.Length, selected, counts.Failing, counts.Running, columns.Names, columns.GroupNames, columns.Details, loading, state.Search, SearchTooltip, Empty(state, rows.Length, loading), columns.AuthorNames, columns.MemberNames, columns.MarkedGroupNames, columns.MarkedDetails, columns.Marks.Name, columns.Marks.Detail, columns.Marks.Provider),
            null,
            Buttons(state),
            status,
            StatusTooltip(state, now),
            tray,
            state.Columns,
            state.Rows,
            menu,
            state.Notification,
            state.Settings.Theme);
    }

    static PageColumns? lastColumns;

    /// <summary>
    /// What the page reads of every row, handed back while the state holds the same instances of
    /// what the rows are projected from, as <see cref="RowProjection"/> hands back the rows. The
    /// clock rebuilds the screen every second the window is open, and none of this reads the clock,
    /// yet each rebuild composed the first two cells of every row of a large account to size the
    /// columns, and with a filter typed projected the rows twice over to do it. Swapped whole, so a
    /// reader on another thread at worst reads them again.
    /// </summary>
    static PageColumns Columns(SessionState state, ImmutableArray<PipelineBuilds> pipelines)
    {
        if (lastColumns is { } last &&
            last.Projected.IsFor(state, pipelines))
        {
            return last;
        }

        var projected = RowProjection.Projected(state, pipelines);
        // Across every build rather than the visible rows, so a name does not grow and shrink
        // while scrolling past someone who shares it. Lanes too: a lane names who started it.
        var shown = RowProjection.Builds(state);
        var authors = AuthorNames.Of(shown.Select(_ => _.Author));
        var siblings = SiblingPipelines(shown);
        var sized = Sized(state, pipelines, projected.Rows);
        var (details, markedDetails) = Details(sized, siblings);
        var columns = new PageColumns(
            projected,
            authors,
            siblings,
            Names(sized, RowKind.Build),
            Names(sized, RowKind.Group),
            details,
            authors.Values.Distinct().ToList(),
            Names(sized, RowKind.Member),
            Names(sized, RowKind.Group, marked: true),
            markedDetails,
            Marks(sized));
        lastColumns = columns;
        return columns;
    }

    /// <summary>
    /// No rows because a connection has not finished its first poll, which for a large account
    /// takes a while, rather than because there is nothing to show: the empty page said the latter.
    /// Only the first poll counts, so an account with no builds does not flash a spinner on every
    /// later poll, and a connection that is failing says so in the footer instead.
    /// </summary>
    static bool Loading(SessionState state, int rows) =>
        rows == 0 &&
        state.Connections
            .Any(_ => _.LastPolled is null &&
                      _.Health is ConnectionHealth.Unpolled or ConnectionHealth.Polling);

    /// <summary>
    /// What the body says with no rows. With no connections nothing could fill it, so it says what
    /// will, above the footer's Add connection. A filter that matches nothing says so, or the list
    /// would look emptied by something else; a first poll still out is said first, since the rows it
    /// brings may match.
    /// </summary>
    static string Empty(SessionState state, int rows, bool loading)
    {
        if (rows > 0)
        {
            return "";
        }

        if (state.Connections.Length == 0)
        {
            return "Add a connection to start watching builds.";
        }

        if (loading)
        {
            return "Loading builds";
        }

        var search = state.Search.Trim();
        if (search.Length > 0)
        {
            return $"No builds match \"{search}\"";
        }

        return "Nothing to show yet.";
    }

    /// <summary>
    /// The rows the columns are sized from: those shown and, while a filter is typed, every row it
    /// could show, so the columns hold still rather than jumping with each letter. The rows shown
    /// stay in, because a build the filter lifts out of its closed group was never measured there.
    /// </summary>
    static ImmutableArray<Row> Sized(SessionState state, ImmutableArray<PipelineBuilds> pipelines, ImmutableArray<Row> rows)
    {
        if (state.Search.Length == 0)
        {
            return rows;
        }

        // The filter box does not narrow the pipelines, so the ones already sorted serve here too.
        return
        [
            .. RowProjection.Rows(state with
            {
                Search = ""
            }, pipelines),
            .. rows
        ];
    }

    /// <summary>
    /// The distinct first cells a column of that kind is sized from. A member is measured with the
    /// builds rather than the groups: its cell is drawn like a build's, and under a prefix group it
    /// holds a repository name the column has to have room for. The members are also given on
    /// their own, and the groups that carry a mark, for a head that sizes each cell as it is drawn.
    /// </summary>
    static List<string> Names(ImmutableArray<Row> rows, RowKind kind, bool marked = false)
    {
        var names = new List<string>();
        var seen = new HashSet<string>().GetAlternateLookup<CharSpan>();
        foreach (var row in rows)
        {
            if (row.Kind != kind &&
                !(kind == RowKind.Build && row.Kind == RowKind.Member))
            {
                continue;
            }

            if (marked &&
                GroupMarkOf(row).Length == 0)
            {
                continue;
            }

            // As NameOf says it, without copying a build's name out of its repository's.
            if (row is {Kind: RowKind.Build, Build: { } build})
            {
                AddDistinct(seen, names, BuildExtensions.ShortRepoName(build.RepoName.AsSpan()));
                continue;
            }

            AddDistinct(seen, names, NameOf(row));
        }

        return names;
    }

    /// <summary>
    /// Adds the text unless it is there already, in the order first seen, and makes it a string only
    /// then. The columns are sized from every row, and building each row's text only for the repeats
    /// to be dropped cost every row its strings on every rebuild.
    /// </summary>
    static void AddDistinct(HashSet<string>.AlternateLookup<CharSpan> seen, List<string> texts, CharSpan text)
    {
        if (seen.Add(text) &&
            seen.TryGetValue(text, out var added))
        {
            texts.Add(added);
        }
    }

    /// <summary>
    /// What a row's first cell says. One rule for the composed row and for the names the column is
    /// sized from, so the width can not be measured from text the row does not show.
    /// </summary>
    static string NameOf(Row row) =>
        row.Kind switch
        {
            RowKind.Group => row.Group!.Project,
            RowKind.Member => MemberName(row),
            _ => row.Build!.ShortRepoName()
        };

    /// <summary>
    /// A member's first cell is blank under a group named for its repository, since the row above
    /// already says it. Under a prefix group the members are repositories of their own, so each
    /// names itself: a column of pipeline names said nothing about which repository ran which. Once:
    /// a repository's pipelines follow each other, and the name repeated down the column read as
    /// that many repositories. Where the group's name is that of two repositories, a project and a
    /// fork of it, each names itself in full, as <see cref="Row.FullName"/> says.
    /// </summary>
    static string MemberName(Row row)
    {
        if (row.NamedAbove)
        {
            return "";
        }

        var build = row.Build!;
        var project = build.ShortRepoName();
        if (string.Equals(project, row.Group!.Project, StringComparison.OrdinalIgnoreCase))
        {
            if (row.FullName)
            {
                return build.RepoName;
            }

            return "";
        }

        return WithoutGroup(project, row.Group.Project);
    }

    /// <summary>
    /// The member's name less the group's at its start, since the row above already says it: under
    /// Ministers, MinistersUI read as the group's name a second time down the column before the part
    /// that told the members apart. Matched ignoring case, spaces and periods, so "Ministers Web",
    /// MInistersManager and NServiceBus.Community.Validation under NServiceBusCommunity lose it too. A name that would be left empty, or that the
    /// group's name does not start, stays whole.
    /// </summary>
    static string WithoutGroup(string project, string group)
    {
        var index = GroupKey.MatchedLength(project, group);
        if (index < 0)
        {
            return project;
        }

        var rest = project.AsSpan(index).TrimStart(" .-_");
        if (rest.Length == 0)
        {
            return project;
        }

        return rest.ToString();
    }

    /// <summary>
    /// What a click on a row's first cell opens. A row that <see cref="BuildExtensions.LeadsWithRun"/>
    /// opens the run: it is the reason the row is being read, or, where the build has no repository,
    /// the only thing the cell could open. Any other row leads with the repository, which is what
    /// its cell names.
    /// <para>
    /// The name is the repository's either way. It is the run's title as much as the project's,
    /// and a row that renamed its first cell by status would be unreadable as a column.
    /// </para>
    /// </summary>
    static ChipKind NameLinkOf(Row row)
    {
        // A member that names its own repository opens it like any other row: under a prefix group
        // the name is the only thing saying which repository ran the pipeline beside it, and plain
        // text there made the same build read as less than it does outside the group. A member
        // whose cell is blank has nothing to open, and the group's row above carries the link.
        if (row.Build is not { } build ||
            NameOf(row).Length == 0)
        {
            return ChipKind.None;
        }

        if (build.LeadsWithRun())
        {
            return ChipKind.Build;
        }

        return ChipKind.Repo;
    }

    /// <summary>
    /// The mark before a row's first cell: the service that ran the build where the cell opens the
    /// run, and the host of the source where it opens the repository. Nothing before a blank cell,
    /// which is a member under a group named for its repository: a mark there would only say what
    /// the row above already does, and nothing where the cell opens a repository on a host there is
    /// no mark for, since the only logo to hand there would be the wrong one.
    /// </summary>
    static string NameIconOf(Row row, ProviderDescriptor descriptor)
    {
        if (row.Build is not { } build ||
            NameOf(row).Length == 0)
        {
            return "";
        }

        if (build.LeadsWithRun())
        {
            return ProviderMarks.Run(descriptor.Id, build.Status);
        }

        return RepoHosts.MarkOf(build.RepoUrl);
    }

    /// <summary>
    /// The mark leading the second cell: whichever of the two the first cell did not take.
    /// </summary>
    static (string Icon, ChipKind Link) DetailIconOf(Row row, ProviderDescriptor descriptor)
    {
        if (row.Build is not { } build)
        {
            return ("", ChipKind.None);
        }

        if (build.LeadsWithRun())
        {
            // No mark for a host nothing here has one for, or for a build with no repository at
            // all, and then no link either: a link on a cell with no picture in it is a rectangle
            // of nothing that reports a click.
            if (RepoHosts.MarkOf(build.RepoUrl) is {Length: > 0} mark)
            {
                return (mark, ChipKind.Repo);
            }

            return ("", ChipKind.None);
        }

        return (ProviderMarks.Pipeline(descriptor.Id), ChipKind.Pipeline);
    }

    static bool NamedAfterProject(Build build) =>
        BuildExtensions.ShortRepoName(build.RepoName.AsSpan()).Equals(build.PipelineName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The mark before a group's name: the host of the repository its members share, and nothing
    /// for a group whose members do not share one. One rule for the composed row and for the
    /// groups the column is sized as carrying a mark.
    /// </summary>
    static string GroupMarkOf(Row row) =>
        RepoHosts.MarkOf(RowTooltips.Shared(row.Members));

    /// <summary>
    /// Whether any of the rows has a mark before its name, a mark leading its second cell, or a
    /// provider to name, by the rules the composed row is given them. Of every row the columns are
    /// sized from rather than of those in view, so the room a head reserves for each does not come
    /// and go while scrolling.
    /// </summary>
    static (bool Name, bool Detail, bool Provider) Marks(ImmutableArray<Row> rows)
    {
        var name = false;
        var detail = false;
        var provider = false;
        foreach (var row in rows)
        {
            if (name &&
                detail &&
                provider)
            {
                break;
            }

            if (row.Build is null)
            {
                name = name || GroupMarkOf(row).Length > 0;
                continue;
            }

            var descriptor = ProviderDescriptors.Get(row.Connection!.ProviderId);
            provider = true;
            name = name || NameIconOf(row, descriptor).Length > 0;
            detail = detail || DetailIconOf(row, descriptor).Icon.Length > 0;
        }

        return (name, detail, provider);
    }

    /// <summary>
    /// The distinct second cells, and those of them that carry the branch's mark, in one pass over
    /// the rows.
    /// </summary>
    static (List<string> Details, List<string> Marked) Details(ImmutableArray<Row> rows, IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> siblings)
    {
        var details = new List<string>();
        var marked = new List<string>();
        var seen = new HashSet<string>().GetAlternateLookup<CharSpan>();
        var seenMarked = new HashSet<string>();
        foreach (var row in rows)
        {
            AddDetail(seen, details, seenMarked, marked, row, siblings);
        }

        return (details, marked);
    }

    /// <summary>
    /// The text <see cref="DetailOf"/> gives the row, written on the stack rather than as runs that
    /// are then joined. Marked where it names a branch, which is the run DetailOf gives the mark.
    /// </summary>
    static void AddDetail(HashSet<string>.AlternateLookup<CharSpan> seen, List<string> details, HashSet<string> seenMarked, List<string> marked, Row row, IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> siblings)
    {
        var (pipeline, branch) = row.Build is null ? GroupDetailParts(row) : DetailParts(row, siblings);
        var separator = pipeline.Length > 0 && branch.Length > 0 ? " " : "";
        var length = pipeline.Length + separator.Length + branch.Length;
        var text = length <= 256 ? stackalloc char[length] : new char[length];
        text.TryWrite($"{pipeline}{separator}{branch}", out _);
        AddDistinct(seen, details, text);
        // The string already made for the text, rather than another of the same.
        if (branch.Length > 0 &&
            seen.TryGetValue(text, out var added) &&
            seenMarked.Add(added))
        {
            marked.Add(added);
        }
    }

    /// <summary>
    /// The pipeline and branch a build's second cell names, either empty when left out. The pipeline
    /// is left out only where the first cell is already showing that name, as it is on an AppVeyor
    /// row whose project is named after its repository, or on a member naming its own project under
    /// a group the server or a prefix made. A member with a blank first cell has nothing to repeat,
    /// so its pipeline stays: without it the row named its run nowhere a click could reach. A
    /// member's pipeline loses the group's name at its start as its project does, so under
    /// Legislation, LegislationUI - Security reads as UI - Security. Then it loses its project's
    /// name, so DataModel - Security under DataModel reads as Security, unless that would read the
    /// same as another pipeline of the repository.
    /// </summary>
    static (string Pipeline, string Branch) DetailParts(Row row, IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> siblings)
    {
        var build = row.Build!;
        // Under a run set the set's row names the branch, which every member shares.
        var branch = row.Group is {IsRunSet: true} ? "" : build.ShortBranchName();
        var named = NameOf(row).Length > 0;
        if (named &&
            NamedAfterProject(build))
        {
            return ("", branch);
        }

        var group = GroupOf(row);
        var (pipeline, shorter) = Label(build.PipelineName, build.ShortRepoName(), group);
        if (shorter is null)
        {
            return (pipeline, branch);
        }

        if (shorter.Length == 0)
        {
            // Named after its project: left out where the first cell says the project, as above.
            if (named)
            {
                return ("", branch);
            }

            return (pipeline, branch);
        }

        if (siblings.TryGetValue(SiblingKey(build), out var others) &&
            others.Any(_ => ReadsAs(_, build, group, shorter)))
        {
            return (pipeline, branch);
        }

        return (shorter, branch);
    }

    static string? GroupOf(Row row)
    {
        if (row.Kind == RowKind.Member)
        {
            return row.Group!.Project;
        }

        return null;
    }

    /// <summary>
    /// A pipeline's name less the group's at its start, and that less the project's, or null for the
    /// second where the project does not start it. The project is tried whole and, under a group, as
    /// its row shows it, so LegislationDataModel - Security and DataModel - Security both lose it.
    /// </summary>
    static (string Pipeline, string? Shorter) Label(string name, string project, string? group)
    {
        var pipeline = name;
        var shownProject = project;
        if (group is not null)
        {
            pipeline = WithoutGroup(name, group);
            shownProject = WithoutGroup(project, group);
        }

        var shorter = WithoutProject(name, project) ?? WithoutProject(pipeline, shownProject);
        return (pipeline, shorter);
    }

    /// <summary>
    /// The name less the project at its start, empty where that is all it is, or null where the
    /// project does not start it. Matched as <see cref="WithoutGroup"/> matches, and only where
    /// the project ends at a word: Api under a project named Ap is a word cut in half, not a prefix.
    /// </summary>
    static string? WithoutProject(string name, string project)
    {
        if (project.Length == 0)
        {
            return null;
        }

        var index = GroupKey.MatchedLength(name, project);
        if (index < 0)
        {
            return null;
        }

        var rest = name.AsSpan(index);
        if (rest.Length > 0 &&
            char.IsLower(rest[0]))
        {
            return null;
        }

        // TeamCity names a configuration "Verify / Package" and Azure DevOps a folder "Security\UI".
        return rest.TrimStart(" .-_/\\:").ToString();
    }

    /// <summary>
    /// Whether another pipeline of the build's repository would read as <paramref name="shorter"/>,
    /// shortened or not, which would leave two rows saying the same thing.
    /// </summary>
    static bool ReadsAs(string other, Build build, string? group, string shorter)
    {
        if (string.Equals(other, build.PipelineName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var (pipeline, otherShorter) = Label(other, build.ShortRepoName(), group);
        return string.Equals(pipeline, shorter, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(otherShorter, shorter, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The parts rather than a string of them, which was built for every build shown to group them
    /// and again for every row to look its repository up.
    /// </summary>
    static (string ConnectionId, string RepoName) SiblingKey(Build build) =>
        (build.ConnectionId, build.RepoName);

    /// <summary>
    /// The pipeline names of each repository among the builds shown, so a row can tell whether
    /// leaving its project's name out would read as one of the others.
    /// </summary>
    static IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> SiblingPipelines(ImmutableArray<Build> builds)
    {
        var siblings = new Dictionary<(string ConnectionId, string RepoName), List<string>>();
        foreach (var build in builds)
        {
            var key = SiblingKey(build);
            if (!siblings.TryGetValue(key, out var names))
            {
                names = [];
                siblings[key] = names;
            }

            if (!names.Contains(build.PipelineName, StringComparer.OrdinalIgnoreCase))
            {
                names.Add(build.PipelineName);
            }
        }

        return siblings;
    }

    /// <summary>
    /// A group's count, and for a run set the branch its push went to. A set counts what its push
    /// has done so far as well as what is still going, since the runs that finished have left it:
    /// "3 running" alone read as a push of three checks when twelve more had already passed. A push
    /// that passed whole is a set of passes, which its passed count already holds.
    /// </summary>
    static (string Count, string Branch) GroupDetailParts(Row row)
    {
        if (row.Group is not {IsRunSet: true})
        {
            return ($"{row.Members.Length} passing", "");
        }

        var running = row.Members.Count(_ => _.Status == BuildStatus.Running);
        var queued = row.Members.Count(_ => _.Status == BuildStatus.Queued);
        List<string> counts = [];
        AddCount(counts, running, "running");
        AddCount(counts, queued, "queued");
        AddCount(counts, row.Passed, "passed");
        AddCount(counts, row.Failed, "failed");
        return (string.Join(", ", counts), row.Members[0].ShortBranchName());
    }

    static void AddCount(List<string> counts, int count, string what)
    {
        if (count > 0)
        {
            counts.Add($"{count} {what}");
        }
    }

    /// <summary>
    /// What a row's second cell says, in runs, one rule for the row and for the details the column is
    /// sized from, as for <see cref="NameOf"/>. The pipeline links to the run and the branch to its
    /// page. A branch the provider gave no page is plain text, as a link that opened nothing would
    /// read as broken, but it keeps its mark: the mark is what says where the pipeline ends.
    /// </summary>
    static List<DetailSpan> DetailOf(Row row, IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> siblings)
    {
        var spans = new List<DetailSpan>();
        if (row.Build is not { } build)
        {
            var (count, setBranch) = GroupDetailParts(row);
            // A set's count stands where a build's pipeline does, which opens its run, and opens
            // the pull request its push is checking: the one page that says how every run went.
            var countLink = row.Group is {IsRunSet: true} && row.Members[0].PullRequestUrl is not null ? ChipKind.PullRequest : ChipKind.None;
            Append(spans, count, countLink);
            // The branch opens as a member's would: every member of a set shares it.
            Append(spans, setBranch, row.Members[0].BranchUrl is null ? ChipKind.None : ChipKind.Branch, DetailSpan.BranchIcon);
            return spans;
        }

        var (pipeline, branch) = DetailParts(row, siblings);
        // The run where the first cell did not take it, and the pipeline's own page where it did,
        // so that no part of a row repeats the one beside it. A row that leads with its run and
        // leaves the pipeline out, because the first cell already names it, has nothing left to
        // carry that page; it is the least of the four, and the run's own page links to it.
        Append(spans, pipeline, build.LeadsWithRun() ? ChipKind.Pipeline : ChipKind.Build);
        Append(spans, branch, build.BranchUrl is null ? ChipKind.None : ChipKind.Branch, DetailSpan.BranchIcon);
        return spans;
    }

    /// <summary>
    /// Adds a run after a space. Plain text joins the plain text before it, so a head draws no more
    /// runs than the links need, unless it carries an icon, which has to lead its own run.
    /// </summary>
    static void Append(List<DetailSpan> spans, string text, ChipKind link, string icon = "")
    {
        if (text.Length == 0)
        {
            return;
        }

        if (spans.Count > 0)
        {
            AppendPlain(spans, " ");
        }

        if (link == ChipKind.None &&
            icon.Length == 0)
        {
            AppendPlain(spans, text);
        }
        else
        {
            spans.Add(new(text, link, icon));
        }
    }

    static void AppendPlain(List<DetailSpan> spans, string text)
    {
        if (spans is [.., {Link: ChipKind.None, Icon: ""} last])
        {
            spans[^1] = last with
            {
                Text = last.Text + text
            };
            return;
        }

        spans.Add(new(text));
    }

    static string Header(SessionState state, BuildCounts counts)
    {
        if (state.Connections.Length == 0)
        {
            return "No connections";
        }

        return $"{Plural(counts.Pipelines, "pipeline")}, {counts.Failing} failing, {counts.Running} running";
    }

    static BuildRow Compose(SessionState state, Row row, bool selected, DateTimeOffset now, IReadOnlyDictionary<string, string> authors, IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> siblings)
    {
        if (row.Build is not { } build)
        {
            if (row.Group!.IsRunSet)
            {
                return ComposeRunSet(state, row, selected, now, authors, siblings);
            }

            return ComposeGroup(state, row, row.Group, selected, now, siblings);
        }

        // A queued run waiting on an older one shows that one's square, bar and countdown: "queued"
        // said nothing of what was running ahead of it, and every other part still names this run.
        var active = row.Blocker ?? build;
        var estimate = Estimator.Estimate(active, state.Medians);
        var (fraction, timing) = Progress.Compute(active, estimate, now);
        var author = build is {Author: not null} &&
                     authors.TryGetValue(build.Author.Trim(), out var shown)
            ? shown
            : "";
        var descriptor = ProviderDescriptors.Get(row.Connection!.ProviderId);
        var detailIcon = DetailIconOf(row, descriptor);
        return new(
            row.Kind,
            active.Status,
            NameOf(row),
            NameLinkOf(row),
            NameIconOf(row, descriptor),
            ChipKind.Build,
            DetailOf(row, siblings),
            detailIcon.Icon,
            detailIcon.Link,
            descriptor.Id,
            fraction,
            timing,
            selected,
            false,
            ChipsOf(state, row, build, descriptor, now),
            RowTooltips.Of(state, build, row.Folded, descriptor.Name, now, row.Blocker),
            author);
    }

    /// <summary>
    /// The row's chips, which act on its own run. Beside a blocker's bar a Cancel chip reads as
    /// cancelling the run counting down, so its hover names the queued run it cancels; the blocker
    /// is cancelled from the menu.
    /// </summary>
    static IReadOnlyList<RowChip> ChipsOf(SessionState state, Row row, Build build, ProviderDescriptor descriptor, DateTimeOffset now)
    {
        var assistant = Assistants.Resolve(state.Settings.TriageAssistant, state.InstalledAssistants);
        var chips = RowChips.Of(build, descriptor, state.LocalRepos, MonitorSession.IsTriaging(state, build), now.ToUnixTimeSeconds(), assistant, GitHubDesktop.CloneLink(state, build) is not null);
        if (row.Blocker is null)
        {
            return chips;
        }

        return
        [
            .. chips.Select(_ =>
            {
                if (_.Kind == ChipKind.Cancel)
                {
                    return new(
                        _.Kind,
                        _.Label,
                        $"Cancel the queued run {build.RunNumberLabel()} on {descriptor.Name}".Replace("  ", " "),
                        _.Icon,
                        _.Text);
                }

                return _;
            })
        ];
    }

    /// <summary>
    /// A group's own row: the project, then what a closed group would otherwise hide, how many
    /// builds it holds and how long since the latest. No links, and no chip that acts on a build:
    /// which member it would act on is ambiguous, so the group is opened first. The one exception
    /// is the checkout, when every member is the same one: a closed group would otherwise hide the
    /// folder button of rows that all name the same folder.
    /// </summary>
    static BuildRow ComposeGroup(SessionState state, Row row, GroupKey group, bool selected, DateTimeOffset now, IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> siblings)
    {
        var latest = row.Members.MaxBy(_ => _.Finished ?? _.Started ?? _.Queued ?? DateTimeOffset.MinValue)!;
        var (_, timing) = Progress.Compute(latest, null, now);
        var shared = LocalRepos.Shared(state.LocalRepos, row.Members);
        var repo = RowTooltips.Shared(row.Members);
        return new(
            RowKind.Group,
            // Only passes are grouped, so a group's square is always green.
            BuildStatus.Succeeded,
            NameOf(row),
            // A member's own first cell is blank, so this row is the only place the repository is
            // named. Without the link a group would hide the repository of every row inside it.
            repo is null ? ChipKind.None : ChipKind.Repo,
            GroupMarkOf(row),
            ChipKind.None,
            DetailOf(row, siblings),
            "",
            ChipKind.None,
            "",
            -1,
            timing,
            selected,
            row.Expanded,
            shared is null ? [] : [new(ChipKind.OpenDirectory, "Open dir", shared, "folder")],
            RowTooltips.OfGroup(group, row.Members, latest, now));
    }

    /// <summary>
    /// A run set's own row: the repository, what its push has running, queued and done, and its
    /// branch, then the bar and countdown of the run expected to finish last, which is when the
    /// push is done. Running blue while any member runs, so the set sorts and reads as what it
    /// holds, and green once every run passed, with how long ago the last of them finished. No chip
    /// that acts on a build, as on a group, but the pull request's, which every member shares, and
    /// the author only where every member was started by the same one, which a push always is.
    /// </summary>
    static BuildRow ComposeRunSet(SessionState state, Row row, bool selected, DateTimeOffset now, IReadOnlyDictionary<string, string> authors, IReadOnlyDictionary<(string ConnectionId, string RepoName), List<string>> siblings)
    {
        var status = RunSetStatus(row.Members);
        var last = status == BuildStatus.Succeeded ? LastFinished(row.Members) : Slowest(state, row.Members, now);
        var (fraction, timing) = Progress.Compute(last, Estimator.Estimate(last, state.Medians), now);
        var shared = LocalRepos.Shared(state.LocalRepos, row.Members);
        var repo = RowTooltips.Shared(row.Members);
        List<RowChip> chips = [];
        if (RowChips.PullRequestOf(row.Members[0]) is { } pullRequest)
        {
            chips.Add(pullRequest);
        }

        if (shared is not null)
        {
            chips.Add(new(ChipKind.OpenDirectory, "Open dir", shared, "folder"));
        }

        var author = "";
        if (row.Members[0].Author?.Trim() is { } first &&
            row.Members.All(_ => string.Equals(_.Author?.Trim(), first, StringComparison.Ordinal)) &&
            authors.TryGetValue(first, out var shown))
        {
            author = shown;
        }

        return new(
            RowKind.Group,
            status,
            NameOf(row),
            repo is null ? ChipKind.None : ChipKind.Repo,
            GroupMarkOf(row),
            ChipKind.None,
            DetailOf(row, siblings),
            "",
            ChipKind.None,
            // Every member is one connection's, since the push is keyed by it.
            ProviderDescriptors.Get(ProviderOf(state, row.Members[0])).Id,
            fraction,
            timing,
            selected,
            row.Expanded,
            chips,
            RowTooltips.OfRunSet(row, last, timing),
            author);
    }

    /// <summary>
    /// Running while any member runs, queued while any waits, and passed once none does, which only
    /// a push whose every run passed is.
    /// </summary>
    static BuildStatus RunSetStatus(ImmutableArray<Build> members)
    {
        if (members.Any(_ => _.Status == BuildStatus.Running))
        {
            return BuildStatus.Running;
        }

        if (members.Any(_ => _.Status == BuildStatus.Queued))
        {
            return BuildStatus.Queued;
        }

        return BuildStatus.Succeeded;
    }

    /// <summary>
    /// The member of a passed push that finished last, which is when the push passed.
    /// </summary>
    static Build LastFinished(ImmutableArray<Build> members) =>
        members.MaxBy(_ => _.Finished ?? _.Started ?? _.Queued ?? DateTimeOffset.MinValue)!;

    static string ProviderOf(SessionState state, Build build) =>
        state.Connection(build.ConnectionId)!.Connection.ProviderId;

    /// <summary>
    /// The member expected to finish last: the running one with the most time left by its
    /// estimate, or, where none has an estimate, the one that started first. A queued member only
    /// where nothing is running yet, as it has no bar to show.
    /// </summary>
    static Build Slowest(SessionState state, ImmutableArray<Build> members, DateTimeOffset now)
    {
        Build? slowest = null;
        var most = TimeSpan.MinValue;
        Build? earliest = null;
        foreach (var member in members)
        {
            if (member.Status != BuildStatus.Running)
            {
                continue;
            }

            var started = member.Started ?? member.Queued ?? now;
            if (earliest is null ||
                started < (earliest.Started ?? earliest.Queued ?? now))
            {
                earliest = member;
            }

            var remaining = member.Estimate?.Remaining;
            if (remaining is null &&
                Estimator.Estimate(member, state.Medians) is { } estimate)
            {
                remaining = estimate - (now - started);
            }

            if (remaining is { } left &&
                left > most)
            {
                most = left;
                slowest = member;
            }
        }

        return slowest ?? earliest ?? members[0];
    }


    /// <summary>
    /// What the filter box matches against. The box carries no label, so this is the only place
    /// that says the text is tried against four different parts of a row.
    /// </summary>
    const string SearchTooltip = "Filter by organisation, repository, pipeline or branch";

    /// <summary>
    /// Whatever the footer had to shorten, for a hover on it. The footer is one line beside the
    /// buttons and names only the first of what it found, and the error a connection carries is
    /// usually longer than the line, so what it is actually complaining about is the part that is
    /// cut off. Every line the footer counted with "(+2 more)" is here, or the count would point
    /// at nothing.
    /// <para>
    /// Empty where nothing is wrong and no poll is out: a tooltip repeating "Polled 5s ago" would
    /// pop over every hover of the footer without adding anything.
    /// </para>
    /// </summary>
    static string StatusTooltip(SessionState state, DateTimeOffset now)
    {
        var lines = Problems(state, now, answered: true);
        if (lines.Count == 0 ||
            OnlyBlocked(state, lines) is not null)
        {
            lines.AddRange(Polls(state, now));
        }

        if (lines.Count == 0)
        {
            return "";
        }

        // A line each, and each wrapped: a provider's error can be a paragraph of its own.
        return Tooltips.Wrap(string.Join('\n', lines));
    }

    /// <summary>
    /// Each connection that is not working, a line each. <paramref name="answered"/> adds what the
    /// service answered to a sign in required, for the tooltip: the footer's line has no room for
    /// it, and with neither saying it, a token that signs in but lacks a scope, which GitLab answers
    /// with a 403 naming the scope, looked the same as a dead one, and a new token of the same kind
    /// failed the same way.
    /// </summary>
    static List<string> Problems(SessionState state, DateTimeOffset now, bool answered = false) =>
    [
        .. MonitorSession.Unhealthy(state)
            .Select(_ =>
            {
                if (_.Health != ConnectionHealth.NeedsAuth)
                {
                    return $"{_.Connection.Name}: {_.Describe(now)}";
                }

                if (answered &&
                    _.Error is {Length: > 0} error)
                {
                    return $"Sign in required for {_.Connection.Name}: {error}";
                }

                return $"Sign in required for {_.Connection.Name}";
            }),
        // After the connections, which a broken one takes the pull requests down with: a search
        // that fails while the builds poll is the one failure the rest of the screen cannot show,
        // since the list keeps what the last search found.
        .. state.Connections
            .Where(_ => state.PullRequestPolls.GetValueOrDefault(_.Connection.Id)?.Error is not null)
            .Select(_ => $"{_.Connection.Name} pull requests: {state.PullRequestPolls[_.Connection.Id].Error}"),
        .. state.Connections
            .Where(_ => state.CodeAlertPolls.GetValueOrDefault(_.Connection.Id)?.Error is not null)
            .Select(_ => $"{_.Connection.Name} code scanning: {state.CodeAlertPolls[_.Connection.Id].Error}"),
        // Last: the connection works, and only the organization's builds are missing.
        .. MonitorSession.Blocked(state).Select(_ => NoAccess(_, answered))
    ];

    /// <summary>
    /// The organizations keeping a connection's sign in out. The tooltip has room for what that hides
    /// and for the two ways to be rid of the line, one of which is for an organization whose owner
    /// will not approve it.
    /// </summary>
    static string NoAccess(ConnectionState connection, bool explain)
    {
        var organizations = string.Join(", ", connection.BlockedBy);
        var line = $"{connection.Connection.Name}: no access to {organizations}";
        if (!explain)
        {
            return line;
        }

        return $"{line}. The organisation has not let BuildMonitor in, so only the runs of your own open pull requests show. Grant access or ask an owner to, then Refresh, or exclude the organisation in Filters.";
    }

    /// <summary>
    /// Every connection part way through a poll someone is waiting on. Only a refresh and a first
    /// poll set <see cref="ConnectionHealth.Polling"/>, so this is empty through the scheduled
    /// cycles that run all day, and the footer does not flicker between them.
    /// </summary>
    static List<string> Polls(SessionState state, DateTimeOffset now) =>
    [
        .. state.Connections
            .Where(_ => _.Health == ConnectionHealth.Polling)
            .OrderBy(_ => _.Connection.Name, StringComparer.OrdinalIgnoreCase)
            .Select(_ => $"{_.Connection.Name}: {_.Describe(now)}")
    ];

    /// <summary>
    /// One line out of several: the first, and a count of the rest, which the tooltip lists in
    /// full.
    /// </summary>
    static string FirstOf(List<string> lines)
    {
        if (lines.Count == 1)
        {
            return lines[0];
        }

        return $"{lines[0]} (+{lines.Count - 1} more)";
    }

    public static IReadOnlyList<Button> Buttons(SessionState state) =>
        state.Page switch
        {
            Page.Builds => BuildsButtons(state),
            Page.SignIn => SignInButtons(state),
            // By the form rather than the page, and with no fallback: a page left out of a
            // fallback would silently get Save and Cancel, and lose its own buttons.
            _ => state.Form switch
            {
                AddConnectionFormState form => ConnectionButtons(form),
                EditConnectionFormState form => EditConnectionButtons(form),
                UpdateFormState form => UpdateButtons(form),
                // The one Cancel that stays in the editor rather than leaving for the builds, so it
                // says where it goes.
                RemoveConnectionFormState =>
                [
                    new("Remove", true, CommandKind.ConfirmRemoveConnection, "Forget this connection and delete its stored credential"),
                    new("Cancel", true, CommandKind.CancelForm, "Back to the connection")
                ],
                // Back rather than Cancel: each editor saves its own connection, so leaving this
                // list has nothing to throw away.
                ConnectionsFormState =>
                [
                    new("Add connection", true, CommandKind.AddConnection, "Watch the builds of another CI service"),
                    new("Back", true, CommandKind.CancelForm, "Back to the builds")
                ],
                // About last, beside rather than between the two that decide the edits, and it
                // keeps them: its Back comes to this page as it was left.
                OptionsFormState =>
                [
                    new("Save", true, CommandKind.Save),
                    new("Cancel", true, CommandKind.CancelForm),
                    new("About", true, CommandKind.OpenAbout, "Version, documentation, logs and updates")
                ],
                FiltersFormState =>
                [
                    new("Save", true, CommandKind.Save),
                    new("Cancel", true, CommandKind.CancelForm)
                ],
                AboutFormState =>
                [
                    new("Back", true, CommandKind.CancelForm, "Back to the options")
                ],
                _ => throw new($"No buttons for {state.Page}")
            }
        };

    /// <summary>
    /// A way to act on the connection the footer names, where one needs the user: the footer is
    /// the one place always on screen that says a connection is failing, and reaching its editor
    /// otherwise took the connections page and a click on it there. None for a rate limit, which
    /// the poller waits out by itself.
    /// <para>
    /// With no connections, Add connection stands where Refresh and Connections would, which have
    /// nothing to poll and nothing to list. The empty page used to send a new user to the options,
    /// where the button to add one sat under a dozen settings.
    /// </para>
    /// <para>
    /// Undo only while the status line reports the exclude it takes back, and last: a click is
    /// resolved against the buttons again once that message has gone, and a button leaving from
    /// the middle would put every one after it under a different index.
    /// </para>
    /// </summary>
    static List<Button> BuildsButtons(SessionState state)
    {
        List<Button> buttons = state.Connections.Length == 0
            ? [new("Add connection", true, CommandKind.AddConnection, "Watch the builds of a CI service")]
            :
            [
                new("Refresh", true, CommandKind.Refresh, "Poll every connection now (F5)"),
                new("Connections", true, CommandKind.OpenConnections, "The CI services being watched")
            ];
        buttons.AddRange(
        [
            new("Options", true, CommandKind.OpenOptions, "Polling, startup and what the window shows"),
            new("Filters", true, CommandKind.OpenFilters, "Hide pipelines for good"),
            new("Hide", true, CommandKind.Hide, "Hide the window; the tray keeps running")
        ]);
        if (MonitorSession.NeedingUser(state) is { } unhealthy)
        {
            var name = unhealthy.Connection.Name;
            buttons.Add(
                unhealthy.Health == ConnectionHealth.NeedsAuth
                    ? new("Sign in", true, CommandKind.EditUnhealthyConnection, $"Open {name} to sign in again")
                    : new("Check connection", true, CommandKind.EditUnhealthyConnection, $"Open {name} to check its server and credential"));
        }
        else if (MonitorSession.GrantUrl(state) is not null)
        {
            // Only where nothing needs the user more, as the footer names what is broken first.
            buttons.Add(new("Grant access", true, CommandKind.GrantAccess, "Open the page that lets BuildMonitor into an organisation"));
        }

        if (state.Undo is { } undo)
        {
            buttons.Add(new("Undo", true, CommandKind.UndoExclude, $"Show the {undo.What} again"));
        }

        return buttons;
    }

    /// <summary>
    /// Copy code comes first, and only once there is a code: it is what the page is for, and a
    /// button that copied nothing would read as the code having been lost.
    /// </summary>
    static List<Button> SignInButtons(SessionState state)
    {
        var buttons = new List<Button>(2);
        if (state.SignIn?.UserCode is not null)
        {
            buttons.Add(new("Copy code", true, CommandKind.CopyUserCode));
        }

        buttons.Add(new("Cancel", true, CommandKind.CancelSignIn));
        return buttons;
    }

    static List<Button> ConnectionButtons(ConnectionFormState form) =>
    [
        new("Sign in", ConnectionDraft.Method(form) != AuthMethod.Token, CommandKind.SignIn),
        new("Test", true, CommandKind.TestConnection, "Check the server and credential without saving"),
        new("Save", true, CommandKind.Save),
        new("Cancel", true, CommandKind.CancelForm)
    ];

    /// <summary>
    /// Remove last, after the buttons both editors share, so they sit in the same place on either.
    /// </summary>
    static List<Button> EditConnectionButtons(EditConnectionFormState form) =>
    [
        .. ConnectionButtons(form),
        new("Remove", true, CommandKind.RemoveConnection, "Forget this connection and its stored credential")
    ];

    /// <summary>
    /// The footer's one line. With no heading per connection, this is the one place always on
    /// screen that can say a connection is failing, and otherwise its builds would just quietly
    /// stop changing.
    /// <para>
    /// The message from whatever the user last did comes first, being the only feedback some
    /// actions have. It carries a count of the standing problems rather than replacing them: the
    /// message stays until the next click, so a "Retrying" from this morning used to sit over
    /// "Sign in required for GitHub" all day, which is the reason that retry did nothing.
    /// </para>
    /// <para>
    /// A triage still collecting stands in for that message once the next click has cleared it.
    /// The click's own message was all that said the download was going, so the footer fell back
    /// to "Polled 3s ago" part way through, which read as a prompt already on the clipboard.
    /// </para>
    /// </summary>
    public static string Status(SessionState state, DateTimeOffset now) =>
        Status(state, now, Picked(state));

    /// <param name="picked">What <see cref="Picked(SessionState)"/> says, worked out by a caller that
    /// already holds the rows picked out.</param>
    static string Status(SessionState state, DateTimeOffset now, string picked)
    {
        var problems = Problems(state, now);
        var message = Message(state, picked);
        if (message.Length > 0)
        {
            if (problems.Count == 0)
            {
                return message;
            }

            return $"{message} ({Plural(problems.Count, "problem")})";
        }

        if (problems.Count == 0)
        {
            return PollText(state, now);
        }

        if (OnlyBlocked(state, problems) is { } blocked)
        {
            return $"{FirstOf(problems)} · {PollText(state, now, blocked)}";
        }

        return FirstOf(problems);
    }

    /// <summary>
    /// The connection the footer names where all that is wrong is an organization keeping a sign in
    /// out, or null where anything is broken or nothing is wrong. Such a connection polls as it should,
    /// and the organization's owner may take days to let it in, so the poll goes on being said beside
    /// it: in place of it, a refresh showed nothing at all for as long as that took.
    /// </summary>
    static ConnectionState? OnlyBlocked(SessionState state, List<string> problems)
    {
        var blocked = MonitorSession.Blocked(state).ToList();
        if (blocked.Count != problems.Count)
        {
            return null;
        }

        return blocked.FirstOrDefault();
    }

    /// <summary>
    /// How far the polls being waited on have got, or how long ago the last one was.
    /// </summary>
    /// <param name="named">A connection already named on the line, so not named again where it is the
    /// only one polling.</param>
    static string PollText(SessionState state, DateTimeOffset now, ConnectionState? named = null)
    {
        // Ahead of the last poll's age, which a poll in flight is about to replace anyway, and
        // which says nothing about the wait the user is watching.
        var polls = Polls(state, now);
        if (polls.Count == 1 &&
            named is {Health: ConnectionHealth.Polling})
        {
            return named.Describe(now);
        }

        if (polls.Count > 0)
        {
            return FirstOf(polls);
        }

        var polled = state.Connections
            .Where(_ => _.LastPolled is not null)
            .Select(_ => _.LastPolled!.Value)
            .DefaultIfEmpty()
            .Max();
        if (polled == default)
        {
            if (state.Connections.Length == 0)
            {
                return "";
            }

            return "Not polled yet";
        }

        return $"Polled {Progress.Age(now - polled)} ago";
    }

    /// <summary>
    /// What stands in front of everything else the footer could say, or empty where nothing does.
    /// </summary>
    static string Message(SessionState state, string picked)
    {
        if (state.Status.Length > 0)
        {
            return state.Status;
        }

        if (Collecting(state) is {Length: > 0} collecting)
        {
            return collecting;
        }

        return picked;
    }

    /// <summary>
    /// The page a click on the footer opens, while the line it shows is the one about an organization
    /// keeping the sign in out. Null for every other line, which a click copies: opening the page from
    /// under an error that was in front of it would lose the error and explain nothing.
    /// </summary>
    public static string? StatusUrl(SessionState state, DateTimeOffset now)
    {
        if (Message(state, Picked(state)).Length > 0 ||
            OnlyBlocked(state, Problems(state, now)) is null)
        {
            return null;
        }

        return MonitorSession.GrantUrl(state);
    }

    /// <summary>
    /// How many rows of the list with the keyboard are picked out together, while several are. The
    /// rows say which, but not how many of a long list scrolled out of view, and a Retry from the
    /// keyboard acts on all of them. The other list's go unsaid, as its keys act on nothing.
    /// </summary>
    static string Picked(SessionState state)
    {
        if (state.Page != Page.Builds)
        {
            return "";
        }

        return Picked(state.ActivePane, MonitorSession.MarkedCount(state, state.ActivePane));
    }

    static string Picked(Pane pane, int count)
    {
        if (count == 0)
        {
            return "";
        }

        if (pane == Pane.PullRequests)
        {
            return $"{Plural(count, "pull request")} selected";
        }

        return $"{Plural(count, "build")} selected";
    }

    /// <summary>
    /// What the footer says while triages are collecting: the build where there is one, and a
    /// count where there are more, since the line beside the buttons has no room to name each.
    /// Several are to fix only where every one of them is.
    /// </summary>
    static string Collecting(SessionState state)
    {
        var purpose = state.Triaging.All(_ => _.Fix) ? "to fix" : "for triage";
        switch (state.Triaging)
        {
            case []:
                return "";
            case [{ Build: var build }]:
            {
                // Composed first: a run with no number would leave a gap that trimming the end of
                // the whole sentence cannot reach.
                var name = $"{build.PipelineName} {build.RunNumberLabel()}".TrimEnd();
                return $"Collecting {name} {purpose}";
            }
            default:
                return $"Collecting {Plural(state.Triaging.Length, "build")} {purpose}";
        }
    }

    static Screen FormScreen(SessionState state, DateTimeOffset now, TrayModel tray, string status)
    {
        // The sign in page is drawn over the connection editor, whose form is still in the state.
        var formPage = state.Page == Page.SignIn
            ? SignInForm(state)
            : state.Form switch
            {
                ConnectionsFormState => ConnectionsForm(state),
                OptionsFormState form => OptionsForm(form, state.InstalledAssistants),
                AboutFormState => AboutForm(),
                FiltersFormState form => FiltersForm(form, now),
                AddConnectionFormState form => AddConnectionForm(form),
                EditConnectionFormState form => EditConnectionForm(form),
                UpdateFormState form => UpdateForm(form, now),
                RemoveConnectionFormState form => RemoveConnectionForm(state, form),
                _ => throw new($"No form for {state.Page}")
            };
        return new(
            Title,
            state.Page,
            null,
            formPage,
            Buttons(state),
            status,
            StatusTooltip(state, now),
            tray,
            state.Columns,
            state.Rows,
            Notification: state.Notification,
            Theme: state.Settings.Theme);
    }

    /// <summary>
    /// What a yes takes away, said before it is given: which connection, its credential and its
    /// builds, and what getting it back costs, the one part nothing here can undo. Named as saved
    /// rather than as the editor may have renamed it, since the saved one is what goes, and a line
    /// each, as on the update page, because a label is drawn on one line and cut at the edge.
    /// </summary>
    static FormPage RemoveConnectionForm(SessionState state, RemoveConnectionFormState form)
    {
        var saved = state.Connection(form.ConnectionId)?.Connection;
        var descriptor = ProviderDescriptors.Get(form.Editor.ProviderId);
        var server = saved?.Server is {Length: > 0} url ? $"{descriptor.Name}, {url}" : descriptor.Name;
        var method = saved?.Auth ?? ConnectionDraft.Method(form.Editor);
        return new(
            "Remove connection",
            [
                new(FormFields.RemovedConnection, FieldKind.Label, saved?.Name ?? form.Editor.Value(FormFields.Name), server),
                new(FormFields.RemoveSummary, FieldKind.Label, "", "Removing it deletes the credential stored for it, and its builds leave the list."),
                new(
                    FormFields.RemoveReturn,
                    FieldKind.Label,
                    "",
                    method == AuthMethod.Token
                        ? "Adding it back means entering a token again."
                        : "Adding it back means signing in again.")
            ]);
    }

    /// <summary>
    /// What the update is about to do, before it does it. The tray exits so that the update can
    /// replace its own files, and nothing is on screen until the new one starts, so this page and
    /// the notification the new one shows are the whole of what the user sees of an update.
    /// <para>
    /// Said only once the check has found something newer, or could not tell. From the newest
    /// version an update closes the tray and stops the servers to start the same version again, so
    /// the page says it is up to date instead, and nothing of what an update would cost.
    /// </para>
    /// </summary>
    static FormPage UpdateForm(UpdateFormState form, DateTimeOffset now)
    {
        var servers = form.Servers;
        var fields = new List<Field>
        {
            new(FormFields.Version, FieldKind.Label, "Version", VersionReader.VersionString),
            new(FormFields.NewestVersion, FieldKind.Label, "", Newest(form.Check))
        };
        if (form.Check is not {Offered: true})
        {
            return new("Update", fields);
        }

        fields.Add(new(FormFields.UpdateSummary, FieldKind.Label, "", "BuildMonitor closes, updates and starts again. Nothing is on screen while it does."));
        foreach (var line in Servers(servers))
        {
            fields.Add(new(FormFields.UpdateServers, FieldKind.Label, "", line));
        }

        foreach (var server in servers.Running)
        {
            fields.Add(new(
                FormFields.McpServer,
                FieldKind.Label,
                "",
                $"- {ShimPath.Command} mcp, process {server.ProcessId}, started {Progress.Age(now - server.Started)} ago"));
        }

        return new("Update", fields);
    }

    static string Newest(UpdateCheck? check)
    {
        if (check is null)
        {
            return "Checking for a newer version.";
        }

        if (check.Error is { } error)
        {
            return $"Could not check for a newer version: {error}";
        }

        if (check.Newer)
        {
            return $"Version {check.Newest} is available.";
        }

        return $"BuildMonitor is up to date: {check.Newest} is the newest version published.";
    }

    /// <summary>
    /// Update held disabled while the check is out, rather than added once it is back, so a click
    /// on Cancel as the answer lands cannot become a click on an Update that moved under it. Gone
    /// once the check finds nothing newer, and Back for the Cancel, since there is then nothing to
    /// call off.
    /// </summary>
    static IReadOnlyList<Button> UpdateButtons(UpdateFormState form)
    {
        if (form.Check is not { } check)
        {
            return
            [
                new("Update", false, CommandKind.ConfirmUpdate, "Checking for a newer version"),
                new("Cancel", true, CommandKind.CancelForm)
            ];
        }

        if (!check.Offered)
        {
            return
            [
                new("Back", true, CommandKind.CancelForm)
            ];
        }

        var tooltip = "Close BuildMonitor, update it and start it again";
        if (check.Newer)
        {
            tooltip = $"Close BuildMonitor, update it to {check.Newest} and start it again";
        }

        return
        [
            new("Update", true, CommandKind.ConfirmUpdate, tooltip),
            new("Cancel", true, CommandKind.CancelForm)
        ];
    }

    /// <summary>
    /// What the servers found mean for the update, which is not the same on every platform: only
    /// Windows has to stop them, so only there is this a warning rather than a note.
    /// <para>
    /// A line each rather than a paragraph, because a label is drawn on one line and cut off at the
    /// window's edge: the sentence that says what the user is about to lose is the last one that
    /// should go.
    /// </para>
    /// </summary>
    static IEnumerable<string> Servers(McpServers servers)
    {
        var count = servers.Running.Length;
        if (count == 0)
        {
            yield return "No MCP server is running, so the update takes nothing else with it.";
            yield break;
        }

        var named = count == 1 ? "1 MCP server" : $"{count} MCP servers";
        if (!servers.StoppedByUpdate)
        {
            yield return $"{named} {(count == 1 ? "keeps" : "keep")} running, on this version, until the AI client using {(count == 1 ? "it" : "each")} connects again:";
            yield break;
        }

        yield return $"Updating stops {named}, because a running one holds the files the update replaces.";
        yield return "An AI client using one loses it mid-conversation, and starts a new one when it next connects:";
    }

    /// <summary>
    /// The settings, under a heading for each part of the app they change, and nothing else, so
    /// everything on the page waits for its Save. Twelve of them in one column read as a list to
    /// search rather than one to scan.
    /// </summary>
    static FormPage OptionsForm(OptionsFormState form, ImmutableArray<Assistant> assistants)
    {
        var assistant = form.Value(FormFields.TriageAssistant);
        var fields = new List<Field>
        {
            Heading(FormFields.GeneralHeading, "General"),
            new(FormFields.RunAtStartup, FieldKind.Checkbox, "Run at startup", form.Value(FormFields.RunAtStartup)),
            new(FormFields.ShowWindowAtStart, FieldKind.Checkbox, "Show the window at startup", form.Value(FormFields.ShowWindowAtStart)),
            new(FormFields.NotifyOnFailure, FieldKind.Checkbox, "Notify when a build fails", form.Value(FormFields.NotifyOnFailure)),
            new(FormFields.Theme, FieldKind.Select, "Theme", form.Value(FormFields.Theme), Options: Enum.GetNames<Theme>()),
            Heading(FormFields.BuildsHeading, "Builds"),
            new(FormFields.ShowOtherBranches, FieldKind.Checkbox, "Show other branches that are running or failing", form.Value(FormFields.ShowOtherBranches)),
            new(FormFields.ShowForks, FieldKind.Checkbox, "Show forks and collaborator repositories", form.Value(FormFields.ShowForks)),
            new(FormFields.HistoryDays, FieldKind.Number, "Show builds from the last (days)", form.Value(FormFields.HistoryDays), Note: "Running and queued builds always show."),
            new(FormFields.GroupPrefixes, FieldKind.Text, "Group passing builds by prefix", form.Value(FormFields.GroupPrefixes), Hint: "Comma separated, eg TheProject"),
            new(FormFields.GroupByOrg, FieldKind.Checkbox, "Group passing builds by organisation", form.Value(FormFields.GroupByOrg)),
            new(FormFields.RecentPasses, FieldKind.Number, "Recent passes kept out of groups", form.Value(FormFields.RecentPasses), Note: "0 groups every pass."),
            Heading(FormFields.PullRequestsHeading, "Pull requests and code scanning"),
            // Which service in the label, since no head draws a checkbox's note: someone watching only
            // another service would otherwise tick it and wait for a tab that never comes.
            new(FormFields.ShowPullRequests, FieldKind.Checkbox, "Show pull requests", form.Value(FormFields.ShowPullRequests)),
            new(FormFields.ShowOtherPullRequests, FieldKind.Checkbox, "Show others' pull requests in watched repos", form.Value(FormFields.ShowOtherPullRequests)),
            new(FormFields.PullRequestOrder, FieldKind.Select, "Order pull requests by", form.Value(FormFields.PullRequestOrder), Options: Enum.GetNames<PullRequestOrder>()),
            new(FormFields.ShowCodeAlerts, FieldKind.Checkbox, "Show code scanning alerts in watched repos", form.Value(FormFields.ShowCodeAlerts)),
            Heading(FormFields.PollingHeading, "Polling"),
            new(FormFields.PollInterval, FieldKind.Number, "Poll interval (seconds)", form.Value(FormFields.PollInterval)),
            new(FormFields.RunningPollInterval, FieldKind.Number, "Poll interval while a build is running (seconds)", form.Value(FormFields.RunningPollInterval)),
            Heading(FormFields.LocalHeading, "Local"),
            new(FormFields.CodeDirectory, FieldKind.Directory, "Code directory", form.Value(FormFields.CodeDirectory), Hint: "Where your checkouts live"),
            new(FormFields.TriageAssistant, FieldKind.Select, "Triage prompt", assistant, Options: Assistants.Labels(assistants, assistant)),
            new(FormFields.Port, FieldKind.Number, "Local port", form.Value(FormFields.Port), Note: "Used by the launcher and the MCP server. Takes effect after a restart.")
        };
        AddError(fields, form);
        return new("Options", fields);
    }

    /// <summary>
    /// A heading over the fields below it: a label with no value, which every head draws alone.
    /// </summary>
    static Field Heading(string id, string text) =>
        new(id, FieldKind.Label, text, "");

    /// <summary>
    /// What acts the moment it is clicked. Among the options, under a footer saying Save and
    /// Cancel, it read as waiting for the Save, and Update left for its own page and dropped
    /// whatever had been typed.
    /// </summary>
    static FormPage AboutForm() =>
        new(
            "About",
            [
                new(FormFields.Version, FieldKind.Label, "Version", VersionReader.VersionString),
                new(FormFields.Documentation, FieldKind.Link, "Documentation", "https://github.com/SimonCropp/BuildMonitor"),
                new(FormFields.OpenLogs, FieldKind.Button, "Open logs", ""),
                new(FormFields.RaiseIssue, FieldKind.Button, "Raise issue", ""),
                new(FormFields.Update, FieldKind.Button, "Update", "")
            ]);

    /// <summary>
    /// Every connection, by name, each a row that opens its editor. Nothing here is saved by the
    /// page: each editor saves its own connection, which is why the footer has Back where the
    /// options have Cancel.
    /// </summary>
    static FormPage ConnectionsForm(SessionState state)
    {
        var fields = new List<Field>();
        if (state.Connections.Length == 0)
        {
            fields.Add(new(FormFields.NoConnections, FieldKind.Label, "", "No connections yet. Add one for each CI service to watch."));
        }

        foreach (var connection in state.Connections.OrderBy(_ => _.Connection.Name, StringComparer.OrdinalIgnoreCase))
        {
            var descriptor = ProviderDescriptors.Get(connection.Connection.ProviderId);
            fields.Add(new(
                FormFields.Connection(connection.Connection.Id),
                FieldKind.EditRow,
                connection.Connection.Name,
                ConnectionSummary(descriptor, connection)));
        }

        return new("Connections", fields);
    }

    /// <summary>
    /// A connection's line on the connections page. One that can only watch says so, as its rows
    /// offer no retry or cancel and nothing on the builds page says why, and so does one an
    /// organization keeps out, which otherwise reads as ok with that organization's builds missing.
    /// </summary>
    static string ConnectionSummary(ProviderDescriptor descriptor, ConnectionState connection)
    {
        var summary = $"{descriptor.Name}, {HealthWord(connection.Health)}";
        if (connection.BlockedBy.Length > 0)
        {
            summary = $"{summary}, no access to {string.Join(", ", connection.BlockedBy)}";
        }

        if (connection.Access == BuildAccess.Watch)
        {
            return $"{summary}, watch only";
        }

        return summary;
    }

    static string HealthWord(ConnectionHealth health) =>
        health switch
        {
            ConnectionHealth.Ok => "ok",
            ConnectionHealth.Polling => "polling",
            ConnectionHealth.Error => "error",
            ConnectionHealth.NeedsAuth => "sign in required",
            ConnectionHealth.RateLimited => "rate limited",
            _ => "not polled yet"
        };

    static FormPage FiltersForm(FiltersFormState form, DateTimeOffset now)
    {
        var fields = new List<Field>();
        if (form.Filters.Length == 0 &&
            form.Deferrals.Length == 0)
        {
            fields.Add(new(FormFields.NoFilters, FieldKind.Label, "", "No filters. Everything is shown."));
        }

        for (var index = 0; index < form.Filters.Length; index++)
        {
            fields.Add(new(FormFields.Filter(index), FieldKind.ListRow, "Exclude", form.Filters[index].Describe()));
        }

        for (var index = 0; index < form.Deferrals.Length; index++)
        {
            var deferral = form.Deferrals[index];
            fields.Add(new(FormFields.Deferral(index), FieldKind.ListRow, "Deferred", $"{deferral.Name}, {Deferrals.Remaining(deferral, now)}"));
        }

        fields.Add(new(FormFields.FilterTarget, FieldKind.Select, "Target", form.Value(FormFields.FilterTarget), Options: Enum.GetNames<FilterTarget>()));
        fields.Add(new(FormFields.FilterKind, FieldKind.Select, "Match", form.Value(FormFields.FilterKind), Options: Enum.GetNames<FilterKind>()));
        fields.Add(new(FormFields.FilterText, FieldKind.Text, "Text", form.Value(FormFields.FilterText)));
        fields.Add(new(FormFields.AddFilter, FieldKind.Button, "Add filter", ""));
        AddError(fields, form);
        return new("Filters", fields);
    }

    static FormPage AddConnectionForm(AddConnectionFormState form)
    {
        var provider = new Field(FormFields.Provider, FieldKind.Select, "Provider", form.Descriptor.Name, Options: ProviderDescriptors.All.Select(_ => _.Name).ToList());
        return new("Add connection", ConnectionFields(form, provider));
    }

    /// <summary>
    /// The provider as text rather than a disabled drop down. On an existing connection it is not
    /// a choice being withheld but no choice at all, and a greyed out drop down invited a click
    /// that did nothing.
    /// </summary>
    static FormPage EditConnectionForm(EditConnectionFormState form)
    {
        var provider = new Field(FormFields.Provider, FieldKind.Label, "Provider", form.Descriptor.Name);
        return new("Edit connection", ConnectionFields(form, provider));
    }

    /// <summary>
    /// Everything under the provider, which both editors show the same way.
    /// </summary>
    static List<Field> ConnectionFields(ConnectionFormState form, Field provider)
    {
        var descriptor = form.Descriptor;
        var method = ConnectionDraft.Method(form);
        var fields = new List<Field>
        {
            provider,
            new(FormFields.Name, FieldKind.Text, "Name", form.Value(FormFields.Name), Hint: descriptor.Name)
        };
        if (descriptor.SelfHosted)
        {
            fields.Add(new(FormFields.Server, FieldKind.Text, "Server", form.Value(FormFields.Server), Hint: descriptor.DefaultServer));
        }

        foreach (var scope in descriptor.Scopes)
        {
            fields.Add(new(FormFields.Scope(scope.Id), FieldKind.Text, scope.Required ? scope.Label : $"{scope.Label} (optional)", form.Value(FormFields.Scope(scope.Id)), Hint: scope.Hint));
        }

        var methods = descriptor.AuthMethods().Select(_ => _.ToString()).ToList();
        if (methods.Count > 1)
        {
            fields.Add(new(FormFields.Auth, FieldKind.Select, "Sign in with", method.ToString(), Options: methods));
        }

        // Under the method it is about, and only for the methods it is about: the note exists to be
        // read before the sign in is started rather than after the provider has refused the address.
        if (method != AuthMethod.Token &&
            descriptor.SignInNote is not null)
        {
            fields.Add(new(FormFields.SignInNote, FieldKind.Label, "", descriptor.SignInNote));
        }

        if (descriptor.UserLabel is not null)
        {
            fields.Add(new(FormFields.User, FieldKind.Text, descriptor.UserLabel, form.Value(FormFields.User)));
        }

        if (method == AuthMethod.Token)
        {
            fields.Add(new(FormFields.Token, FieldKind.Password, descriptor.TokenLabel, form.Value(FormFields.Token), Hint: form.SignedIn ? "Leave empty to keep the stored token" : null));
            fields.Add(new(FormFields.TokenHelp, FieldKind.Link, $"How to get {Article.For(descriptor.TokenLabel)} {descriptor.TokenLabel}", descriptor.TokenHelpUrl));
        }
        else if (descriptor.CustomClientId)
        {
            fields.Add(new(FormFields.ClientId, FieldKind.Text, "OAuth application id (optional)", form.Value(FormFields.ClientId), Hint: "Only for a self hosted server with its own application"));
        }

        if (method == AuthMethod.Browser)
        {
            fields.Add(new(FormFields.CallbackPort, FieldKind.Number, "Callback port (optional)", form.Value(FormFields.CallbackPort), Hint: "Only when the application was registered with a fixed redirect port"));
        }

        // Only for the method it is about, like the sign in note. Every one of these names a scope or
        // permission to tick while creating a token, which a browser or device sign in never asks the
        // user for: shown there it read as something still to be done before the sign in would work.
        if (method == AuthMethod.Token &&
            descriptor.TokenNote is not null)
        {
            fields.Add(new(FormFields.TokenNote, FieldKind.Label, "", descriptor.TokenNote.Replace("{server}", form.Value(FormFields.Server))));
        }

        fields.Add(new(FormFields.ProviderDocs, FieldKind.Link, $"{descriptor.Name} documentation", descriptor.DocsUrl));

        if (form.Message is not null)
        {
            fields.Add(new(FormFields.Message, FieldKind.Label, "", form.Message));
        }

        AddError(fields, form);
        return fields;
    }

    static FormPage SignInForm(SessionState state)
    {
        var signIn = state.SignIn!;
        var fields = new List<Field>
        {
            new(FormFields.SignInMessage, FieldKind.Label, "", signIn.Message)
        };
        if (signIn.UserCode is not null)
        {
            fields.Add(new(FormFields.UserCode, FieldKind.Label, "Code", signIn.UserCode));
        }

        if (signIn.VerificationUrl is not null)
        {
            fields.Add(new(FormFields.VerificationUrl, FieldKind.Link, signIn.VerificationUrl, signIn.VerificationUrl));
        }

        return new($"Sign in to {signIn.Connection.Name}", fields);
    }

    /// <summary>
    /// The error under the field it is about, or at the foot of the page when it is about the whole
    /// form or a field the page is not showing. At the foot whatever it was about, a missing token
    /// was reported below the documentation links, and a bad poll interval below the port.
    /// </summary>
    static void AddError(List<Field> fields, FormState form)
    {
        if (form.Error is not { } error)
        {
            return;
        }

        var field = new Field("error", FieldKind.Label, "Error", error.Text);
        var index = fields.FindIndex(_ => _.Id == error.Field);
        if (index < 0)
        {
            fields.Add(field);
            return;
        }

        fields.Insert(index + 1, field);
    }

    // Tray

    public static TrayModel Tray(SessionState state)
    {
        var pipelines = RowProjection.Pipelines(state);
        return Tray(state, pipelines, BuildCounts.Of(pipelines));
    }

    static TrayModel Tray(SessionState state, ImmutableArray<PipelineBuilds> pipelines, BuildCounts counts)
    {
        var icon = Icon(state, pipelines, counts);
        var tooltip = TrayTooltip(state, pipelines, counts);

        List<TrayMenuItem> items =
        [
            new(TrayMenu.Open, "Open", IconName: "open")
        ];
        // Beside Open, being the other way into the window, and only where the window has the list
        // to open on.
        if (Panes.Arrangement(state) != PaneArrangement.Single)
        {
            items.Add(new(TrayMenu.PullRequests, PullRequestScreen.Title, IconName: "pull-request"));
        }

        items.AddRange(
        [
            new(TrayMenu.Refresh, "Refresh", Enabled: state.Connections.Length > 0, IconName: "refresh"),
            new(TrayMenu.Connections, "Connections", IconName: "connections"),
            new(TrayMenu.Options, "Options", IconName: "options"),
            new(TrayMenu.Filters, "Filters", IconName: "filters")
        ]);
        // Above Open logs, the other item that opens a folder. Left out entirely rather than
        // disabled where the option is unset: an item that opens nothing is worse than one that is
        // not there, and most users never set it.
        if (state.Settings.CodeDirectory.Length > 0)
        {
            items.Add(new(TrayMenu.CodeDirectory, "Open code directory", IconName: "folder"));
        }

        items.AddRange(
        [
            new(TrayMenu.Logs, "Open logs", IconName: "logs"),
            new(TrayMenu.Issue, "Raise issue", IconName: "issue"),
            new(TrayMenu.Update, "Update", IconName: "update"),
            new(TrayMenu.Exit, "Exit", IconName: "exit")
        ]);
        return new(icon, tooltip, items);
    }

    /// <summary>
    /// The most a tray tooltip can hold on the tightest of the heads: NotifyIcon refuses more, so
    /// the Windows head cuts it there, which would halve a name rather than drop it.
    /// </summary>
    public const int TrayTooltipLimit = 127;

    /// <summary>
    /// What a hover on the tray icon says, which while the window is hidden is the whole of the app.
    /// A connection that is not working comes first, being what the Attention icon shows: counts
    /// alone put "0 failing, 0 running" beside it, which reads as all clear. Failures are named, as
    /// their rows name them, rather than counted, since which one is the next thing a hover wants.
    /// Names come off the end as "and 2 more" until the line fits in <see cref="TrayTooltipLimit"/>.
    /// A pipeline is named for its own run failing, as <see cref="PipelineBuilds.Failing"/> says.
    /// </summary>
    static string TrayTooltip(SessionState state, ImmutableArray<PipelineBuilds> pipelines, BuildCounts counts)
    {
        if (state.Connections.Length == 0)
        {
            return $"{Title}: no connections";
        }

        var failed = counts.Failing;
        List<string> names = [];
        // Only walked while something is failing, which on most rebuilds nothing is.
        if (failed > 0)
        {
            names = pipelines
                .Where(_ => _.Failing)
                .Select(_ => _.Head!.ShortRepoName())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var running = counts.Running;
        // What raised the icon leads, as Unhealthy orders them: a rate limit raises no Attention.
        var problems = MonitorSession.Unhealthy(state).Select(TrayProblem).ToList();
        var lead = problems.Count == 0 ? "" : $"{FirstOf(problems)}. ";
        // Last, and counted rather than named: a review waiting is worth a hover's notice, but the
        // icon is the builds', and the names are the failures'.
        var reviews = PullRequestList.Shown(state).Count(_ => _.Role == PullRequestRole.Review);
        var requested = reviews == 0 ? "" : $", {Plural(reviews, "review")} requested";
        var tooltip = "";
        for (var shown = MostThatCouldFit(names); shown >= 0; shown--)
        {
            tooltip = $"{Title}: {lead}{Failing(names, shown, failed)}, {running} running{requested}";
            if (tooltip.Length <= TrayTooltipLimit)
            {
                return tooltip;
            }
        }

        // Only a connection named past any sense gets here: cut, but visibly.
        return $"{tooltip[..(TrayTooltipLimit - 1)]}…";
    }

    /// <summary>
    /// How many of the names could fit in <see cref="TrayTooltipLimit"/> with the least that goes
    /// between them, which is where trying them starts. Started from all of them, an account with
    /// fifty projects failing composed the tooltip fifty times over, each a list and a line of every
    /// name still in it, on every rebuild of the screen.
    /// </summary>
    static int MostThatCouldFit(List<string> names)
    {
        var count = 0;
        var length = 0;
        while (count < names.Count &&
               length + names[count].Length <= TrayTooltipLimit)
        {
            length += names[count].Length + 2;
            count++;
        }

        return count;
    }

    /// <summary>
    /// A connection that is not working, said short. The error itself is left out: it is usually
    /// a paragraph, and the window has it, so the hover only has to say which connection to look at.
    /// </summary>
    static string TrayProblem(ConnectionState connection) =>
        connection.Health switch
        {
            ConnectionHealth.NeedsAuth => $"sign in required for {connection.Connection.Name}",
            ConnectionHealth.RateLimited => $"{connection.Connection.Name} rate limited",
            _ => $"error polling {connection.Connection.Name}"
        };

    /// <summary>
    /// The first <paramref name="shown"/> of the failing projects and how many more there are, or
    /// with none shown, the count of failed builds the header gives.
    /// </summary>
    static string Failing(List<string> names, int shown, int failed)
    {
        if (shown == 0)
        {
            return $"{failed} failing";
        }

        var listed = names.Take(shown).ToList();
        if (names.Count > shown)
        {
            listed.Add($"{names.Count - shown} more");
        }

        if (listed.Count == 1)
        {
            return $"{listed[0]} failing";
        }

        return $"{string.Join(", ", listed.Take(listed.Count - 1))} and {listed[^1]} failing";
    }

    /// <summary>
    /// Attention is for a connection that may need the user: a sign in, or an error. A rate limit
    /// never does, since the poller waits it out by itself, so it leaves the icon to the builds and
    /// is said only in the tooltip, where a hover asking why the rows have stopped changing finds it.
    /// <para>
    /// An error from only some of a connection's groups ranks below a failing build. The rest of its
    /// rows are current, and one lookup failing out of 184 had the icon say the network blinked
    /// over a pipeline failing on main. The tooltip still leads with it, and it still outranks blue
    /// and green, which would claim rows it could not fetch.
    /// </para>
    /// <para>
    /// Red and green go by each pipeline's own run, blue by any run with a row: a pull request
    /// failing leaves the tray as its pipeline's main has it, and one being built is still something
    /// running. A pipeline whose own run a deferral hid has none to judge, and says nothing to green.
    /// </para>
    /// </summary>
    static TrayIconKind Icon(SessionState state, ImmutableArray<PipelineBuilds> pipelines, BuildCounts counts)
    {
        if (state.Connections.Any(_ => _.Health is ConnectionHealth.NeedsAuth ||
                                       _ is {Health: ConnectionHealth.Error, Partial: false}))
        {
            return TrayIconKind.Attention;
        }

        if (counts.Failing > 0)
        {
            return TrayIconKind.Failed;
        }

        if (state.Connections.Any(_ => _.Health is ConnectionHealth.Error))
        {
            return TrayIconKind.Attention;
        }

        if (counts.Running > 0)
        {
            return TrayIconKind.Running;
        }

        var judged = false;
        foreach (var pipeline in pipelines)
        {
            if (pipeline.Head is null)
            {
                continue;
            }

            if (!pipeline.Passing)
            {
                return TrayIconKind.Idle;
            }

            judged = true;
        }

        if (judged)
        {
            return TrayIconKind.Success;
        }

        return TrayIconKind.Idle;
    }

    public static string Plural(int count, string noun)
    {
        if (count == 1)
        {
            return $"1 {noun}";
        }

        return $"{count} {noun}s";
    }
}
