/// <summary>
/// One snapshot per canonical state, rendered as text. These are the tests every head is held
/// to: a head draws exactly this structure, so a change here is a change on every platform.
/// </summary>
public class ScreenTests
{
    [Test]
    public Task Empty() =>
        Verify(Fixtures.Render(Fixtures.Empty()));

    [Test]
    public Task Connected() =>
        Verify(Fixtures.Render(Fixtures.Connected()));

    [Test]
    public Task Builds() =>
        Verify(Fixtures.Render(Fixtures.WithBuilds()));

    [Test]
    public Task Polling() =>
        Verify(Fixtures.Render(Fixtures.Polling()));

    /// <summary>
    /// The rows of the two repositories found under the code directory carry the open folder chip;
    /// the rest are as they were. Drawn as a picture by every pixel head, so this is the one place
    /// the label it keeps for the drop down is visible.
    /// </summary>
    [Test]
    public Task LocalRepos() =>
        Verify(Fixtures.Render(Fixtures.WithLocalRepos()));

    [Test]
    public Task LocalReposNarrow() =>
        Verify(Fixtures.Render(MonitorSession.Resize(Fixtures.WithLocalRepos(), 80, 30)));

    /// <summary>
    /// With GitHub Desktop found, Verify, the GitHub repository with no checkout, carries the clone
    /// chip where DiffEngine carries its folder. The Jenkins and Octopus rows name no GitHub
    /// repository, so they carry neither.
    /// </summary>
    [Test]
    public Task CloneInGitHubDesktop() =>
        Verify(Fixtures.Render(Fixtures.WithGitHubDesktop()));

    /// <summary>
    /// The failing row also has a checkout, which is the only shape that carries the triage chip.
    /// Its own fixture rather than a change to the folder one, so every other chip snapshot and
    /// both native baselines stay where they are.
    /// <para>
    /// That row ends up carrying five chips. The chips column reserves room for all five, but only
    /// where the window is wide enough to grant it: at the hundred and twenty columns this renders in, the
    /// last of them are drawn as the drop down. Triage is last in the chip order on purpose: it is
    /// the most expensive thing on the row, so it is the right one to lose first.
    /// <see cref="SessionTests"/> covers the drop down itself offering it.
    /// </para>
    /// </summary>
    [Test]
    public Task Triage() =>
        Verify(Fixtures.Render(Fixtures.WithTriageableFailure()));

    /// <summary>
    /// The triage started and still collecting: the chip is the hourglass, which the drop down and
    /// this text call Triaging, and the footer says what is being collected. Wider than the fixture
    /// it is built on, so the chip is drawn in the row rather than in the drop down.
    /// </summary>
    [Test]
    public Task Triaging() =>
        Verify(Fixtures.Render(Fixtures.Triaging()));

    /// <summary>
    /// The prompt taken by the window: the chip back as it was, the footer saying what was copied
    /// and where the files went, and the tray popping the one thing someone who left the window to
    /// paste is waiting to hear.
    /// </summary>
    [Test]
    public Task TriagePromptCopied()
    {
        var state = Fixtures.Triaging();
        state = MonitorSession.Triaged(state, state.Triaging.Single().Build, "the prompt", "Copied a triage prompt for test.yml #77: 3 files in /artifacts/Verify-77-1a2b3c4d");
        return Verify(Fixtures.Render(MonitorSession.Copied(state, state.Clipboard!)));
    }

    [Test]
    public async Task ProgressIsDroppedWhenThePollEnds()
    {
        var state = Fixtures.Polling();
        await Assert.That(state.Connection(Fixtures.GitHub.Id)!.Progress).IsEqualTo(new PollProgress(15, 20));
        var done = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], [], Fixtures.Now);
        await Assert.That(done.Connection(Fixtures.GitHub.Id)!.Progress).IsNull();
        // A late report after the poll finished must not resurrect it.
        var late = MonitorSession.SetProgress(done, Fixtures.GitHub.Id, new(20, 20));
        await Assert.That(late.Connection(Fixtures.GitHub.Id)!.Progress).IsNull();
    }

    [Test]
    public Task GreenGroup() =>
        Verify(Fixtures.Render(Fixtures.WithGreenProject()));

    [Test]
    public Task GreenGroupExpanded() =>
        Verify(Fixtures.Render(MonitorSession.ToggleGroup(Fixtures.WithGreenProject(), Fixtures.VerifyPassing)));

    [Test]
    public Task GreenGroupMenuOpen()
    {
        var state = Fixtures.WithGreenProject();
        return Verify(Fixtures.Render(MonitorSession.OpenMenu(state, Fixtures.RowOf(state, _ => _.Kind == RowKind.Group))));
    }

    [Test]
    public Task GroupMemberMenuOpen()
    {
        var state = MonitorSession.ToggleGroup(Fixtures.WithGreenProject(), Fixtures.VerifyPassing);
        return Verify(Fixtures.Render(MonitorSession.OpenMenu(state, Fixtures.RowOf(state, _ => _.Kind == RowKind.Member))));
    }

    /// <summary>
    /// A configured prefix groups the passing builds of two repositories, which the repository name
    /// alone left on a row each.
    /// </summary>
    [Test]
    public Task PrefixGroup() =>
        Verify(Fixtures.Render(Fixtures.WithPrefixGroup()));

    [Test]
    public Task PrefixGroupExpanded() =>
        Verify(Fixtures.Render(MonitorSession.ToggleGroup(Fixtures.WithPrefixGroup(), Fixtures.VerifyPassing)));

    /// <summary>
    /// A repository with two pipelines in a prefix group has them together, and names itself on
    /// the first: repeated down the column, the name read as two repositories. The one that ran
    /// between them, in the group named after it, moves after them.
    /// </summary>
    [Test]
    public Task ARepositoryIsNamedOnceInAPrefixGroup()
    {
        var state = Fixtures.WithPrefixGroup();
        state = MonitorSession.ApplyPoll(
            state,
            Fixtures.GitHub.Id,
            [],
            [
                ..state.Builds.Where(_ => _.ConnectionId == Fixtures.GitHub.Id),
                Fixtures.Build(
                    Fixtures.GitHub.Id,
                    "VerifyXunit/docs.yml",
                    "docs.yml",
                    "VerifyTests/VerifyXunit",
                    "main",
                    "8",
                    BuildStatus.Succeeded,
                    started: Fixtures.Now - TimeSpan.FromHours(6),
                    finished: Fixtures.Now - TimeSpan.FromHours(6) + TimeSpan.FromMinutes(1),
                    branchUrl: "https://github.com/VerifyTests/VerifyXunit/tree/main")
            ],
            Fixtures.Now - TimeSpan.FromSeconds(12));
        return Verify(Fixtures.Render(MonitorSession.ToggleGroup(state, Fixtures.VerifyPassing)));
    }

    /// <summary>
    /// A fork named as the project shares its group, whose row then links to neither repository,
    /// so each names itself in full, once, and opens its own: left blank under "Verify", the rows
    /// said nothing of which repository ran them.
    /// </summary>
    [Test]
    public async Task AForkInTheGroupNamesEachRepositoryInFull()
    {
        var state = Fixtures.WithGreenProject();
        state = MonitorSession.ApplyPoll(
            state,
            Fixtures.GitHub.Id,
            [],
            [
                ..state.Builds.Where(_ => _.ConnectionId == Fixtures.GitHub.Id),
                Fixtures.Build(
                    Fixtures.GitHub.Id,
                    "fork/Verify/docs.yml",
                    "docs.yml",
                    "SimonCropp/Verify",
                    "main",
                    "3",
                    BuildStatus.Succeeded,
                    started: Fixtures.Now - TimeSpan.FromHours(4),
                    finished: Fixtures.Now - TimeSpan.FromHours(4) + TimeSpan.FromMinutes(2),
                    branchUrl: "https://github.com/SimonCropp/Verify/tree/main")
            ],
            Fixtures.Now - TimeSpan.FromSeconds(12));
        state = MonitorSession.ToggleGroup(state, Fixtures.VerifyPassing);
        var page = ScreenBuilder.Build(state, Fixtures.Now).Builds!;
        var members = page.Rows.Where(_ => _.Kind == RowKind.Member).ToList();
        await Assert.That(string.Join('|', members.Select(_ => _.Name))).IsEqualTo("VerifyTests/Verify||SimonCropp/Verify");
        await Assert.That(members[0].NameLink).IsEqualTo(ChipKind.Repo);
        await Assert.That(members[2].NameLink).IsEqualTo(ChipKind.Repo);

        // Alone in its group, the repository's members are still blank under its name.
        var alone = MonitorSession.ToggleGroup(Fixtures.WithGreenProject(), Fixtures.VerifyPassing);
        var names = ScreenBuilder.Build(alone, Fixtures.Now).Builds!.Rows.Where(_ => _.Kind == RowKind.Member).Select(_ => _.Name);
        await Assert.That(names.All(_ => _.Length == 0)).IsTrue();
    }

    /// <summary>
    /// A member's pipeline loses the group's name at its start as its project does, and then its
    /// project's: under Verify, "VerifyXunit - Security" in VerifyXunit reads as "Security".
    /// </summary>
    [Test]
    public Task AMembersPipelineDropsTheGroupsName()
    {
        var state = Fixtures.WithPrefixGroup();
        state = MonitorSession.ApplyPoll(
            state,
            Fixtures.GitHub.Id,
            [],
            [
                ..state.Builds.Where(_ => _.ConnectionId == Fixtures.GitHub.Id),
                Fixtures.Build(
                    Fixtures.GitHub.Id,
                    "VerifyXunit/security.yml",
                    "VerifyXunit - Security",
                    "VerifyTests/VerifyXunit",
                    "main",
                    "8",
                    BuildStatus.Succeeded,
                    started: Fixtures.Now - TimeSpan.FromHours(6),
                    finished: Fixtures.Now - TimeSpan.FromHours(6) + TimeSpan.FromMinutes(1),
                    branchUrl: "https://github.com/VerifyTests/VerifyXunit/tree/main")
            ],
            Fixtures.Now - TimeSpan.FromSeconds(12));
        return Verify(Fixtures.Render(MonitorSession.ToggleGroup(state, Fixtures.VerifyPassing)));
    }

    /// <summary>
    /// A pipeline keeps its project's name where leaving it out would read as another pipeline of
    /// the repository: beside one named Security, "VerifyXunit - Security" stays "Xunit - Security".
    /// </summary>
    [Test]
    public Task AProjectsNameStaysWhereItTellsPipelinesApart()
    {
        var state = Fixtures.WithPrefixGroup();
        state = MonitorSession.ApplyPoll(
            state,
            Fixtures.GitHub.Id,
            [],
            [
                ..state.Builds.Where(_ => _.ConnectionId == Fixtures.GitHub.Id),
                Fixtures.Build(
                    Fixtures.GitHub.Id,
                    "VerifyXunit/security.yml",
                    "VerifyXunit - Security",
                    "VerifyTests/VerifyXunit",
                    "main",
                    "8",
                    BuildStatus.Succeeded,
                    started: Fixtures.Now - TimeSpan.FromHours(6),
                    finished: Fixtures.Now - TimeSpan.FromHours(6) + TimeSpan.FromMinutes(1),
                    branchUrl: "https://github.com/VerifyTests/VerifyXunit/tree/main"),
                Fixtures.Build(
                    Fixtures.GitHub.Id,
                    "VerifyXunit/audit.yml",
                    "Security",
                    "VerifyTests/VerifyXunit",
                    "main",
                    "3",
                    BuildStatus.Succeeded,
                    started: Fixtures.Now - TimeSpan.FromHours(7),
                    finished: Fixtures.Now - TimeSpan.FromHours(7) + TimeSpan.FromMinutes(1),
                    branchUrl: "https://github.com/VerifyTests/VerifyXunit/tree/main")
            ],
            Fixtures.Now - TimeSpan.FromSeconds(12));
        return Verify(Fixtures.Render(MonitorSession.ToggleGroup(state, Fixtures.VerifyPassing)));
    }

    /// <summary>
    /// The right click menu of a row whose project shares a prefix with another: what it could be
    /// grouped by, above what it could be excluded from.
    /// </summary>
    [Test]
    public Task PrefixMenuOpen()
    {
        var state = MonitorSession.ApplySettings(Fixtures.WithPrefixGroup(), Fixtures.Settings());
        return Verify(Fixtures.Render(MonitorSession.OpenMenu(state, Fixtures.RowOf(state, _ => _.Build?.RepoName == "VerifyTests/VerifyXunit"))));
    }

    /// <summary>
    /// Deployments of one Octopus project group, which the server names: they share a group with
    /// nothing typed, and each member names its own project.
    /// </summary>
    [Test]
    public Task ProjectGroupExpanded() =>
        Verify(Fixtures.Render(MonitorSession.ToggleGroup(Fixtures.WithProjectGroup(), Fixtures.StorefrontPassing)));

    /// <summary>
    /// Two failing workflows of one project, each on a row of its own rather than folded into a
    /// group that named neither.
    /// </summary>
    [Test]
    public Task TwoFailures() =>
        Verify(Fixtures.Render(Fixtures.WithTwoFailures()));

    [Test]
    public Task SingleProvider() =>
        Verify(Fixtures.Render(Fixtures.SingleProvider()));

    [Test]
    public Task ConnectionErrorsInFooter() =>
        Verify(Fixtures.Render(Fixtures.ConnectionErrors()));

    [Test]
    public Task Scrolled() =>
        Verify(Fixtures.Render(Fixtures.Scrolled()))
            .Snapshot(
                """
                +----------------------------------------------------------------------------------------------------------------------+
                | BuildMonitor                                           9 pipelines, 2 failing, 4 running  Filter: [                ] |
                +----------------------------------------------------------------------------------------------------------------------+
                |   > DiffEngine github   test.yml @main           [####----] 03:00 left    SimonCropp [Cancel]                        |
                |   ? nightly    jenkins                                      queued 30s               [Cancel]                        |
                |   x Verify     github   test.yml @feature/inline            25m ago       SimonCropp PR 42 [Retry] [Log]             |
                |   x Verify     github   release.yml @main                   50m ago                  [Retry] [Log]                   |
                |   + [+] Verify          2 passing                           2h ago                                                   |
                | > + DiffEngine github   docs.yml @main                      23h ago                                                  |
                +----------------------------------------------------------------------------------------------------------------------+
                | [Refresh] [Connections] [Options] [Filters] [Hide]                                                     Polled 5s ago |
                +----------------------------------------------------------------------------------------------------------------------+
                tray: Failed "BuildMonitor: Verify failing, 4 running"
                  Open
                  Refresh
                  Connections
                  Options
                  Filters
                  Open logs
                  Raise issue
                  Update
                  Exit
                notify: Error "release.yml failed" "VerifyTests/Verify @main #9"
                """);

    [Test]
    public Task Narrow() =>
        Verify(Fixtures.Render(Fixtures.Narrow()));

    [Test]
    public Task MenuOpen() =>
        Verify(Fixtures.Render(Fixtures.WithMenu()));

    [Test]
    public Task Searched() =>
        Verify(Fixtures.Render(MonitorSession.Search(Fixtures.WithGreenProject(), "docs")));

    [Test]
    public Task SearchedToNothing() =>
        Verify(Fixtures.Render(MonitorSession.Search(Fixtures.WithBuilds(), "nothing like it")));

    /// <summary>
    /// One destination per part of a row. The square is in because it is the only part of a row
    /// whose pipeline is named after its project, as an AppVeyor or Octopus one is, that reaches
    /// the run at all; the name is the repository's and opens the repository, or is plain text on
    /// the providers that do not report one.
    /// </summary>
    [Test]
    public Task RowsLinkTheRunTheRepositoryAndTheBranch() =>
        Verify(ScreenBuilder.Build(Fixtures.WithGreenProject(), Fixtures.Now).Builds!.Rows
            .Select(_ => $"[{_.StatusLink}] {Link(_.Name, _.NameLink)} | {string.Concat(_.Detail.Select(span => Link(span.Text, span.Link)))}"))
            .Snapshot(
                """
                [
                  [Build] [build-all](Build) | [Build all](Pipeline) main,
                  [Build] [Deploy Web](Build) | ,
                  [Build] [DiffEngine](Build) | [test.yml](Pipeline) [main](Branch),
                  [Build] [nightly](Build) | ,
                  [Build] [Verify](Build) | [test.yml](Pipeline) [feature/inline](Branch),
                  [None] [Verify](Repo) | 2 passing,
                  [Build] [DiffEngine](Repo) | [docs.yml](Build) [main](Branch)
                ]
                """);

    /// <summary>
    /// The branch leads with its mark, and is a run of its own for it, whether or not it links
    /// anywhere: a space alone did not say where a pipeline's name ended, and Jenkins, which gives
    /// a branch no page, names its jobs with spaces in them. Nothing else in the cell has one.
    /// </summary>
    [Test]
    public Task TheBranchLeadsWithItsMark() =>
        Verify(ScreenBuilder.Build(Fixtures.WithGreenProject(), Fixtures.Now).Builds!.Rows
            .Select(_ => string.Join(" + ", _.Detail.Select(_ => $"{_.Link}[{_.Icon}]'{_.Text}'"))))
            .Snapshot(
                """
                [
                  Pipeline[]'Build all' + None[]' ' + None[branch]'main',
                  ,
                  Pipeline[]'test.yml' + None[]' ' + Branch[branch]'main',
                  ,
                  Pipeline[]'test.yml' + None[]' ' + Branch[branch]'feature/inline',
                  None[]'2 passing',
                  Build[]'docs.yml' + None[]' ' + Branch[branch]'main'
                ]
                """);

    /// <summary>
    /// A hover is only text, so where the row draws the branch's mark a group's list of its
    /// pipelines writes the text standing in for it. Joined by a space alone, a pipeline and a
    /// branch with spaces in either could be split anywhere.
    /// </summary>
    [Test]
    public async Task AGroupsHoverMarksEachBranch()
    {
        var row = ScreenBuilder.Build(Fixtures.WithGreenProject(), Fixtures.Now).Builds!.Rows.Single(_ => _.Kind == RowKind.Group);
        await Assert.That(row.Tooltip(RowPart.Row)).IsEqualTo("Verify: 2 passing builds\ndocs.yml @main\nnuget.yml @main");
    }

    /// <summary>
    /// The two marks, and which way round they sit: a row that broke or is still running leads
    /// with the service that ran it, and carries the host of its source in the second cell; a
    /// settled one is the other way round. The two are never the same picture, and a host nothing
    /// here has a mark for leaves its cell with none.
    /// </summary>
    [Test]
    public Task RowsLeadWithTheMarkOfWhatTheyAreAbout() =>
        Verify(ScreenBuilder.Build(Fixtures.WithGreenProject(), Fixtures.Now).Builds!.Rows
            .Select(_ => $"{_.Name} | {_.NameIcon} | {_.DetailIcon}"))
            .Snapshot(
                """
                [
                  build-all | provider-jenkins-run | ,
                  Deploy Web | provider-octopus-run | ,
                  DiffEngine | provider-github-run | host-github,
                  nightly | provider-jenkins-run | ,
                  Verify | provider-github-failed | host-github,
                  Verify | host-github | ,
                  DiffEngine | host-github | provider-github-history
                ]
                """);

    /// <summary>
    /// A settled build with no repository at all, as every Octopus deployment is, leads with its
    /// run like a broken one: there is no repository to lead with, and no host mark to draw. The
    /// mark of the service that ran it goes before the name, and the name opens the run; before
    /// this the cell carried no mark and opened nothing, so a column of deployments began in blank
    /// space beside rows that started with a logo.
    /// </summary>
    [Test]
    public Task ARowWithNoRepositoryLeadsWithItsRun() =>
        Verify(ScreenBuilder.Build(MonitorSession.ToggleGroup(Fixtures.WithProjectGroup(), Fixtures.StorefrontPassing), Fixtures.Now).Builds!.Rows
            .Where(_ => _.Provider == "octopus")
            .Select(_ => $"{Link(_.Name, _.NameLink)} | {_.NameIcon} | {_.DetailIcon} | {string.Concat(_.Detail.Select(span => Link(span.Text, span.Link)))}"))
            .Snapshot(
                """
                [
                  [Deploy Web](Build) | provider-octopus-run |  | ,
                  [Deploy Api](Build) | provider-octopus-run |  | Production,
                  [Deploy Database](Build) | provider-octopus-run |  | Production
                ]
                """);

    /// <summary>
    /// A row whose pipeline is named after its project, as an AppVeyor one is, leaves the pipeline
    /// out of its second cell. It still leads with its run while that run is going: the cell it
    /// leads with is chosen by the status, and never by what the cell beside it happens to hold.
    /// </summary>
    [Test]
    public async Task ARowNamedAfterItsProjectStillLeadsWithItsRun()
    {
        var state = Fixtures.WithBuilds();
        var running = Fixtures.Build(
            Fixtures.GitHub.Id,
            "Verify.PdfPig",
            "Verify.PdfPig",
            "VerifyTests/Verify.PdfPig",
            "main",
            "1635",
            BuildStatus.Running,
            started: Fixtures.Now - TimeSpan.FromMinutes(2));
        var builds = state.Builds.Where(_ => _.ConnectionId == Fixtures.GitHub.Id).Append(running);
        var next = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], [..builds], Fixtures.Now);
        var row = ScreenBuilder.Build(next, Fixtures.Now).Builds!.Rows.Single(_ => _.Name == "Verify.PdfPig");

        await Assert.That(row.DetailText).IsEqualTo("main");
        await Assert.That(row.NameLink).IsEqualTo(ChipKind.Build);
        await Assert.That(row.NameIcon).IsEqualTo("provider-github-run");
        await Assert.That(row.DetailIconLink).IsEqualTo(ChipKind.Repo);
        await Assert.That(row.DetailIcon).IsEqualTo("host-github");
    }

    /// <summary>
    /// A group's members get their pipeline back, because their first cell is blank and the
    /// pipeline is the only text left that can reach the run. The group's own row links the
    /// repository its members share, which is otherwise named nowhere a click could reach.
    /// </summary>
    [Test]
    public Task AGroupNamesItsMembersPipelines() =>
        Verify(ScreenBuilder.Build(MonitorSession.ToggleGroup(Fixtures.WithGreenProject(), Fixtures.VerifyPassing), Fixtures.Now).Builds!.Rows
            .Where(_ => _.Kind is RowKind.Group or RowKind.Member)
            .Select(_ => $"{_.Kind}: {Link(_.Name, _.NameLink)} | {string.Concat(_.Detail.Select(span => Link(span.Text, span.Link)))}"))
            .Snapshot(
                """
                [
                  Group: [Verify](Repo) | 2 passing,
                  Member:  | [docs.yml](Build) [main](Branch),
                  Member:  | [nuget.yml](Build) [main](Branch)
                ]
                """);

    /// <summary>
    /// The footer names only the first failing connection and cuts its error off at the window's
    /// edge, so the hover is the one place the rest of it can be read.
    /// </summary>
    [Test]
    public async Task TheFooterSaysEveryFailingConnectionOnHover()
    {
        var screen = ScreenBuilder.Build(Fixtures.ConnectionErrors(), Fixtures.Now);
        // The error first, though GitHub sorts ahead by name: a rate limit needs nothing done.
        await Assert.That(screen.Status).IsEqualTo("Jenkins: error: 500 Internal Server Error (+1 more)");
        await Assert.That(screen.StatusTooltip).IsEqualTo("Jenkins: error: 500 Internal Server Error\nGitHub: rate limited, retrying in 4m");
    }

    static string Link(string text, ChipKind link)
    {
        if (link == ChipKind.None)
        {
            return text;
        }

        return $"[{text}]({link})";
    }

    [Test]
    public async Task DependabotBranchesAreARobotAndThePackage()
    {
        var state = Fixtures.WithDependabotFailure();
        await Assert.That(DetailsOf(MonitorSession.Search(state, "polyfill")))
            .IsEqualTo("Reports | build.yml 🤖 Polyfill-9.1.0");
        // The filter box matches the name the row shows, so neither the ecosystem nor the prefix
        // the robot stands for finds the row any more.
        await Assert.That(DetailsOf(MonitorSession.Search(state, "nuget"))).IsEqualTo("");
        await Assert.That(DetailsOf(MonitorSession.Search(state, "dependabot"))).IsEqualTo("");
    }

    /// <summary>
    /// What the row is left saying without the words, robot and all.
    /// </summary>
    [Test]
    public Task ADependabotBranchIsARobotAndThePackage() =>
        Verify(Fixtures.Render(Fixtures.WithDependabotFailure()));

    static string DetailsOf(SessionState state) =>
        string.Join(", ", ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows
            .Select(_ => $"{_.Name} | {string.Concat(_.Detail.Select(span => span.Text))}"));

    [Test]
    public Task OverflowMenuOpen()
    {
        // Ninety columns leave the failed row room for its pull request but not for its actions.
        var state = MonitorSession.Resize(Fixtures.WithBuilds(), 90, 30);
        var row = Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Verify/test.yml/feature/inline");
        return Verify(Fixtures.Render(MonitorSession.OpenOverflow(state, row, ChipKind.Retry)));
    }

    /// <summary>
    /// Verify's own row is its main, passing, so it sits with the green rows at the bottom. Its
    /// pull requests that are running, queued or failed are rows of their own, each sorted by its
    /// own status and naming the repository and pipeline as any row does, so a red one is never
    /// under a green one. The two that passed are not rows.
    /// </summary>
    [Test]
    public Task Lanes() =>
        Verify(Fixtures.Render(Fixtures.WithLanes()));

    [Test]
    public Task LanesSearched() =>
        Verify(Fixtures.Render(MonitorSession.Search(Fixtures.WithLanes(), "docs")));

    /// <summary>
    /// A passing pipeline groups as any passing build does while one of its pull requests runs:
    /// the pull request's row is its own, up with the running rows.
    /// </summary>
    [Test]
    public Task APassingPipelineGroupsWhileItsPullRequestRuns() =>
        Verify(Fixtures.Render(Fixtures.WithLaneInAPrefixGroup()));

    /// <summary>
    /// A queued run behind one still running shows that one's square and countdown, and the header
    /// counts both.
    /// </summary>
    [Test]
    public Task BlockedRun() =>
        Verify(Fixtures.Render(Fixtures.WithBlockedRun()));

    [Test]
    public Task BlockedRunMenuOpen()
    {
        var state = Fixtures.WithBlockedRun();
        return Verify(Fixtures.Render(MonitorSession.OpenMenu(state, Fixtures.RowOf(state, _ => _.Build?.Key == "gh/DiffEngine/test.yml/main"))));
    }

    [Test]
    public async Task ABlockedRunsHoverNamesWhatItWaitsOn()
    {
        var state = Fixtures.WithBlockedRun();
        var row = ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows[Fixtures.RowOf(state, _ => _.Build?.Key == "gh/DiffEngine/test.yml/main")];
        await Assert.That(row.Status).IsEqualTo(BuildStatus.Running);
        await Verify(row.Tooltip(RowPart.Row))
            .Snapshot(
                """
                VerifyTests/DiffEngine @main
                Fix the other thing
                SimonCropp
                queued behind:
                #1234 running for 3m
                """);
        await Assert.That(row.Tooltip(RowPart.Timing)).IsEqualTo(
            """
            #1234 running for 3m
            Counting down from the median of recent runs
            """.ReplaceLineEndings("\n"));
        await Assert.That(row.Chips.Single(_ => _.Kind == ChipKind.Cancel).Tooltip).IsEqualTo("Cancel the queued run #1235 on GitHub Actions");
    }

    /// <summary>
    /// Another branch's menu is its own run's: deferring or excluding it acts on its branch alone.
    /// </summary>
    [Test]
    public Task LaneMenuOpen()
    {
        var state = Fixtures.WithLanes();
        return Verify(Fixtures.Render(MonitorSession.OpenMenu(state, Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Verify/test.yml/feature/inline"))));
    }

    /// <summary>
    /// The branches that passed have no row, so the pipeline's own row's hover is where they are:
    /// each with its pull request, how it ended and when.
    /// </summary>
    [Test]
    public async Task APipelinesHoverListsTheBranchesItFolds()
    {
        var state = Fixtures.WithLanes();
        var row = ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows[Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Verify/test.yml/main")];
        await Verify(row.Tooltip(RowPart.Row))
            .Snapshot(
                """
                VerifyTests/Verify @main
                started 2h ago
                Other branches:
                @feature/cleanup PR 43 passed 45m ago
                @feature/old passed 2d ago
                """);
    }

    /// <summary>
    /// A failed pull request that has been merged since has no row, and the pipeline's hover says
    /// what became of it, so a failure that left the rows is still accounted for.
    /// </summary>
    [Test]
    public async Task AMergedPullRequestIsInItsPipelinesHover()
    {
        var state = Fixtures.WithLanes();
        var inline = state.Builds.Single(_ => _.Branch == "feature/inline");
        state = MonitorSession.ApplyVerdicts(state, [new(BranchVerdicts.KeyOf(inline)!, new(BranchFate.Merged, Fixtures.Now))], Fixtures.Now);
        await Assert.That(RowProjection.Builds(state).Any(_ => _.Branch == "feature/inline")).IsFalse();
        var row = ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows[Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Verify/test.yml/main")];
        await Verify(row.Tooltip(RowPart.Row))
            .Snapshot(
                """
                VerifyTests/Verify @main
                started 2h ago
                Other branches:
                @feature/inline PR 42 failed 25m ago, merged
                @feature/cleanup PR 43 passed 45m ago
                @feature/old passed 2d ago
                """);
    }

    /// <summary>
    /// A failed release has no row once a newer one has passed, and the pipeline's hover says so.
    /// </summary>
    [Test]
    public async Task AFailedTagIsInTheHoverOnceANewerOnePasses()
    {
        var builds = Fixtures.Releases();
        var state = MonitorSession.ApplyPoll(Fixtures.WithDefaultBranches(), Fixtures.GitHub.Id, [], builds, Fixtures.Now);
        state = MonitorSession.ApplyVerdicts(
            state,
            [
                new(BranchVerdicts.KeyOf(builds[0])!, new(BranchFate.Tag, Fixtures.Now)),
                new(BranchVerdicts.KeyOf(builds[2])!, new(BranchFate.Tag, Fixtures.Now))
            ],
            Fixtures.Now);
        var row = ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows[Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Lode/build.yml/main")];
        await Verify(row.Tooltip(RowPart.Row))
            .Snapshot(
                """
                SimonCropp/Lode @main
                started 31m ago
                Other branches:
                @1.7.6 passed 20m ago
                @1.7.5 failed 2h ago, a newer tag passed since
                """);
    }

    /// <summary>
    /// Where nothing could say what became of a failed branch, it folds once the pipeline's default
    /// branch has built since, and the hover says that is why.
    /// </summary>
    [Test]
    public async Task AFailedBranchNothingCouldAnswerForIsInTheHoverOnceMainBuilds()
    {
        var builds = Fixtures.GitHubBuildsOnMain();
        var main = builds[2] with
        {
            RunNumber = "78",
            Queued = Fixtures.Now - TimeSpan.FromMinutes(10),
            Started = Fixtures.Now - TimeSpan.FromMinutes(10),
            Finished = Fixtures.Now - TimeSpan.FromMinutes(5)
        };
        var state = MonitorSession.ApplyPoll(Fixtures.WithDefaultBranches(), Fixtures.GitHub.Id, [], [.. builds, main], Fixtures.Now);
        state = MonitorSession.ApplyVerdicts(state, [new(BranchVerdicts.KeyOf(builds[1])!, new(BranchFate.Unknown, Fixtures.Now))], Fixtures.Now);
        var row = ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows[Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Verify/test.yml/main")];
        await Verify(row.Tooltip(RowPart.Row))
            .Snapshot(
                """
                VerifyTests/Verify @main
                started 10m ago
                Other branches:
                @feature/inline PR 42 failed 25m ago, main built
                since
                """);
    }

    /// <summary>
    /// Past a handful the rest are counted, so a batch of Dependabot updates does not fill the
    /// screen with one hover.
    /// </summary>
    [Test]
    public async Task AHoverCountsTheFoldedBranchesPastAHandful()
    {
        var state = Fixtures.WithDefaultBranches();
        var passed = Enumerable.Range(1, 7)
            .Select(_ => Fixtures.Build(Fixtures.GitHub.Id, "DiffEngine/docs.yml", "docs.yml", "VerifyTests/DiffEngine", $"feature/{_}", $"{400 + _}", BuildStatus.Succeeded, started: Fixtures.Now - TimeSpan.FromHours(_), finished: Fixtures.Now - TimeSpan.FromHours(_) + TimeSpan.FromMinutes(1)) with
            {
                DefaultBranch = "main"
            });
        state = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], [.. Fixtures.GitHubBuildsOnMain(), .. passed], Fixtures.Now);
        var row = ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows.Single(_ => _.DetailText == "docs.yml main");
        await Assert.That(row.Tooltip(RowPart.Row).Split('\n')[^2..]).IsEquivalentTo(["@feature/5 passed 4h ago", "and 2 more"]);
    }

    [Test]
    public Task DefaultBranchOnly()
    {
        var state = Fixtures.WithDefaultBranches();
        state = MonitorSession.ApplySettings(
            state,
            state.Settings
                with
                {
                    ShowOtherBranches = false
                });
        return Verify(Fixtures.Render(state));
    }

    [Test]
    public Task Options() =>
        Verify(Fixtures.Render(Fixtures.Options()));

    /// <summary>
    /// What the update warns about before the tray goes away: the servers it is about to stop, and
    /// whose they are.
    /// </summary>
    [Test]
    public Task Update() =>
        Verify(Fixtures.Render(Fixtures.Update()));

    /// <summary>
    /// The same servers where a running file can be replaced, which is everywhere but Windows.
    /// Nothing is stopped, so the page reports rather than warns.
    /// </summary>
    [Test]
    public Task UpdateWithoutStoppingServers() =>
        Verify(Fixtures.Render(Fixtures.Update(stopped: false)));

    /// <summary>
    /// Nothing else running, which is the ordinary case and the one that still has to say what the
    /// update is about to do.
    /// </summary>
    [Test]
    public Task UpdateWithNoServers() =>
        Verify(Fixtures.Render(MonitorSession.UpdateChecked(MonitorSession.OpenUpdate(Fixtures.WithBuilds(), McpServers.None), Fixtures.NewerPublished)));

    /// <summary>
    /// Before the check is back: Update is there but cannot be pressed, and nothing is said yet of
    /// what an update would cost.
    /// </summary>
    [Test]
    public Task UpdateChecking() =>
        Verify(Fixtures.Render(Fixtures.UpdateChecking()));

    /// <summary>
    /// Nothing newer published: no Update, and none of the warnings about what it would stop.
    /// </summary>
    [Test]
    public Task UpdateUpToDate() =>
        Verify(Fixtures.Render(MonitorSession.UpdateChecked(Fixtures.UpdateChecking(), new("2.5.0", false, null))));

    /// <summary>
    /// A check that could not reach NuGet still offers the update, which goes through the user's
    /// own sources, and says why it could not tell.
    /// </summary>
    [Test]
    public Task UpdateCheckFailed() =>
        Verify(Fixtures.Render(MonitorSession.UpdateChecked(Fixtures.UpdateChecking(), UpdateCheck.Failed("No such host is known. (api.nuget.org:443)"))));

    /// <summary>
    /// The GitHub rows lose Retry and Cancel; Jenkins and Octopus keep theirs.
    /// </summary>
    [Test]
    public Task WatchOnly() =>
        Verify(Fixtures.Render(Fixtures.WatchOnly()));

    /// <summary>
    /// A TeamCity connection, whose queue can be reordered: the waiting row carries Run next after
    /// its Cancel, and the running one below it does not.
    /// </summary>
    [Test]
    public Task QueuePriority() =>
        Verify(Fixtures.Render(Fixtures.WithQueuePriority()));

    [Test]
    public Task About() =>
        Verify(Fixtures.Render(Fixtures.About()));

    [Test]
    public Task Connections() =>
        Verify(Fixtures.Render(Fixtures.Connections()));

    [Test]
    public Task ConnectionsEmpty() =>
        Verify(Fixtures.Render(MonitorSession.OpenConnections(Fixtures.Empty())));

    /// <summary>
    /// The connection says why its rows offer no retry or cancel.
    /// </summary>
    [Test]
    public Task ConnectionsWatchOnly() =>
        Verify(Fixtures.Render(MonitorSession.OpenConnections(Fixtures.WatchOnly())));

    [Test]
    public Task Filters() =>
        Verify(Fixtures.Render(Fixtures.Filters()));

    [Test]
    public Task FiltersEmpty() =>
        Verify(Fixtures.Render(MonitorSession.OpenFilters(Fixtures.WithBuilds())));

    [Test]
    public Task FiltersError() =>
        Verify(Fixtures.Render(MonitorSession.AddFilter(Fixtures.Filters())));

    [Test]
    public Task ConnectionNew() =>
        Verify(Fixtures.Render(Fixtures.ConnectionNew()));

    [Test]
    public Task ConnectionNewGitHubDevice()
    {
        var state = MonitorSession.FieldChanged(Fixtures.ConnectionNew(), FormFields.Provider, "GitHub Actions");
        state = MonitorSession.FieldChanged(state, FormFields.Auth, nameof(AuthMethod.Device));
        return Verify(Fixtures.Render(state));
    }

    // The note about work or school accounts, which a user with a personal Microsoft account needs
    // before starting a sign in Entra will refuse rather than after.
    [Test]
    public Task ConnectionNewAzureDevOpsBrowser()
    {
        var state = MonitorSession.FieldChanged(Fixtures.ConnectionNew(), FormFields.Provider, "Azure DevOps");
        state = MonitorSession.FieldChanged(state, FormFields.Auth, nameof(AuthMethod.Browser));
        return Verify(Fixtures.Render(state));
    }

    // The same provider with a token, where the note does not apply and would only be noise.
    [Test]
    public Task ConnectionNewAzureDevOpsToken()
    {
        var state = MonitorSession.FieldChanged(Fixtures.ConnectionNew(), FormFields.Provider, "Azure DevOps");
        state = MonitorSession.FieldChanged(state, FormFields.Auth, nameof(AuthMethod.Token));
        return Verify(Fixtures.Render(state));
    }

    [Test]
    public Task ConnectionEdit() =>
        Verify(Fixtures.Render(Fixtures.ConnectionEdit()));

    /// <summary>
    /// What the editor's Remove asks before anything goes. Its Remove sits where Sign in did, so a
    /// second click on the editor's Remove, the fifth button, lands on nothing.
    /// </summary>
    [Test]
    public Task RemoveConnection() =>
        Verify(Fixtures.Render(MonitorSession.OpenRemoveConnection(Fixtures.ConnectionEdit())));

    /// <summary>
    /// The error under the box it is about rather than below the documentation links.
    /// </summary>
    [Test]
    public Task ConnectionValidationError() =>
        Verify(Fixtures.Render(InputApplier.Execute(Fixtures.ConnectionNew(), CommandKind.Save, null, MonitorActions.None, null)));

    /// <summary>
    /// An error the service gave rather than a field, which has nowhere to go but the foot.
    /// </summary>
    [Test]
    public Task ConnectionTestError() =>
        Verify(Fixtures.Render(MonitorSession.SetFormError(Fixtures.ConnectionNew(), new("Unauthorized"))));

    /// <summary>
    /// Under Polling with the interval it is about, rather than under Local below the port.
    /// </summary>
    [Test]
    public Task OptionsError()
    {
        var state = MonitorSession.FieldChanged(MonitorSession.Resize(Fixtures.Options(), 120, 31), FormFields.PollInterval, "1");
        return Verify(Fixtures.Render(InputApplier.Execute(state, CommandKind.Save, null, MonitorActions.None, null)));
    }

    [Test]
    public Task SignInDevice() =>
        Verify(Fixtures.Render(Fixtures.SignInDevice()));

    [Test]
    public Task NeedsAuth() =>
        Verify(Fixtures.Render(Fixtures.NeedsAuth()));

    [Test]
    public Task RateLimited() =>
        Verify(Fixtures.Render(Fixtures.RateLimited()));

    [Test]
    public Task Hidden() =>
        Verify(Fixtures.Render(Fixtures.Hidden()));

    [Test]
    public Task Status() =>
        Verify(Fixtures.Render(MonitorSession.SetStatus(Fixtures.WithBuilds(), "Retrying test.yml #77")));

    [Test]
    public Task OverRun()
    {
        var state = Fixtures.WithBuilds();
        state = MonitorSession.ApplyMedians(
            state,
            ImmutableDictionary<string, TimeSpan>.Empty.Add("gh/DiffEngine/test.yml", TimeSpan.FromMinutes(2)));
        return Verify(Fixtures.Render(state));
    }
}
