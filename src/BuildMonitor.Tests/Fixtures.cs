/// <summary>
/// The canonical states every screen and applier test starts from. One clock, one window size,
/// three connections that between them cover a running build with a history estimate, a provider
/// estimate, a failure with a pull request, a queued build and a deployment.
/// </summary>
static class Fixtures
{
    public static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    public static readonly Connection GitHub = new()
    {
        Id = "gh",
        ProviderId = "github",
        Name = "GitHub",
        Auth = AuthMethod.Token
    };

    public static readonly Connection Jenkins = new()
    {
        Id = "jenkins",
        ProviderId = "jenkins",
        Name = "Jenkins",
        Server = "https://jenkins.example.com",
        User = "simon",
        Auth = AuthMethod.Token
    };

    public static readonly Connection Octopus = new()
    {
        Id = "octo",
        ProviderId = "octopus",
        Name = "Octopus",
        Server = "https://octopus.example.com",
        Auth = AuthMethod.Token
    };

    public static Settings Settings() =>
        new()
        {
            Connections = [GitHub, Jenkins, Octopus],
            // Every pass grouped, as the fixtures' groups were drawn: the default keeps the newest
            // few out of their groups, and the fixtures hold only a few. RecentPassesTests covers it.
            RecentPasses = 0,
            // The builds alone, as the page is drawn for a service that cannot list pull requests:
            // on, the GitHub connection would put every builds snapshot behind a tab. The pull
            // request tests turn it on through PullRequestFixtures.Watching.
            ShowPullRequests = false
        };

    public static SessionState Empty() =>
        MonitorSession.Resize(SessionState.Start(new()), 120, 30);

    public static SessionState Connected() =>
        MonitorSession.Resize(SessionState.Start(Settings()), 120, 30);

    public static SessionState WithBuilds()
    {
        var state = Connected();
        state = MonitorSession.ApplyPoll(state, GitHub.Id, [], GitHubBuilds(), Now - TimeSpan.FromSeconds(12));
        state = MonitorSession.ApplyPoll(state, Jenkins.Id, [], JenkinsBuilds(), Now - TimeSpan.FromSeconds(40));
        state = MonitorSession.ApplyPoll(state, Octopus.Id, [], OctopusBuilds(), Now - TimeSpan.FromSeconds(5));
        return MonitorSession.ApplyMedians(
            state,
            ImmutableDictionary<string, TimeSpan>.Empty
                .Add("gh/DiffEngine/test.yml", TimeSpan.FromMinutes(6)));
    }

    public static ImmutableArray<Build> GitHubBuilds() =>
    [
        Build(
            GitHub.Id,
            "DiffEngine/test.yml",
            "test.yml",
            "VerifyTests/DiffEngine",
            "main",
            "1234",
            BuildStatus.Running,
            started: Now - TimeSpan.FromMinutes(3),
            branchUrl: "https://github.com/VerifyTests/DiffEngine/tree/main",
            commitMessage: "Fix the thing",
            author: "SimonCropp",
            sha: "0123456789abcdef"),
        Build(
            GitHub.Id,
            "Verify/test.yml",
            "test.yml",
            "VerifyTests/Verify",
            "feature/inline",
            "77",
            BuildStatus.Failed,
            started: Now - TimeSpan.FromMinutes(30),
            finished: Now - TimeSpan.FromMinutes(25),
            branchUrl: "https://github.com/VerifyTests/Verify/tree/feature/inline",
            pullRequest: "42",
            pullRequestUrl: "https://github.com/VerifyTests/Verify/pull/42",
            commitMessage: "Inline snapshots\n\nlonger description",
            author: "SimonCropp"),
        Build(
            GitHub.Id,
            "Verify/test.yml",
            "test.yml",
            "VerifyTests/Verify",
            "main",
            "76",
            BuildStatus.Succeeded,
            started: Now - TimeSpan.FromHours(2),
            finished: Now - TimeSpan.FromHours(2) + TimeSpan.FromMinutes(5),
            branchUrl: "https://github.com/VerifyTests/Verify/tree/main"),
        Build(
            GitHub.Id,
            "DiffEngine/docs.yml",
            "docs.yml",
            "VerifyTests/DiffEngine",
            "main",
            "300",
            BuildStatus.Succeeded,
            started: Now - TimeSpan.FromDays(1),
            finished: Now - TimeSpan.FromDays(1) + TimeSpan.FromMinutes(1),
            branchUrl: "https://github.com/VerifyTests/DiffEngine/tree/main")
    ];

    /// <summary>
    /// <see cref="GitHubBuilds"/> as a provider that knows each repository's default branch reports
    /// them: every run carries main, so Verify's own run is its passing main and its failing pull
    /// request is another branch's.
    /// </summary>
    public static ImmutableArray<Build> GitHubBuildsOnMain() =>
    [
        .. GitHubBuilds().Select(_ => _ with
        {
            DefaultBranch = "main"
        })
    ];

    /// <summary>
    /// A pipeline that builds each tag beside main: the 1.7.5 release failed three hours ago, and
    /// main and then the 1.7.6 tag, #543 and last, have passed since.
    /// </summary>
    public static ImmutableArray<Build> Releases() =>
    [
        Release("1.7.5", "540", BuildStatus.Failed, TimeSpan.FromHours(3)),
        Release("main", "542", BuildStatus.Succeeded, TimeSpan.FromMinutes(31)),
        Release("1.7.6", "543", BuildStatus.Succeeded, TimeSpan.FromMinutes(30))
    ];

    public static Build Release(string name, string run, BuildStatus status, TimeSpan ago) =>
        Build(
            GitHub.Id,
            "Lode/build.yml",
            "build.yml",
            "SimonCropp/Lode",
            name,
            run,
            status,
            started: Now - ago,
            finished: Now - ago + TimeSpan.FromMinutes(10)) with
        {
            DefaultBranch = "main"
        };

    /// <summary>
    /// <see cref="GitHubBuilds"/> with DiffEngine's main pushed again while #1234 still runs, so
    /// #1235 waits behind it, as a deploy waits on the one before it in its concurrency group.
    /// </summary>
    public static ImmutableArray<Build> GitHubBuildsWithBlockedRun() =>
        GitHubBuilds()
            .Add(
                Build(
                    GitHub.Id,
                    "DiffEngine/test.yml",
                    "test.yml",
                    "VerifyTests/DiffEngine",
                    "main",
                    "1235",
                    BuildStatus.Queued,
                    queued: Now - TimeSpan.FromMinutes(1),
                    branchUrl: "https://github.com/VerifyTests/DiffEngine/tree/main",
                    commitMessage: "Fix the other thing",
                    author: "SimonCropp"));

    public static SessionState WithBlockedRun() =>
        MonitorSession.ApplyPoll(WithBuilds(), GitHub.Id, [], GitHubBuildsWithBlockedRun(), Now - TimeSpan.FromSeconds(12));

    /// <summary>
    /// <see cref="WithBuilds"/> with <see cref="GitHubBuildsOnMain"/> for the GitHub connection.
    /// </summary>
    public static SessionState WithDefaultBranches() =>
        MonitorSession.ApplyPoll(WithBuilds(), GitHub.Id, [], GitHubBuildsOnMain(), Now - TimeSpan.FromSeconds(12));

    /// <summary>
    /// <see cref="WithDefaultBranches"/> with Verify's pull requests at every stage: a Dependabot
    /// update running, one queued, feature/inline failing as before, and two that passed. The three
    /// still going or broken are lanes under Verify's own row, the two that passed fold into it.
    /// </summary>
    public static SessionState WithLanes()
    {
        const string dependabot = "dependabot/nuget/src/Polyfill-9.1.0";
        ImmutableArray<Build> lanes =
        [
            Build(
                GitHub.Id,
                "Verify/test.yml",
                "test.yml",
                "VerifyTests/Verify",
                dependabot,
                "80",
                BuildStatus.Running,
                started: Now - TimeSpan.FromMinutes(2),
                branchUrl: $"https://github.com/VerifyTests/Verify/tree/{dependabot}",
                pullRequest: "45",
                pullRequestUrl: "https://github.com/VerifyTests/Verify/pull/45",
                commitMessage: "Bump Polyfill from 9.0.0 to 9.1.0",
                author: "dependabot[bot]"),
            Build(
                GitHub.Id,
                "Verify/test.yml",
                "test.yml",
                "VerifyTests/Verify",
                "feature/docs",
                "79",
                BuildStatus.Queued,
                queued: Now - TimeSpan.FromMinutes(1),
                branchUrl: "https://github.com/VerifyTests/Verify/tree/feature/docs",
                pullRequest: "44",
                pullRequestUrl: "https://github.com/VerifyTests/Verify/pull/44",
                commitMessage: "Document inline snapshots",
                author: "SimonCropp"),
            Build(
                GitHub.Id,
                "Verify/test.yml",
                "test.yml",
                "VerifyTests/Verify",
                "feature/cleanup",
                "78",
                BuildStatus.Succeeded,
                started: Now - TimeSpan.FromMinutes(50),
                finished: Now - TimeSpan.FromMinutes(45),
                branchUrl: "https://github.com/VerifyTests/Verify/tree/feature/cleanup",
                pullRequest: "43",
                pullRequestUrl: "https://github.com/VerifyTests/Verify/pull/43",
                author: "SimonCropp"),
            Build(
                GitHub.Id,
                "Verify/test.yml",
                "test.yml",
                "VerifyTests/Verify",
                "feature/old",
                "70",
                BuildStatus.Succeeded,
                started: Now - TimeSpan.FromDays(3),
                finished: Now - TimeSpan.FromDays(3) + TimeSpan.FromMinutes(5),
                branchUrl: "https://github.com/VerifyTests/Verify/tree/feature/old",
                author: "SimonCropp")
        ];
        return MonitorSession.ApplyPoll(
            WithBuilds(),
            GitHub.Id,
            [],
            [
                .. GitHubBuildsOnMain(),
                .. lanes.Select(_ => _ with
                {
                    DefaultBranch = "main"
                })
            ],
            Now - TimeSpan.FromSeconds(12));
    }

    /// <summary>
    /// <see cref="WithPrefixGroup"/> knowing each repository's default branch, with a pull request
    /// running on nuget.yml: nuget.yml leaves the group to have its lane under it, and the group
    /// keeps its other two members.
    /// </summary>
    public static SessionState WithLaneInAPrefixGroup()
    {
        var state = WithPrefixGroup();
        return MonitorSession.ApplyPoll(
            state,
            GitHub.Id,
            [],
            [
                .. state.Builds
                    .Where(_ => _.ConnectionId == GitHub.Id)
                    .Select(_ => _ with
                    {
                        DefaultBranch = "main"
                    }),
                Build(
                        GitHub.Id,
                        "Verify/nuget.yml",
                        "nuget.yml",
                        "VerifyTests/Verify",
                        "feature/pack",
                        "13",
                        BuildStatus.Running,
                        started: Now - TimeSpan.FromMinutes(4),
                        branchUrl: "https://github.com/VerifyTests/Verify/tree/feature/pack",
                        pullRequest: "46",
                        pullRequestUrl: "https://github.com/VerifyTests/Verify/pull/46") with
                    {
                        DefaultBranch = "main"
                    }
            ],
            Now - TimeSpan.FromSeconds(12));
    }

    public static ImmutableArray<Build> JenkinsBuilds() =>
    [
        Build(
            Jenkins.Id,
            "build-all",
            "Build all",
            "build-all",
            "main",
            "501",
            BuildStatus.Running,
            started: Now - TimeSpan.FromMinutes(1),
            estimate: new(TimeSpan.FromMinutes(5), null, null),
            canCancel: true,
            canRetry: false),
        Build(
            Jenkins.Id,
            "nightly",
            "Nightly",
            "nightly",
            null,
            "88",
            BuildStatus.Queued,
            queued: Now - TimeSpan.FromSeconds(30),
            canCancel: true,
            canRetry: false)
    ];

    public static ImmutableArray<Build> OctopusBuilds() =>
    [
        Build(
            Octopus.Id,
            "Projects-1",
            "Deploy Web",
            "Deploy Web",
            null,
            "12",
            BuildStatus.Running,
            started: Now - TimeSpan.FromSeconds(90),
            estimate: new(null, 40, TimeSpan.FromSeconds(135)),
            canRetry: false,
            canCancel: true)
    ];

    public static Build Build(
        string connectionId,
        string pipelineId,
        string pipelineName,
        string repo,
        string? branch,
        string run,
        BuildStatus status,
        DateTimeOffset? queued = null,
        DateTimeOffset? started = null,
        DateTimeOffset? finished = null,
        ProviderEstimate? estimate = null,
        string? branchUrl = null,
        string? pullRequest = null,
        string? pullRequestUrl = null,
        string? commitMessage = null,
        string? author = null,
        string? sha = null,
        bool canRetry = true,
        bool canCancel = true,
        string? projectGroup = null) =>
        new(
            connectionId,
            pipelineId,
            pipelineName,
            repo,
            branch,
            run,
            status,
            null,
            queued ?? started,
            started,
            finished,
            estimate,
            $"https://example.com/{connectionId}/{pipelineId}/{run}",
            branchUrl,
            pullRequest,
            pullRequestUrl,
            sha,
            commitMessage,
            author,
            status is BuildStatus.Queued or BuildStatus.Running ? canRetry && false : canRetry,
            status is BuildStatus.Queued or BuildStatus.Running && canCancel,
            run,
            $"https://example.com/{connectionId}/{pipelineId}",
            // A repository named "owner/name" is one the provider knows the address of, as GitHub,
            // GitLab and Bitbucket do; one named after a job or a project, as Jenkins and Octopus
            // name theirs, has none, so those rows draw their name as plain text.
            repo.Contains('/') ? $"https://github.com/{repo}" : null,
            projectGroup);

    public static readonly GroupKey VerifyPassing = new("Verify");

    public static int RowOf(SessionState state, Func<Row, bool> match)
    {
        var rows = RowProjection.Rows(state);
        for (var index = 0; index < rows.Length; index++)
        {
            if (match(rows[index]))
            {
                return index;
            }
        }

        throw new("No row matches");
    }

    /// <summary>
    /// Verify gains two green workflows beside its failing one, so the green pair shares a closed
    /// group while DiffEngine's single green workflow keeps its own row.
    /// </summary>
    public static SessionState WithGreenProject() =>
        MonitorSession.ApplyPoll(
            WithBuilds(),
            GitHub.Id,
            [],
            [
                .. GitHubBuilds(),
                Build(
                    GitHub.Id,
                    "Verify/docs.yml",
                    "docs.yml",
                    "VerifyTests/Verify",
                    "main",
                    "40",
                    BuildStatus.Succeeded,
                    started: Now - TimeSpan.FromHours(3),
                    finished: Now - TimeSpan.FromHours(3) + TimeSpan.FromMinutes(2),
                    branchUrl: "https://github.com/VerifyTests/Verify/tree/main"),
                Build(
                    GitHub.Id,
                    "Verify/nuget.yml",
                    "nuget.yml",
                    "VerifyTests/Verify",
                    "main",
                    "12",
                    BuildStatus.Succeeded,
                    started: Now - TimeSpan.FromHours(5),
                    finished: Now - TimeSpan.FromHours(5) + TimeSpan.FromMinutes(4),
                    branchUrl: "https://github.com/VerifyTests/Verify/tree/main")
            ],
            Now - TimeSpan.FromSeconds(12));

    /// <summary>
    /// <see cref="WithBuilds"/> plus one push to a pull request of Verify with a workflow per check:
    /// three running, one queued, one passed and one failed at the push's commit, so the running
    /// and queued share a run set that counts the other two. Beside them, a run of the same branch
    /// at an earlier commit, which is not the push, and one naming no commit at all.
    /// </summary>
    public static SessionState WithPullRequestPush()
    {
        const string branch = "simon/argument-polyfills";

        return MonitorSession.ApplyPoll(
            WithBuilds(),
            GitHub.Id,
            [],
            [
                .. GitHubBuilds(),
                PullRequestCheck("build.yml", "301", BuildStatus.Running, TimeSpan.FromMinutes(8)),
                PullRequestCheck("codeql.yml", "302", BuildStatus.Running, TimeSpan.FromMinutes(2)),
                PullRequestCheck("docs.yml", "303", BuildStatus.Running, TimeSpan.FromMinutes(5)),
                PullRequestCheck("pdf.yml", "304", BuildStatus.Queued),
                PullRequestCheck("lint.yml", "305", BuildStatus.Succeeded, TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(1)),
                PullRequestCheck("vsix.yml", "306", BuildStatus.Failed, TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(3)),
                PullRequestCheck("bench.yml", "290", BuildStatus.Running, TimeSpan.FromMinutes(30), sha: "beef"),
                Build(
                    GitHub.Id,
                    "Verify/nightly.yml",
                    "nightly.yml",
                    "VerifyTests/Verify",
                    branch,
                    "88",
                    BuildStatus.Running,
                    started: Now - TimeSpan.FromMinutes(1))
            ],
            Now - TimeSpan.FromSeconds(12));
    }

    /// <summary>
    /// <see cref="WithBuilds"/> plus one push to a pull request of Verify whose five checks have
    /// finished, all passing unless <paramref name="lint"/> says otherwise, and a pass of Verify's
    /// nuget.yml on main since, newer than any of them. As many recent passes keep a row of their
    /// own as <paramref name="recentPasses"/> says.
    /// </summary>
    public static SessionState WithPassedPullRequestPush(int recentPasses = 5, BuildStatus lint = BuildStatus.Succeeded)
    {
        var state = MonitorSession.ApplyPoll(
            WithBuilds(),
            GitHub.Id,
            [],
            [
                .. GitHubBuilds(),
                PullRequestCheck("build.yml", "301", BuildStatus.Succeeded, TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(6)),
                PullRequestCheck("codeql.yml", "302", BuildStatus.Succeeded, TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(4)),
                PullRequestCheck("docs.yml", "303", BuildStatus.Succeeded, TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(2)),
                PullRequestCheck("pdf.yml", "304", BuildStatus.Succeeded, TimeSpan.FromMinutes(7), TimeSpan.FromMinutes(3)),
                PullRequestCheck("lint.yml", "305", lint, TimeSpan.FromMinutes(7), TimeSpan.FromMinutes(1)),
                Build(
                    GitHub.Id,
                    "Verify/nuget.yml",
                    "nuget.yml",
                    "VerifyTests/Verify",
                    "main",
                    "12",
                    BuildStatus.Succeeded,
                    started: Now - TimeSpan.FromMinutes(1),
                    finished: Now - TimeSpan.FromSeconds(30),
                    branchUrl: "https://github.com/VerifyTests/Verify/tree/main")
            ],
            Now - TimeSpan.FromSeconds(12));
        return state with
        {
            Settings = state.Settings with
            {
                RecentPasses = recentPasses
            }
        };
    }

    /// <summary>
    /// One check of the push to Verify's pull request 1500, at <paramref name="sha"/>.
    /// </summary>
    static Build PullRequestCheck(string workflow, string run, BuildStatus status, TimeSpan? started = null, TimeSpan? took = null, string sha = "f00d") =>
        Build(
            GitHub.Id,
            $"Verify/{workflow}",
            workflow,
            "VerifyTests/Verify",
            "simon/argument-polyfills",
            run,
            status,
            // As GitHub gives them: a run that has started was queued when it started, the
            // attempt being both. A queue time of its own only for the run still waiting.
            queued: started is null ? Now - TimeSpan.FromMinutes(9) : null,
            started: Now - started,
            finished: took is null ? null : Now - started + took,
            branchUrl: "https://github.com/VerifyTests/Verify/tree/simon/argument-polyfills",
            pullRequest: "1500",
            pullRequestUrl: "https://github.com/VerifyTests/Verify/pull/1500",
            commitMessage: "Argument polyfills",
            author: "Simon Cropp",
            sha: sha);

    /// <summary>
    /// <see cref="WithBuilds"/> plus a Dependabot pull request failing on a pipeline of its own, so the
    /// poll announces it. The package is short enough that only the full branch name overflows the
    /// status verb's branch column.
    /// </summary>
    public static SessionState WithDependabotFailure()
    {
        const string branch = "dependabot/nuget/src/Polyfill-9.1.0";
        return MonitorSession.ApplyPoll(
            WithBuilds(),
            GitHub.Id,
            [],
            [
                .. GitHubBuilds(),
                Build(
                    GitHub.Id,
                    "Reports/build.yml",
                    "build.yml",
                    "VerifyTests/Reports",
                    branch,
                    "9",
                    BuildStatus.Failed,
                    started: Now - TimeSpan.FromMinutes(10),
                    finished: Now - TimeSpan.FromMinutes(8),
                    branchUrl: $"https://github.com/VerifyTests/Reports/tree/{branch}",
                    author: "dependabot[bot]")
            ],
            Now - TimeSpan.FromSeconds(12));
    }

    /// <summary>
    /// Two passing Octopus deployments the server itself files under one project group, which
    /// groups them although their projects are named apart and nobody typed a prefix.
    /// </summary>
    public static SessionState WithProjectGroup() =>
        MonitorSession.ApplyPoll(
            WithBuilds(),
            Octopus.Id,
            [],
            [
                .. OctopusBuilds(),
                Build(
                    Octopus.Id,
                    "Projects-2",
                    "Deploy Api",
                    "Deploy Api",
                    "Production",
                    "8",
                    BuildStatus.Succeeded,
                    started: Now - TimeSpan.FromHours(6),
                    finished: Now - TimeSpan.FromHours(6) + TimeSpan.FromMinutes(2),
                    canRetry: false,
                    projectGroup: "Storefront"),
                Build(
                    Octopus.Id,
                    "Projects-3",
                    "Deploy Database",
                    "Deploy Database",
                    "Production",
                    "4",
                    BuildStatus.Succeeded,
                    started: Now - TimeSpan.FromHours(7),
                    finished: Now - TimeSpan.FromHours(7) + TimeSpan.FromMinutes(1),
                    canRetry: false,
                    projectGroup: "Storefront")
            ],
            Now - TimeSpan.FromSeconds(5));

    public static readonly GroupKey StorefrontPassing = new("Storefront");

    /// <summary>
    /// <see cref="WithGreenProject"/> plus a second repository of the same family and "Verify"
    /// named as a group prefix: the two repositories share one group although neither name is the
    /// other's, while DiffEngine's passing workflow keeps the row of its own.
    /// </summary>
    public static SessionState WithPrefixGroup()
    {
        var state = WithGreenProject();
        state = MonitorSession.ApplySettings(
            state,
            state.Settings with
            {
                GroupPrefixes = ["Verify"]
            });
        return MonitorSession.ApplyPoll(
            state,
            GitHub.Id,
            [],
            [
                .. state.Builds.Where(_ => _.ConnectionId == GitHub.Id),
                Build(
                    GitHub.Id,
                    "VerifyXunit/test.yml",
                    "test.yml",
                    "VerifyTests/VerifyXunit",
                    "main",
                    "21",
                    BuildStatus.Succeeded,
                    started: Now - TimeSpan.FromHours(4),
                    finished: Now - TimeSpan.FromHours(4) + TimeSpan.FromMinutes(3),
                    branchUrl: "https://github.com/VerifyTests/VerifyXunit/tree/main")
            ],
            Now - TimeSpan.FromSeconds(12));
    }

    /// <summary>
    /// <see cref="WithGreenProject"/> plus a failing release workflow, so Verify has an open red
    /// group of two beside its closed green one.
    /// </summary>
    /// <summary>
    /// A second failing workflow of the project that already has one, which is the case that used
    /// to be folded into a group. Each keeps a row of its own; the project's passing workflows are
    /// still the one closed group.
    /// </summary>
    public static SessionState WithTwoFailures()
    {
        var state = WithGreenProject();
        return MonitorSession.ApplyPoll(
            state,
            GitHub.Id,
            [],
            [
                .. state.Builds.Where(_ => _.ConnectionId == GitHub.Id),
                Build(
                    GitHub.Id,
                    "Verify/release.yml",
                    "release.yml",
                    "VerifyTests/Verify",
                    "main",
                    "9",
                    BuildStatus.Failed,
                    started: Now - TimeSpan.FromHours(1),
                    finished: Now - TimeSpan.FromMinutes(50),
                    branchUrl: "https://github.com/VerifyTests/Verify/tree/main")
            ],
            Now - TimeSpan.FromSeconds(12));
    }

    /// <summary>
    /// Only GitHub. Rows still carry the provider icon, since it is also the link to the pipeline.
    /// </summary>
    public static SessionState SingleProvider()
    {
        var state = MonitorSession.Resize(SessionState.Start(new()
        {
            Connections = [GitHub],
            // The builds page alone, as Settings() draws it, for the reason given there.
            ShowPullRequests = false
        }), 120, 30);
        return MonitorSession.ApplyPoll(state, GitHub.Id, [], GitHubBuilds(), Now - TimeSpan.FromSeconds(12));
    }

    public static SessionState ConnectionErrors() =>
        MonitorSession.SetHealth(RateLimited(), Jenkins.Id, ConnectionHealth.Error, "500 Internal Server Error");

    public static SessionState WithMenu() =>
        MonitorSession.OpenMenu(WithBuilds(), 2);

    public static readonly ImmutableArray<Pipeline> GitHubPipelines =
    [
        new("DiffEngine/test.yml", "test.yml", "VerifyTests/DiffEngine", "VerifyTests/DiffEngine", "https://github.com/VerifyTests/DiffEngine"),
        new("DiffEngine/docs.yml", "docs.yml", "VerifyTests/DiffEngine", "VerifyTests/DiffEngine", "https://github.com/VerifyTests/DiffEngine"),
        new("Verify/test.yml", "test.yml", "VerifyTests/Verify", "VerifyTests/Verify", "https://github.com/VerifyTests/Verify")
    ];

    /// <summary>
    /// The GitHub connection found able only to watch, by a cycle that fetched nothing, so its rows
    /// offer no retry or cancel while the other connections' still do.
    /// </summary>
    public static SessionState WatchOnly() =>
        MonitorSession.ApplyFetch(
            WithBuilds(),
            GitHub.Id,
            new(GitHubPipelines, [], [], [], ConnectionHealth.Ok, null, null, BuildAccess.Watch),
            Now);

    /// <summary>
    /// Eight rows in a body of six, with the last selected, so the first two scroll away.
    /// </summary>
    public static SessionState Scrolled() =>
        MonitorSession.SelectRow(MonitorSession.Resize(WithTwoFailures(), 120, 12), 7);

    public static SessionState Narrow() =>
        MonitorSession.Resize(WithBuilds(), 80, 30);

    /// <summary>
    /// Two of the watched repositories checked out under the code directory, so their rows carry
    /// the open folder chip and the rest do not. DiffEngine matches on its origin, build-all on
    /// the folder's name, which is all Jenkins reports.
    /// </summary>
    public static SessionState WithLocalRepos() =>
        MonitorSession.ApplyLocalRepos(WithBuilds(), LocalRepoIndex(), "/code");

    /// <summary>
    /// The code directory set, as well as the checkouts found under it. The setting is what the
    /// tray menu's Open code directory keys off, and it is unset in every other fixture, so no
    /// other snapshot carries that item.
    /// </summary>
    public static SessionState WithCodeDirectory() =>
        MonitorSession.ApplySettings(
            WithLocalRepos(),
            Settings() with
            {
                CodeDirectory = "/code"
            });

    /// <summary>
    /// Verify checked out as well, so the one failing row is also a row with a checkout. That is
    /// the only shape that carries the triage chip, and no other fixture has it: adding Verify to
    /// <see cref="LocalRepoIndex"/> instead would move every folder chip snapshot and both native
    /// baselines, which only CI rasterisers can regenerate.
    /// </summary>
    public static SessionState WithTriageableFailure() =>
        MonitorSession.ApplyLocalRepos(
            WithBuilds(),
            LocalRepos.Index(
            [
                new("/code/DiffEngine", "DiffEngine", "VerifyTests/DiffEngine"),
                new("/code/build-all", "build-all", null),
                new("/code/Verify", "Verify", "VerifyTests/Verify")
            ]),
            "/code");

    /// <summary>
    /// <see cref="WithLocalRepos"/> on a machine with GitHub Desktop, so Verify, the one GitHub
    /// repository not checked out, offers a clone where DiffEngine offers its folder. Its own
    /// fixture for the reason <see cref="WithTriageableFailure"/> is: found on the folder one, it
    /// would move every snapshot that fixture draws and both native baselines.
    /// </summary>
    public static SessionState WithGitHubDesktop() =>
        MonitorSession.FoundGitHubDesktop(WithLocalRepos(), true);

    /// <summary>
    /// <see cref="WithTriageableFailure"/> with its triage started and still collecting, the only
    /// shape that carries the busy chip. Wide enough that the chip is drawn in the row rather than
    /// left in the drop down, which is where the hundred and twenty columns of the fixture it is
    /// built on put it.
    /// </summary>
    public static SessionState Triaging()
    {
        var state = MonitorSession.Resize(WithTriageableFailure(), 160, 30);
        return MonitorSession.StartTriage(state, state.Builds.Single(_ => _.Status == BuildStatus.Failed));
    }

    public static readonly Connection TeamCity = new()
    {
        Id = "tc",
        ProviderId = "teamcity",
        Name = "TeamCity",
        Server = "https://teamcity.example.com",
        Auth = AuthMethod.Token
    };

    /// <summary>
    /// A connection on the one kind of service whose queue can be reordered, holding a queued build
    /// and a running one. Only the queued row carries Run next: the running one has left the queue,
    /// and every other fixture is on a service with no such call, so no other snapshot moves.
    /// <para>
    /// A connection of its own rather than a fourth in <see cref="Settings"/>, for the reason
    /// <see cref="WithTriageableFailure"/> is separate: a fixture every other snapshot shares
    /// cannot gain a row without moving all of them.
    /// </para>
    /// </summary>
    public static SessionState WithQueuePriority()
    {
        var state = MonitorSession.Resize(SessionState.Start(new()
        {
            Connections = [TeamCity]
        }), 120, 30);
        return MonitorSession.ApplyPoll(
            state,
            TeamCity.Id,
            [],
            [
                Build(
                    TeamCity.Id,
                    "Verify_Build",
                    "Verify / Build",
                    "Verify",
                    "main",
                    "",
                    BuildStatus.Queued,
                    queued: Now - TimeSpan.FromMinutes(2),
                    canRetry: false,
                    canCancel: true),
                Build(
                    TeamCity.Id,
                    "Verify_Package",
                    "Verify / Package",
                    "Verify",
                    "main",
                    "204",
                    BuildStatus.Running,
                    started: Now - TimeSpan.FromMinutes(1),
                    canRetry: false,
                    canCancel: true)
            ],
            Now - TimeSpan.FromSeconds(8));
    }

    public static ImmutableDictionary<string, string> LocalRepoIndex() =>
        LocalRepos.Index(
        [
            new("/code/DiffEngine", "DiffEngine", "VerifyTests/DiffEngine"),
            new("/code/build-all", "build-all", null)
        ]);

    public static SessionState Options() =>
        MonitorSession.OpenOptions(WithBuilds());

    public static SessionState Connections() =>
        MonitorSession.OpenConnections(WithBuilds());

    public static SessionState About() =>
        MonitorSession.OpenAbout(Options());

    /// <summary>
    /// A check that found a release newer than the one running, which is when the update page
    /// offers the update.
    /// </summary>
    public static readonly UpdateCheck NewerPublished = new("2.6.0", true, null);

    /// <summary>
    /// The update page with two MCP servers up, once the check has found a newer version. The
    /// processes are made up rather than found, so the page reads the same on every machine.
    /// </summary>
    public static SessionState Update(bool stopped = true) =>
        MonitorSession.UpdateChecked(UpdateChecking(stopped), NewerPublished);

    /// <summary>
    /// The same page before the check is back.
    /// </summary>
    public static SessionState UpdateChecking(bool stopped = true) =>
        MonitorSession.OpenUpdate(
            WithBuilds(),
            new(
                [
                    new(21044, Now - TimeSpan.FromHours(2)),
                    new(23110, Now - TimeSpan.FromMinutes(22))
                ],
                stopped));

    public static SessionState Filters()
    {
        var state = WithBuilds();
        state = MonitorSession.ApplySettings(
            state,
            state.Settings with
            {
                Filters = [new(FilterKind.Prefix, FilterTarget.Pipeline, "docs")]
            });
        return MonitorSession.OpenFilters(state);
    }

    public static SessionState ConnectionNew() =>
        MonitorSession.OpenAddConnection(WithBuilds(), "draft1");

    public static SessionState ConnectionEdit() =>
        MonitorSession.OpenEditConnection(WithBuilds(), Jenkins.Id);

    public static ConnectionFormState ConnectionForm(SessionState state) =>
        (ConnectionFormState) state.Form!;

    public static OptionsFormState OptionsForm(SessionState state) =>
        (OptionsFormState) state.Form!;

    public static FiltersFormState FiltersForm(SessionState state) =>
        (FiltersFormState) state.Form!;

    public static SessionState SignInDevice()
    {
        var state = MonitorSession.FieldChanged(ConnectionNew(), FormFields.Provider, "GitHub Actions");
        state = MonitorSession.FieldChanged(state, FormFields.Auth, nameof(AuthMethod.Device));
        var flow = Guid.Parse("00000000-0000-0000-0000-000000000001");
        state = MonitorSession.BeginSignIn(state, ConnectionDraft.Build(ConnectionForm(state)), AuthMethod.Device, flow);
        return MonitorSession.SignInProgress(state, flow, "ABCD-1234", "https://github.com/login/device");
    }

    public static SessionState Polling() =>
        MonitorSession.SetProgress(
            MonitorSession.SetHealth(WithBuilds(), GitHub.Id, ConnectionHealth.Polling),
            GitHub.Id,
            new(15, 20));

    /// <summary>
    /// GitHub signed in to through the browser and polling as it should, but kept out by an
    /// organization that has not approved the app.
    /// </summary>
    public static SessionState NoAccess()
    {
        var state = WithBuilds();
        return MonitorSession.ApplyFetch(
            state with
            {
                Connections =
                [
                    .. state.Connections.Select(_ =>
                    {
                        if (_.Connection.Id != GitHub.Id)
                        {
                            return _;
                        }

                        return _ with
                        {
                            Connection = _.Connection with
                            {
                                Auth = AuthMethod.Browser
                            }
                        };
                    })
                ]
            },
            GitHub.Id,
            new(GitHubPipelines, [], [], [], ConnectionHealth.Ok, null, null, BuildAccess.Change)
            {
                BlockedBy = ["WebScry"]
            },
            Now);
    }

    public static SessionState NeedsAuth() =>
        MonitorSession.SetHealth(WithBuilds(), GitHub.Id, ConnectionHealth.NeedsAuth, "401 Unauthorized");

    public static SessionState RateLimited() =>
        MonitorSession.SetHealth(WithBuilds(), GitHub.Id, ConnectionHealth.RateLimited, "429", Now + TimeSpan.FromMinutes(4));

    public static SessionState Hidden() =>
        MonitorSession.Hide(WithBuilds());

    public static string Render(SessionState state) =>
        AsciiRenderer.Render(ScreenBuilder.Build(state, Now));
}
