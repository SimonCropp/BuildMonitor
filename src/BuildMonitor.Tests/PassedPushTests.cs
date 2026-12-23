public class PassedPushTests
{
    /// <summary>
    /// The push's five passes take one of the recent passes' rows between them, beside the newer
    /// nuget.yml. With one row kept out, nuget.yml takes it and the push's runs go to Verify's group;
    /// with none, every pass is grouped as it always was.
    /// </summary>
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public Task APassedPushTakesOneRecentPass(int passes) =>
        Verify(Shape(Fixtures.WithPassedPullRequestPush(passes)))
            .UseParameters(passes);

    /// <summary>
    /// A push with a run that failed did not pass, so its passes keep a row each, as before: one
    /// green row for all of them would say the pull request had passed.
    /// </summary>
    [Test]
    public Task APushWithAFailureIsNotKeptTogether() =>
        Verify(Shape(Fixtures.WithPassedPullRequestPush(lint: BuildStatus.Failed)))
            .Snapshot(
                """
                [
                  Build jenkins/build-all/main Running  members=0 passed=0,
                  Build octo/Projects-1/ Running  members=0 passed=0,
                  Build gh/DiffEngine/test.yml/main Running  members=0 passed=0,
                  Build jenkins/nightly/ Queued  members=0 passed=0,
                  Build gh/Verify/lint.yml/simon/argument-polyfills Failed  members=0 passed=0,
                  Build gh/Verify/test.yml/feature/inline Failed  members=0 passed=0,
                  Build gh/Verify/nuget.yml/main Succeeded  members=0 passed=0,
                  Build gh/Verify/pdf.yml/simon/argument-polyfills Succeeded  members=0 passed=0,
                  Build gh/Verify/build.yml/simon/argument-polyfills Succeeded  members=0 passed=0,
                  Build gh/Verify/codeql.yml/simon/argument-polyfills Succeeded  members=0 passed=0,
                  Build gh/Verify/docs.yml/simon/argument-polyfills Succeeded  members=0 passed=0,
                  Build gh/DiffEngine/docs.yml/main Succeeded  members=0 passed=0
                ]
                """);

    /// <summary>
    /// A deferral hides the failure's row, but the push still did not pass, so its passes are not
    /// put together as one green row either.
    /// </summary>
    [Test]
    public async Task APushWithADeferredFailureIsNotKeptTogether()
    {
        var state = Fixtures.WithPassedPullRequestPush(lint: BuildStatus.Failed);
        var deferred = state with
        {
            Settings = state.Settings with
            {
                Deferrals = [new("gh/Verify/lint.yml/simon/argument-polyfills", "lint.yml", Fixtures.Now + TimeSpan.FromHours(1))]
            }
        };
        var rows = RowProjection.Rows(deferred);
        await Assert.That(rows.Any(_ => _.Build?.Key == "gh/Verify/lint.yml/simon/argument-polyfills")).IsFalse();
        await Assert.That(rows.Any(_ => _.Group is {IsRunSet: true})).IsFalse();
    }

    [Test]
    public Task AClosedPassedPush() =>
        Verify(Fixtures.Render(Fixtures.WithPassedPullRequestPush()));

    [Test]
    public Task AnOpenPassedPush() =>
        Verify(Fixtures.Render(Opened(Fixtures.WithPassedPullRequestPush())));

    [Test]
    public async Task APassedPushIsGreenWithWhenItsLastRunPassed()
    {
        var row = SetRow(Fixtures.WithPassedPullRequestPush());
        await Assert.That(row.Status).IsEqualTo(BuildStatus.Succeeded);
        await Assert.That(row.DetailText).IsEqualTo("5 passed simon/argument-polyfills");
        await Assert.That(row.Timing).IsEqualTo("2m ago");
        await Assert.That(row.Tooltip(RowPart.Timing)).IsEqualTo("Last to finish: build.yml, 2m ago");
        await Assert.That(row.Author).IsNotEmpty();
    }

    [Test]
    public async Task APassedPushsCountAndChipNameItsPullRequest()
    {
        var row = SetRow(Fixtures.WithPassedPullRequestPush());
        await Assert.That(row.Detail[0].Link).IsEqualTo(ChipKind.PullRequest);
        await Assert.That(row.Tooltip(RowPart.Pipeline)).IsEqualTo("Open PR: 1500");
        await Assert.That(row.Chips.Select(_ => _.Label)).Contains("PR 1500");
    }

    [Test]
    [Arguments(ChipKind.PullRequest)]
    [Arguments(ChipKind.Branch)]
    public async Task APassedPushsLinksOpenWhatItsRunsShare(ChipKind chip)
    {
        var actions = new RecordingActions();
        var state = Fixtures.WithPassedPullRequestPush();
        var row = Fixtures.RowOf(state, _ => _.Group is {IsRunSet: true});
        InputApplier.Apply(state, new(ClickedChipRow: row, ClickedChip: chip), actions.Actions, new FakeWindow());
        var url = chip == ChipKind.PullRequest
            ? "https://github.com/VerifyTests/Verify/pull/1500"
            : "https://github.com/VerifyTests/Verify/tree/simon/argument-polyfills";
        await Assert.That(actions.Calls).Contains($"OpenUrl {url}");
    }

    /// <summary>
    /// The set keeps the id it had while its push ran, so one opened while it ran stays open, and
    /// the selection stays on it, as the push passes.
    /// </summary>
    [Test]
    public async Task APassedPushIsTheSetItsPushRanAs()
    {
        var running = RowProjection.Rows(Fixtures.WithPullRequestPush()).First(_ => _.Group is {IsRunSet: true});
        var passed = RowProjection.Rows(Fixtures.WithPassedPullRequestPush()).First(_ => _.Group is {IsRunSet: true});
        await Assert.That(passed.Group!.Id).IsEqualTo(running.Group!.Id);
    }

    static BuildRow SetRow(SessionState state) =>
        ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows.First(_ => _.Kind == RowKind.Group);

    static SessionState Opened(SessionState state) =>
        MonitorSession.ToggleGroup(state, RowProjection.Rows(state).First(_ => _.Group is {IsRunSet: true}).Group!);

    static IEnumerable<string> Shape(SessionState state) =>
        RowProjection.Rows(state).Select(_ => $"{_.Kind} {_.Build?.Key} {_.Build?.Status} {_.Group?.Id} members={_.Members.Length} passed={_.Passed}");
}
