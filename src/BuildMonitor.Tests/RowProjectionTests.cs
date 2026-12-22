public class RowProjectionTests
{
    [Test]
    public async Task AProjectionIsForAStateThatOnlyMovedTheSelection()
    {
        var state = Fixtures.WithGreenProject();
        var pipelines = RowProjection.Pipelines(state);
        var builds = SortedBuilds.Of(state, pipelines, RowProjection.Builds(state), []);
        var rows = new ProjectedRows(pipelines, state.Settings.Connections, state.Settings.OpenGroups, state.Search, state.Settings.GroupPrefixes, state.Settings.GroupByOrg, state.Settings.RecentPasses, []);
        var moved = MonitorSession.SelectRow(state, 1);
        await Assert.That(builds.IsFor(moved)).IsTrue();
        await Assert.That(rows.IsFor(moved, pipelines)).IsTrue();
    }

    [Test]
    public async Task AProjectionIsNotForAStateWithOtherInputs()
    {
        var state = Fixtures.WithGreenProject();
        var sorted = RowProjection.Pipelines(state);
        var builds = SortedBuilds.Of(state, sorted, RowProjection.Builds(state), []);
        var rows = new ProjectedRows(sorted, state.Settings.Connections, state.Settings.OpenGroups, state.Search, state.Settings.GroupPrefixes, state.Settings.GroupByOrg, state.Settings.RecentPasses, []);
        await Assert.That(
                rows.IsFor(MonitorSession.ToggleGroup(state, Fixtures.VerifyPassing), sorted))
            .IsFalse();
        await Assert.That(
                rows.IsFor(
                    state
                        with
                        {
                            Search = "nuget"
                        },
                    sorted))
            .IsFalse();
        await Assert.That(
                rows.IsFor(
                    state
                        with
                        {
                            Settings = state.Settings
                                with
                                {
                                    GroupPrefixes = ["Verify"]
                                }
                        },
                    sorted))
            .IsFalse();
        await Assert.That(
                rows.IsFor(
                    state
                        with
                        {
                            Settings = state.Settings
                                with
                                {
                                    RecentPasses = 3
                                }
                        },
                    sorted))
            .IsFalse();
        await Assert.That(
                rows.IsFor(state, [.. sorted]))
            .IsFalse();
        await Assert.That(
                builds.IsFor(
                    state
                        with
                        {
                            Builds = [.. state.Builds]
                        }))
            .IsFalse();
        await Assert.That(
                builds.IsFor(
                    state
                        with
                        {
                            Settings = state.Settings
                                with
                                {
                                    ShowOtherBranches = !state.Settings.ShowOtherBranches
                                }
                        }))
            .IsFalse();
        // An answer about a branch can fold its row, so the rows are sorted again.
        await Assert.That(
                builds.IsFor(
                    state
                        with
                        {
                            Verdicts = state.Verdicts.Add("key", new(BranchFate.Merged, Fixtures.Now))
                        }))
            .IsFalse();
        await Assert.That(
                builds.IsFor(
                    state
                        with
                        {
                            Settings = state.Settings
                                with
                                {
                                    Filters = [new(FilterKind.Contains, FilterTarget.Repo, "DiffEngine")]
                                }
                        }))
            .IsFalse();
        await Assert.That(
                builds.IsFor(
                    state
                        with
                        {
                            Settings = state.Settings
                                with
                                {
                                    Deferrals = [new("gh/Verify/test.yml/main", "test.yml", Fixtures.Now + TimeSpan.FromHours(1))]
                                }
                        }))
            .IsFalse();
        await Assert.That(
                builds.IsFor(
                    state
                        with
                        {
                            Settings = state.Settings
                                with
                                {
                                    Connections = [.. state.Settings.Connections.Reverse()]
                                }
                        }))
            .IsFalse();
    }

    /// <summary>
    /// A poll that found nothing new, a progress report or a change of health replaces the
    /// connections, and a group toggled or a window settling replaces the settings, but none of
    /// them moves the order, so none sorts every build again.
    /// </summary>
    [Test]
    public async Task TheSortHoldsAcrossWhatCannotMoveIt()
    {
        var state = Fixtures.WithGreenProject();
        var builds = SortedBuilds.Of(state, RowProjection.Pipelines(state), RowProjection.Builds(state), []);
        var polled = MonitorSession.Polled(state, Fixtures.GitHub.Id, Fixtures.Now);
        await Assert.That(polled.Connections == state.Connections).IsFalse();
        await Assert.That(builds.IsFor(polled)).IsTrue();
        await Assert.That(builds.IsFor(MonitorSession.SetHealth(state, Fixtures.GitHub.Id, ConnectionHealth.Error, "down"))).IsTrue();
        await Assert.That(builds.IsFor(MonitorSession.ToggleGroup(state, Fixtures.VerifyPassing))).IsTrue();
    }

    /// <summary>
    /// The rows too: a poll replaces every connection's polled state with what it reports, and the
    /// rows held that state, so each poll grouped every build again though no row had moved.
    /// </summary>
    [Test]
    public async Task TheRowsHoldAcrossAPollThatMovedNothing()
    {
        var state = Fixtures.WithGreenProject();
        var pipelines = RowProjection.Pipelines(state);
        var projected = RowProjection.Projected(state, pipelines);
        var polled = MonitorSession.Polled(state, Fixtures.GitHub.Id, Fixtures.Now);
        var unhealthy = MonitorSession.SetHealth(state, Fixtures.GitHub.Id, ConnectionHealth.Error, "down");
        await Assert.That(projected.IsFor(polled, pipelines)).IsTrue();
        await Assert.That(projected.IsFor(unhealthy, pipelines)).IsTrue();
        await Assert.That(
                projected.IsFor(
                    state
                        with
                        {
                            Settings = state.Settings
                                with
                                {
                                    Connections = [.. state.Settings.Connections.Reverse()]
                                }
                        },
                    pipelines))
            .IsFalse();
    }

    /// <summary>
    /// Every row sorts by its own status: Verify's pull requests go up with the running, queued and
    /// failed rows, and its passing main to the bottom with the green ones.
    /// </summary>
    [Test]
    public Task EachRowSortsByItsOwnStatus() =>
        Verify(RowProjection.Rows(Fixtures.WithLanes()).Select(_ => $"{_.Kind} {_.Build?.Key} {_.Build?.Status}"))
            .Snapshot(
                """
                [
                  Build jenkins/build-all/main Running,
                  Build octo/Projects-1/ Running,
                  Build gh/Verify/test.yml/dependabot/nuget/src/Polyfill-9.1.0 Running,
                  Build gh/DiffEngine/test.yml/main Running,
                  Build jenkins/nightly/ Queued,
                  Build gh/Verify/test.yml/feature/docs Queued,
                  Build gh/Verify/test.yml/feature/inline Failed,
                  Build gh/Verify/test.yml/main Succeeded,
                  Build gh/DiffEngine/docs.yml/main Succeeded
                ]
                """);

    [Test]
    public async Task ProjectingAgainGivesTheSameRows()
    {
        var state = Fixtures.WithGreenProject();
        var rows = Shape(RowProjection.Rows(state));
        var toggled = RowProjection.Rows(MonitorSession.ToggleGroup(state, Fixtures.VerifyPassing));
        await Assert.That(Shape(toggled)).IsNotEquivalentTo(rows);
        await Assert.That(Shape(RowProjection.Rows(state))).IsEquivalentTo(rows);
    }

    [Test]
    public async Task ShowingTheWindowBringsBackTheRows() =>
        await Assert.That(Fixtures.Render(MonitorSession.Show(Fixtures.Hidden())))
            .IsEqualTo(Fixtures.Render(Fixtures.WithBuilds()));

    static List<string> Shape(ImmutableArray<Row> rows) =>
        rows.Select(_ => $"{_.Kind} {_.Build?.Key} {_.Group?.Id} {_.Expanded} {_.Members.Length}").ToList();
}
