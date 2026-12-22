public class DurationHistoryTests
{
    [Test]
    public async Task MedianOfRecordedRuns()
    {
        var history = new DurationHistory();
        history.Record("p", TimeSpan.FromMinutes(1));
        history.Record("p", TimeSpan.FromMinutes(9));
        history.Record("p", TimeSpan.FromMinutes(3));
        await Assert.That(history.Median("p")).IsEqualTo(TimeSpan.FromMinutes(3));

        history.Record("p", TimeSpan.FromMinutes(5));
        await Assert.That(history.Median("p")).IsEqualTo(TimeSpan.FromMinutes(4));
    }

    [Test]
    public async Task KeepsOnlyTheLastTen()
    {
        var history = new DurationHistory();
        for (var index = 1; index <= 30; index++)
        {
            history.Record("p", TimeSpan.FromMinutes(index));
        }

        // 21..30 remain, median of which is 25.5
        await Assert.That(history.Median("p")).IsEqualTo(TimeSpan.FromMinutes(25.5));
    }

    [Test]
    public async Task RangeOfTheLastTen()
    {
        var history = new DurationHistory();
        for (var index = 1; index <= 12; index++)
        {
            history.Record("p", TimeSpan.FromMinutes(index));
        }

        // 3..12 remain.
        await Assert.That(history.Ranges()["p"]).IsEqualTo(new(TimeSpan.FromMinutes(3), TimeSpan.FromMinutes(12)));
    }

    [Test]
    public async Task IgnoresNonPositive()
    {
        var history = new DurationHistory();
        history.Record("p", TimeSpan.Zero);
        await Assert.That(history.Median("p")).IsNull();
    }

    [Test]
    public async Task RoundTripsThroughDisk()
    {
        using var path = new TempFile();
        var history = new DurationHistory();
        history.Record("a", TimeSpan.FromSeconds(10));
        history.Record("b", TimeSpan.FromSeconds(20));
        history.Save(path);

        var loaded = DurationHistory.Load(path);
        await Verify(loaded.Medians())
            .Snapshot(
                """
                {
                  a: 00:00:10,
                  b: 00:00:20
                }
                """);
    }

    [Test]
    public async Task ARunIsRecordedOnce()
    {
        var history = new DurationHistory();
        await Assert.That(history.Record("p", "7/run", TimeSpan.FromMinutes(1))).IsTrue();
        await Assert.That(history.Record("p", "7/run", TimeSpan.FromMinutes(1))).IsFalse();
        history.Record("p", TimeSpan.FromMinutes(9));
        // Once, the median of 1 and 9; twice, it would be the 1 again.
        await Assert.That(history.Median("p")).IsEqualTo(TimeSpan.FromMinutes(5));
    }

    [Test]
    public async Task RecordedRunsAreRememberedAcrossARestart()
    {
        using var path = new TempFile();
        var history = new DurationHistory();
        history.Record("p", "7/run", TimeSpan.FromMinutes(1));
        history.Save(path);

        var loaded = DurationHistory.Load(path);
        await Assert.That(loaded.Record("p", "7/run", TimeSpan.FromMinutes(1))).IsFalse();
        await Assert.That(loaded.Record("p", "8/run", TimeSpan.FromMinutes(3))).IsTrue();
        await Assert.That(loaded.Median("p")).IsEqualTo(TimeSpan.FromMinutes(2));
    }

    [Test]
    public async Task AFileOfDurationsAloneIsRead()
    {
        using var path = new TempFile();
        await File.WriteAllTextAsync(path, """{"gh/VerifyTests/Verify/1":[60,180]}""");

        var loaded = DurationHistory.Load(path);

        await Assert.That(loaded.Median("gh/VerifyTests/Verify/1")).IsEqualTo(TimeSpan.FromMinutes(2));
        await Assert.That(loaded.Record("gh/VerifyTests/Verify/1", "7/run", TimeSpan.FromMinutes(5))).IsTrue();
    }

    [Test]
    public async Task OnlyTheLatestRunsAreRemembered()
    {
        var history = new DurationHistory();
        for (var run = 1; run <= 21; run++)
        {
            history.Record("p", $"{run}", TimeSpan.FromMinutes(1));
        }

        // Twenty are kept, twice the durations, so the first has gone.
        await Assert.That(history.Record("p", "2", TimeSpan.FromMinutes(1))).IsFalse();
        await Assert.That(history.Record("p", "1", TimeSpan.FromMinutes(1))).IsTrue();
    }

    [Test]
    public async Task CorruptFileIsEmpty()
    {
        using var path = new TempFile();
        await File.WriteAllTextAsync(path, "not json");
        var loaded = DurationHistory.Load(path);
        await Assert.That(loaded.Medians()).IsEmpty();
    }
}
