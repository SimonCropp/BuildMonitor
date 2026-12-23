/// <summary>
/// Others' open pull requests in the repositories the builds list watches: under a closed header
/// for each repository, after the user's own, whose menu acts on every one under it, and never
/// counted as waiting on the user.
/// </summary>
public class PullRequestOthersTests
{
    static PullRequest Other(int number, string repo, TimeSpan age, PullRequestChecks checks = PullRequestChecks.Passing) =>
        PullRequestFixtures.Make(number, PullRequestRole.Other, repo) with
        {
            Author = "octocat",
            Checks = checks,
            Created = Fixtures.Now - age
        };

    static ImmutableArray<PullRequest> Others() =>
    [
        Other(501, "VerifyTests/Verify", TimeSpan.FromDays(3)),
        Other(502, "VerifyTests/Verify", TimeSpan.FromHours(2), PullRequestChecks.Failing),
        Other(601, "SimonCropp/Polyfill", TimeSpan.FromDays(1), PullRequestChecks.Pending)
    ];

    static SessionState State(params ImmutableArray<PullRequest> others) =>
        MonitorSession.ShowPane(
            MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", [.. PullRequestFixtures.Canonical(), .. others]),
            Pane.PullRequests);

    static int HeaderOf(SessionState state, string repo)
    {
        var rows = PullRequestProjection.Rows(state);
        for (var index = 0; index < rows.Length; index++)
        {
            if (rows[index] is {PullRequest: null} header &&
                header.Repo == repo)
            {
                return index;
            }
        }

        throw new($"No header for {repo}");
    }

    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    static SessionState ClickMenuItem(SessionState state, string label, RecordingActions actions)
    {
        var item = state.Menu!.Items.ToList().FindIndex(_ => _.Label == label);
        if (item < 0)
        {
            throw new($"No {label} in {string.Join(", ", state.Menu.Items.Select(_ => _.Label))}");
        }

        return Apply(state, new(ClickedMenuItem: item), actions);
    }

    /// <summary>
    /// After the user's own, a closed header for each repository, in order of its name, counting
    /// its others, and the list's header counting them last.
    /// </summary>
    [Test]
    public Task UnderAClosedHeaderForEachRepository() =>
        Verify(Fixtures.Render(State(Others())));

    /// <summary>
    /// Opened, a repository's others are the newest first, each naming who opened it.
    /// </summary>
    [Test]
    public Task OpenedTheNewestAreFirst()
    {
        var state = State(Others());
        var header = PullRequestProjection.Rows(state)[HeaderOf(state, "VerifyTests/Verify")];
        return Verify(Fixtures.Render(MonitorSession.ToggleSection(state, header)));
    }

    /// <summary>
    /// A click on a header opens it, as on a section's, and a second closes it.
    /// </summary>
    [Test]
    public async Task AClickOpensAndClosesAHeader()
    {
        var actions = new RecordingActions();
        var state = State(Others());
        var row = HeaderOf(state, "SimonCropp/Polyfill");
        state = Apply(state, new(ClickedRow: row), actions);
        await Assert.That(state.OpenedOtherRepos).Contains("SimonCropp/Polyfill");
        await Assert.That(PullRequestProjection.Rows(state).Any(_ => _.PullRequest?.Number == "601")).IsTrue();
        state = Apply(state, new(ClickedRow: row), actions);
        await Assert.That(state.OpenedOtherRepos).IsEmpty();
    }

    /// <summary>
    /// A header's menu acts on every pull request under it, closed as it is, as on several picked
    /// out, and its own Expand opens it rather than being taken for one of theirs.
    /// </summary>
    [Test]
    public async Task AHeaderMenuActsOnEveryOneUnderIt()
    {
        var actions = new RecordingActions();
        var state = State(Others());
        var row = HeaderOf(state, "VerifyTests/Verify");
        state = Apply(state, new(RightClickedRow: row), actions);
        await Verify(state.Menu!.Items.Select(_ => _.SeparatorAbove ? $"--- {_.Label}" : _.Label))
            .Snapshot(
                """
                [
                  Open 2 pull requests,
                  Open repo,
                  Copy 2 pull request URLs,
                  --- Expand,
                  Refresh,
                  --- Defer 2 pull requests for 1 day,
                  Defer 2 pull requests for 3 days,
                  Defer 2 pull requests for 7 days,
                  --- Exclude repo: VerifyTests/Verify,
                  Exclude org: VerifyTests
                ]
                """);

        ClickMenuItem(state, "Open 2 pull requests", actions);
        await Verify(actions.Calls)
            .Snapshot(
                """
                [
                  OpenUrl https://github.com/VerifyTests/Verify/pull/502,
                  OpenUrl https://github.com/VerifyTests/Verify/pull/501
                ]
                """);

        state = Apply(state, new(RightClickedRow: row), actions);
        state = ClickMenuItem(state, "Expand", actions);
        await Assert.That(state.OpenedOtherRepos).Contains("VerifyTests/Verify");
    }

    /// <summary>
    /// Excluding the repository from a header drops its others, and its builds with them.
    /// </summary>
    [Test]
    public async Task AHeaderExcludesItsRepository()
    {
        var actions = new RecordingActions();
        var state = State(Others());
        state = Apply(state, new(RightClickedRow: HeaderOf(state, "SimonCropp/Polyfill")), actions);
        state = ClickMenuItem(state, "Exclude repo: SimonCropp/Polyfill", actions);
        await Assert.That(PullRequestList.Shown(state).Any(_ => _.RepoName == "SimonCropp/Polyfill")).IsFalse();
        await Assert.That(actions.Calls).Contains("SaveSettings");
    }

    /// <summary>
    /// Someone else's failing is its author's to move, so it lights neither the tab nor the list an
    /// assistant is told waits on the user.
    /// </summary>
    [Test]
    public async Task OthersWaitOnNobody()
    {
        var state = MonitorSession.ShowPane(
            MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", Others()),
            Pane.PullRequests);
        var screen = ScreenBuilder.Build(state, Fixtures.Now);
        var tab = screen.Panes!.Tabs.Single(_ => _.Pane == Pane.PullRequests);
        await Assert.That(tab.Attention).IsFalse();
        await Assert.That(tab.Count).IsEqualTo("0 to review, 0 yours, 3 others");
        await Assert.That(Snapshot.PullRequests(state).PullRequests).IsEmpty();
    }

    /// <summary>
    /// Turned off, others' are gone at once, rather than at the next poll.
    /// </summary>
    [Test]
    public async Task TheOptionOffHidesThem()
    {
        var state = State(Others());
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            ShowOtherPullRequests = false
        });
        await Assert.That(PullRequestProjection.Rows(state).Any(_ => _.Section == PullRequestSection.Others)).IsFalse();
        await Assert.That(PullRequestList.Watched(state, "gh")).IsEmpty();
    }

    /// <summary>
    /// A filter typed opens a closed header, as it opens a closed section.
    /// </summary>
    [Test]
    public async Task AFilterOpensAClosedHeader()
    {
        var state = MonitorSession.Search(State(Others()), "Change 601");
        await Assert.That(PullRequestProjection.Rows(state).Select(_ => _.PullRequest?.Number ?? _.Name))
            .IsEquivalentTo(["Others · Polyfill", "601"]);
    }

    /// <summary>
    /// A header a filter opened closes on a click, without opening it for when the filter is gone.
    /// </summary>
    [Test]
    public async Task AClickClosesAHeaderAFilterOpened()
    {
        var actions = new RecordingActions();
        var state = MonitorSession.Search(State(Others()), "Change 601");
        state = Apply(state, new(ClickedRow: 0), actions);
        await Assert.That(PullRequestProjection.Rows(state).Select(_ => _.PullRequest?.Number ?? _.Name))
            .IsEquivalentTo(["Others · Polyfill"]);
        await Assert.That(state.OpenedOtherRepos).IsEmpty();
    }

    /// <summary>
    /// Two repositories of one name under different owners are told apart by their whole names.
    /// </summary>
    [Test]
    public async Task OneShortNameForTwoRepositoriesNamesBothWhole()
    {
        var state = State(
            Other(701, "VerifyTests/Verify", TimeSpan.FromHours(1)),
            Other(702, "jdoe/Verify", TimeSpan.FromHours(1)),
            Other(703, "SimonCropp/Polyfill", TimeSpan.FromHours(1)));
        await Assert.That(PullRequestProjection.Rows(state).Where(_ => _.Section == PullRequestSection.Others).Select(_ => _.Name))
            .IsEquivalentTo(["Others · jdoe/Verify", "Others · Polyfill", "Others · VerifyTests/Verify"]);
    }

    /// <summary>
    /// One connection listing a pull request as someone else's gives way to another listing it as
    /// the user's, whichever was polled first, so it shows once, where it waits on the user.
    /// </summary>
    [Test]
    public async Task AnOtherGivesWayToTheUsersOwn()
    {
        var url = "https://github.com/VerifyTests/Verify/pull/1412";
        var state = PullRequestFixtures.Watching();
        // A second account on the same host, as a work one beside a personal one.
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            Connections =
            [
                .. state.Settings.Connections, Fixtures.GitHub with
                {
                    Id = "work",
                    Name = "Work"
                }
            ]
        });
        state = MonitorSession.ApplyPullRequests(state, "gh", [Other(1412, "VerifyTests/Verify", TimeSpan.FromHours(1))]);
        state = MonitorSession.ApplyPullRequests(state, "work", [PullRequestFixtures.Make(1412, connectionId: "work")]);
        await Assert.That(state.PullRequests.Where(_ => _.Url == url).Select(_ => _.Role)).IsEquivalentTo([PullRequestRole.Review]);
    }

    /// <summary>
    /// The repositories watched are those of the connection's builds the filters leave, each once,
    /// and none of a build whose service names no repository address.
    /// </summary>
    [Test]
    public async Task WatchedAreTheConnectionsFilteredRepositories()
    {
        static Build Run(string pipeline, string repo) =>
            Fixtures.Build("gh", pipeline, pipeline, repo, "main", "1", BuildStatus.Succeeded, started: Fixtures.Now - TimeSpan.FromHours(1), finished: Fixtures.Now);

        var state = MonitorSession.ApplyPoll(
            PullRequestFixtures.Watching(),
            "gh",
            [],
            [Run("a", "VerifyTests/Verify"), Run("b", "VerifyTests/Verify"), Run("c", "SimonCropp/Polyfill"), Run("d", "nightly")],
            Fixtures.Now);
        await Assert.That(PullRequestList.Watched(state, "gh").Select(_ => _.Name))
            .IsEquivalentTo(["SimonCropp/Polyfill", "VerifyTests/Verify"]);

        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            Filters = [new(FilterKind.Exact, FilterTarget.Repo, "SimonCropp/Polyfill")]
        });
        await Assert.That(PullRequestList.Watched(state, "gh").Select(_ => _.Name)).IsEquivalentTo(["VerifyTests/Verify"]);
        await Assert.That(PullRequestList.Watched(state, "other")).IsEmpty();
    }

    /// <summary>
    /// A repository whose only builds are those of the user's own pull requests is one they
    /// contribute to, not one they watch. One build that is not is enough to watch it, whether or
    /// not its service names a default branch, which many do not.
    /// </summary>
    [Test]
    public async Task ARepositoryOnlyContributedToIsNotWatched()
    {
        static Build Run(string pipeline, string repo, string? defaultBranch, bool ownPullRequestsOnly) =>
            Fixtures.Build("gh", pipeline, pipeline, repo, "fix", "1", BuildStatus.Failed, started: Fixtures.Now - TimeSpan.FromHours(1), finished: Fixtures.Now) with
            {
                DefaultBranch = defaultBranch,
                OwnPullRequestsOnly = ownPullRequestsOnly
            };

        var state = MonitorSession.ApplyPoll(
            PullRequestFixtures.Watching(),
            "gh",
            [],
            [
                Run("a", "dotnet/sdk", null, true),
                Run("b", "dotnet/sdk", null, true),
                Run("c", "VerifyTests/Verify", null, false),
                Run("d", "SimonCropp/Polyfill", null, true),
                Run("e", "SimonCropp/Polyfill", "main", false)
            ],
            Fixtures.Now);
        await Assert.That(PullRequestList.Watched(state, "gh").Select(_ => _.Name))
            .IsEquivalentTo(["SimonCropp/Polyfill", "VerifyTests/Verify"]);
        await Assert.That(state.Builds.Count(_ => _.RepoName == "dotnet/sdk")).IsEqualTo(2);
    }
}
