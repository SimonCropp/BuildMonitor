public class EstimatorTests
{
    [Test]
    public async Task ProviderDurationBeatsHistory()
    {
        var build = Running(new(TimeSpan.FromMinutes(4), null, null));
        var estimate = Estimator.Estimate(build, ImmutableDictionary<string, TimeSpan>.Empty.Add(build.PipelineKey, TimeSpan.FromMinutes(10)));
        await Assert.That(estimate).IsEqualTo(TimeSpan.FromMinutes(4));
    }

    [Test]
    public async Task HistoryWhenTheProviderGivesNoDuration()
    {
        var build = Running(new(null, 50, TimeSpan.FromMinutes(1)));
        var estimate = Estimator.Estimate(build, ImmutableDictionary<string, TimeSpan>.Empty.Add(build.PipelineKey, TimeSpan.FromMinutes(10)));
        await Assert.That(estimate).IsEqualTo(TimeSpan.FromMinutes(10));
    }

    [Test]
    public async Task NoEstimateWithoutDurationOrHistory() =>
        await Assert.That(Estimator.Estimate(Running(null), ImmutableDictionary<string, TimeSpan>.Empty)).IsNull();

    [Test]
    public async Task WindowFromProviderDurationIsThreeQuartersToAll()
    {
        var build = Running(new(TimeSpan.FromMinutes(4), null, null));
        var window = Estimator.Window(build, ImmutableDictionary<string, DurationRange>.Empty.Add(build.PipelineKey, new(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(20))));
        await Assert.That(window).IsEqualTo(new DurationRange(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(4)));
    }

    [Test]
    public async Task WindowFromHistoryWhenTheProviderGivesNoDuration()
    {
        var build = Running(null);
        var range = new DurationRange(TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(7));
        var window = Estimator.Window(build, ImmutableDictionary<string, DurationRange>.Empty.Add(build.PipelineKey, range));
        await Assert.That(window).IsEqualTo(range);
    }

    [Test]
    public async Task NoWindowWithoutDurationOrHistory() =>
        await Assert.That(Estimator.Window(Running(null), ImmutableDictionary<string, DurationRange>.Empty)).IsNull();

    /// <summary>
    /// The source is said in the order <see cref="Progress"/> works the number out: time left
    /// counts down whatever else is given, a percent alone counts up, so it is not a countdown
    /// from the service's estimate, and a duration counts down ahead of the history.
    /// </summary>
    [Test]
    [Arguments(null, null, null, true, "History")]
    [Arguments(null, null, null, false, "None")]
    [Arguments(null, 40d, null, true, "Percent")]
    [Arguments(null, 40d, null, false, "Percent")]
    [Arguments(5, 40d, null, true, "Percent")]
    [Arguments(null, 40d, 2, false, "Provider")]
    [Arguments(null, null, 2, true, "Provider")]
    [Arguments(5, null, null, true, "Provider")]
    [Arguments(0, null, null, true, "None")]
    public async Task TheSourceIsWhatTheNumberWasWorkedOutFrom(int? minutes, double? percent, int? remaining, bool history, string expected)
    {
        var build = Running(new(Minutes(minutes), percent, Minutes(remaining)));
        var medians = ImmutableDictionary<string, TimeSpan>.Empty;
        if (history)
        {
            medians = medians.Add(build.PipelineKey, TimeSpan.FromMinutes(10));
        }

        await Assert.That(Estimator.Source(build, medians).ToString()).IsEqualTo(expected);
    }

    /// <summary>
    /// The text beside a percent alone counts up from the start, and its hover says so rather than
    /// call it a countdown.
    /// </summary>
    [Test]
    public async Task APercentAloneCountsUp()
    {
        var build = Running(new(null, 40, null));
        var (fraction, text) = Progress.Compute(build, Estimator.Estimate(build, ImmutableDictionary<string, TimeSpan>.Empty), Fixtures.Now + TimeSpan.FromMinutes(3));
        await Assert.That(fraction).IsEqualTo(0.4);
        await Assert.That(text).IsEqualTo("03:00");

        var state = Fixtures.WithBuilds();
        var running = state.Builds.Single(_ => _.Key == "gh/DiffEngine/test.yml/main");
        state = state with
        {
            Builds = state.Builds.Replace(running, running with
            {
                Estimate = new(null, 40, null)
            })
        };
        var row = ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows[Fixtures.RowOf(state, _ => _.Build?.Key == running.Key)];
        await Assert.That(row.Tooltip(RowPart.Timing)).IsEqualTo("The service's percent, and how long it has run");
    }

    static TimeSpan? Minutes(int? minutes)
    {
        if (minutes is { } value)
        {
            return TimeSpan.FromMinutes(value);
        }

        return null;
    }

    static Build Running(ProviderEstimate? estimate) =>
        Fixtures.Build("c", "p", "Pipeline", "repo", "main", "1", BuildStatus.Running, started: Fixtures.Now, estimate: estimate);
}
