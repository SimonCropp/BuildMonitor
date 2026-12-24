public class NotificationTests
{
    [Test]
    public async Task ARunningBuildThatFailsIsAnnounced()
    {
        var state = Fixtures.WithBuilds();
        var builds = Fixtures.GitHubBuilds();
        var failed = builds.Select(_ =>
        {
            if (_.RunNumber == "1234")
            {
                return _
                    with
                    {
                        Status = BuildStatus.Failed,
                        Finished = Fixtures.Now
                    };
            }

            return _;
        })
            .ToImmutableArray();
        var next = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, state.Connection(Fixtures.GitHub.Id)!.Pipelines, failed, Fixtures.Now);
        await Assert.That(next.Notification).IsEqualTo(new("test.yml failed", "VerifyTests/DiffEngine @main #1234", failed.Single(_ => _.RunNumber == "1234").Key));
        await Verify(Fixtures.Render(next));
    }

    [Test]
    public async Task ADependabotBranchLeavesOutTheEcosystem() =>
        await Assert.That(Fixtures.WithDependabotFailure().Notification)
            .IsEqualTo(new(
                "build.yml failed",
                "VerifyTests/Reports @🤖 Polyfill-9.1.0 #9",
                "gh/Reports/build.yml/dependabot/nuget/src/Polyfill-9.1.0"));

    [Test]
    public async Task AnAlreadyFailedBuildIsNotAnnouncedAgain()
    {
        var state = Fixtures.WithBuilds();
        var next = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, state.Connection(Fixtures.GitHub.Id)!.Pipelines, Fixtures.GitHubBuilds(), Fixtures.Now);
        await Assert.That(next.Notification).IsNull();
    }

    [Test]
    public async Task TheFirstPollIsSilent()
    {
        var state = Fixtures.Connected();
        var next = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], Fixtures.GitHubBuilds(), Fixtures.Now);
        await Assert.That(next.Notification).IsNull();
    }

    [Test]
    public async Task SeveralFailuresAreSummarised()
    {
        var state = Fixtures.WithBuilds();
        var failed = Fixtures.GitHubBuilds().Select(_ => _ with
        {
            Status = BuildStatus.Failed
        }).ToImmutableArray();
        var next = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], failed, Fixtures.Now);
        await Assert.That(next.Notification!.Title).IsEqualTo("3 builds failed");
        await Assert.That(next.Notification.Message).IsEqualTo("test.yml, docs.yml");
    }

    [Test]
    public async Task CanBeSwitchedOff()
    {
        var state = Fixtures.WithBuilds();
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            NotifyOnFailure = false
        });
        var failed = Fixtures.GitHubBuilds().Select(_ => _ with
        {
            Status = BuildStatus.Failed
        }).ToImmutableArray();
        var next = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], failed, Fixtures.Now);
        await Assert.That(next.Notification).IsNull();
    }

    [Test]
    public async Task ClearedAfterShowing()
    {
        var state = Fixtures.WithBuilds() with
        {
            Notification = new("x", "y")
        };
        await Assert.That(MonitorSession.ClearNotification(state, new("x", "y")).Notification).IsNull();
    }

    /// <summary>
    /// The loop clears what it showed after the frame that held it was built. A poll that put a
    /// failure there in between had it cleared before any frame held it, so it was never announced.
    /// </summary>
    [Test]
    public async Task OnlyTheOneShownIsCleared()
    {
        var shown = new Notification("x", "y");
        var state = Polled(Fixtures.WithBuilds() with
        {
            Notification = shown
        }, Failing("1234"));
        await Assert.That(state.Notification!.Title).IsEqualTo("test.yml failed");
        await Assert.That(MonitorSession.ClearNotification(state, shown)).IsSameReferenceAs(state);
    }

    /// <summary>
    /// Two connections' polls landing between two frames: the second one's announcement replaced
    /// the first's, which the loop had not shown yet.
    /// </summary>
    [Test]
    public async Task ASecondPollsFailuresJoinThoseStillWaiting()
    {
        var first = Polled(Fixtures.WithBuilds(), Failing("1234"));
        await Assert.That(first.Notification!.Title).IsEqualTo("test.yml failed");

        var jenkins = Fixtures.JenkinsBuilds().Select(_ => _ with
        {
            Status = BuildStatus.Failed
        }).ToImmutableArray();
        var second = MonitorSession.ApplyPoll(first, Fixtures.Jenkins.Id, [], jenkins, Fixtures.Now);
        await Assert.That(second.Notification).IsEqualTo(new("3 builds failed", "test.yml, Build all, Nightly"));

        // Shown, they are told once: the next failure is announced by itself.
        var cleared = MonitorSession.ClearNotification(second, second.Notification!);
        await Assert.That(cleared.Notification).IsNull();
        var third = Polled(cleared, Failing("1234", "300"));
        await Assert.That(third.Notification!.Title).IsEqualTo("docs.yml failed");
    }

    /// <summary>
    /// A branch filter is the only one not applied before the fetch, so its builds are held, and a
    /// failure on a branch excluded as noise was announced with no row to read it on.
    /// </summary>
    [Test]
    public async Task AFailureAFilterExcludesIsNotAnnounced()
    {
        var state = Excluding(new(FilterKind.Prefix, FilterTarget.Branch, "dependabot/"));
        await Assert.That(Polled(state, WithDependabotFailure()).Notification).IsNull();
    }

    [Test]
    public async Task AFilterLeavesTheOtherFailuresAnnounced()
    {
        var state = Excluding(new(FilterKind.Prefix, FilterTarget.Branch, "dependabot/"));
        ImmutableArray<Build> failed =
        [
            .. Failing("1234"),
            .. WithDependabotFailure().Where(_ => _.RepoName == "VerifyTests/Reports")
        ];
        await Assert.That(Polled(state, failed).Notification!.Title).IsEqualTo("test.yml failed");
    }

    /// <summary>
    /// With other branches not shown, a pull request's failure has no row, and its announcement
    /// was a balloon whose click selected nothing.
    /// </summary>
    [Test]
    [Arguments(true, "test.yml failed")]
    [Arguments(false, null)]
    public async Task AnotherBranchsFailureIsAnnouncedOnlyWhereItHasARow(bool showOtherBranches, string? title)
    {
        var state = OnMain(showOtherBranches);
        var pullRequest = Fixtures.GitHubBuildsOnMain().Single(_ => _.RunNumber == "77") with
        {
            RunNumber = "78",
            Queued = Fixtures.Now,
            Started = Fixtures.Now,
            Finished = Fixtures.Now
        };
        var next = Polled(state, [.. Fixtures.GitHubBuildsOnMain(), pullRequest]);
        await Assert.That(next.Notification?.Title).IsEqualTo(title);
    }

    /// <summary>
    /// A pipeline's own run failing is announced whichever branches are shown.
    /// </summary>
    [Test]
    public async Task APipelinesOwnFailureIsAnnouncedWithOtherBranchesHidden()
    {
        var state = OnMain(showOtherBranches: false);
        var main = Fixtures.GitHubBuildsOnMain().Single(_ => _.RunNumber == "76") with
        {
            RunNumber = "79",
            Status = BuildStatus.Failed,
            Queued = Fixtures.Now,
            Started = Fixtures.Now,
            Finished = Fixtures.Now
        };
        var next = Polled(state, [.. Fixtures.GitHubBuildsOnMain(), main]);
        await Assert.That(next.Notification).IsEqualTo(new("test.yml failed", "VerifyTests/Verify @main #79", main.Key));
    }

    /// <summary>
    /// The unlock's one announcement leaves out what a poll's would: a pipeline held at the lock
    /// failing again on a branch a filter excludes.
    /// </summary>
    [Test]
    [Arguments(true, null)]
    [Arguments(false, "test.yml failed")]
    public async Task UnlockingLeavesOutWhatAFilterExcludes(bool excluded, string? title)
    {
        var state = excluded
            ? Excluding(new(FilterKind.Exact, FilterTarget.Branch, "feature/inline"))
            : Fixtures.WithBuilds();
        var again = Fixtures.GitHubBuilds().Single(_ => _.RunNumber == "77") with
        {
            RunNumber = "78",
            Queued = Fixtures.Now,
            Started = Fixtures.Now,
            Finished = Fixtures.Now
        };
        var locked = Polled(MonitorSession.Lock(state), [.. Fixtures.GitHubBuilds(), again]);
        await Assert.That(MonitorSession.Unlock(locked).Notification?.Title).IsEqualTo(title);
    }

    static SessionState Polled(SessionState state, ImmutableArray<Build> builds) =>
        MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], builds, Fixtures.Now);

    /// <summary>
    /// The fixture's GitHub builds with those runs failed.
    /// </summary>
    static ImmutableArray<Build> Failing(params string[] runs) =>
    [
        .. Fixtures.GitHubBuilds().Select(_ =>
        {
            if (runs.Contains(_.RunNumber))
            {
                return _ with
                {
                    Status = BuildStatus.Failed,
                    Finished = Fixtures.Now
                };
            }

            return _;
        })
    ];

    /// <summary>
    /// The fixture's GitHub builds and a Dependabot pull request failing on a pipeline of its own,
    /// which the fixture's first poll did not hold.
    /// </summary>
    static ImmutableArray<Build> WithDependabotFailure() =>
        [.. Fixtures.WithDependabotFailure().Builds.Where(_ => _.ConnectionId == Fixtures.GitHub.Id)];

    static SessionState Excluding(Filter filter)
    {
        var state = Fixtures.WithBuilds();
        return MonitorSession.ApplySettings(state, state.Settings with
        {
            Filters = [filter]
        });
    }

    /// <summary>
    /// The builds as a provider that knows each default branch reports them, so Verify's own run is
    /// its passing main and its failed pull request another branch's.
    /// </summary>
    static SessionState OnMain(bool showOtherBranches)
    {
        var state = MonitorSession.ApplyPoll(Fixtures.Connected(), Fixtures.GitHub.Id, [], Fixtures.GitHubBuildsOnMain(), Fixtures.Now - TimeSpan.FromSeconds(12));
        return MonitorSession.ApplySettings(state, state.Settings with
        {
            ShowOtherBranches = showOtherBranches
        });
    }
}
