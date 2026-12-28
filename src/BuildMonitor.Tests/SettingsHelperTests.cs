[NotInParallel(nameof(AppPaths))]
public class SettingsHelperTests :
    IDisposable
{
    string original = AppPaths.Directory;
    string directory = Path.Combine(Path.GetTempPath(), $"BuildMonitorSettings_{Guid.NewGuid():N}");

    public SettingsHelperTests() =>
        AppPaths.Directory = directory;

    [Test]
    public async Task RoundTrip()
    {
        var settings = Fixtures.Settings() with
        {
            RunAtStartup = true,
            PollIntervalSeconds = 45,
            CodeDirectory = "/code",
            Filters = [new(FilterKind.Suffix, FilterTarget.Branch, "-wip")],
            OpenGroups = ["verify"],
            Window = new(100, 80, 1200, 800, Maximized: true)
        };
        await SettingsHelper.Write(settings);
        var read = SettingsHelper.Read();
        await Verify(read);
    }

    [Test]
    public async Task WrittenJsonHoldsNoToken()
    {
        await SettingsHelper.Write(Fixtures.Settings());
        var json = await File.ReadAllTextAsync(AppPaths.Settings);
        await Verify(json);
    }

    [Test]
    public async Task MissingFileIsDefaults()
    {
        var read = SettingsHelper.Read();
        await Assert.That(read.PollIntervalSeconds).IsEqualTo(30);
        await Assert.That(read.Connections).IsEmpty();
    }

    [Test]
    public async Task NoTempFileIsLeftBehind()
    {
        await SettingsHelper.Write(new());
        await Assert.That(File.Exists($"{AppPaths.Settings}.tmp")).IsFalse();
    }

    /// <summary>
    /// The options page and a poll that ends a deferral save from different threads, and two at
    /// once shared one temp file: one failed on the file the other held, or moved away the other's.
    /// </summary>
    [Test]
    public async Task WritesAtOnceAllLand()
    {
        var intervals = Enumerable.Range(10, 20).ToList();
        await Task.WhenAll(intervals.Select(_ => Task.Run(() => SettingsHelper.Write(new()
        {
            PollIntervalSeconds = _
        }))));

        await Assert.That(intervals).Contains(SettingsHelper.Read().PollIntervalSeconds);
        await Assert.That(File.Exists($"{AppPaths.Settings}.tmp")).IsFalse();
    }

    /// <summary>
    /// Each save is written by a task of its own, and the pool runs two started a moment apart in
    /// either order. Each wrote the settings it was started with, so the older could be the one
    /// left on disk: a window moved, then an option changed, and the option was back as it had
    /// been at the next start. What is queued last is what is left, whichever write runs last.
    /// </summary>
    [Test]
    public async Task TheLastQueuedIsWhatIsLeftHoweverTheWritesRun()
    {
        var intervals = Enumerable.Range(10, 20).ToList();
        foreach (var interval in intervals)
        {
            SettingsHelper.Queue(new()
            {
                PollIntervalSeconds = interval
            });
        }

        await Task.WhenAll(intervals.Select(_ => Task.Run(SettingsHelper.Flush)));

        await Assert.That(SettingsHelper.Read().PollIntervalSeconds).IsEqualTo(29);
        await Assert.That(File.Exists($"{AppPaths.Settings}.tmp")).IsFalse();
    }

    /// <summary>
    /// A write that finds nothing waiting, another having taken its turn first, leaves what that
    /// one wrote.
    /// </summary>
    [Test]
    public async Task AWriteWithNothingQueuedLeavesTheFile()
    {
        await SettingsHelper.Write(new()
        {
            PollIntervalSeconds = 45
        });
        await SettingsHelper.Flush();
        await Assert.That(SettingsHelper.Read().PollIntervalSeconds).IsEqualTo(45);
    }

    [Test]
    public async Task UnknownPropertiesAreIgnored()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"PollIntervalSeconds": 12, "Future": true}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.PollIntervalSeconds).IsEqualTo(12);
    }

    [Test]
    public async Task AFileWrittenBeforeHistoryDaysGetsTheDefault()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"PollIntervalSeconds": 12}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.HistoryDays).IsEqualTo(30);
    }

    [Test]
    public async Task AFileWrittenBeforeRecentPassesGetsTheDefault()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"PollIntervalSeconds": 12}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.RecentPasses).IsEqualTo(5);
    }

    /// <summary>
    /// Zero is a choice, unlike a HistoryDays of zero, so a file that names it keeps it.
    /// </summary>
    [Test]
    public async Task RecentPassesOfZeroIsKept()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"RecentPasses": 0}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.RecentPasses).IsEqualTo(0);
    }

    [Test]
    public async Task AFileWrittenBeforeShowPullRequestsGetsTheDefault()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"PollIntervalSeconds": 12}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.ShowPullRequests).IsTrue();
    }

    /// <summary>
    /// Turned off on the options page, it stays off.
    /// </summary>
    [Test]
    public async Task ShowPullRequestsOffIsKept()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"ShowPullRequests": false}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.ShowPullRequests).IsFalse();
    }

    [Test]
    public async Task AFileWrittenBeforeShowOtherPullRequestsGetsTheDefault()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"ShowPullRequests": true}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.ShowOtherPullRequests).IsTrue();
    }

    /// <summary>
    /// Turned off on the options page, it stays off.
    /// </summary>
    [Test]
    public async Task ShowOtherPullRequestsOffIsKept()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"ShowOtherPullRequests": false}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.ShowOtherPullRequests).IsFalse();
    }

    [Test]
    public async Task AFileWrittenBeforeShowCodeAlertsGetsTheDefault()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"ShowPullRequests": false}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.ShowCodeAlerts).IsTrue();
    }

    /// <summary>
    /// Turned off on the options page, it stays off.
    /// </summary>
    [Test]
    public async Task ShowCodeAlertsOffIsKept()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"ShowCodeAlerts": false}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.ShowCodeAlerts).IsFalse();
    }

    /// <summary>
    /// A string the file does not name reads as null rather than the empty the initializer says,
    /// which is what every scan and every options page would then have to guard against.
    /// </summary>
    [Test]
    public async Task AFileWrittenBeforeCodeDirectoryReadsAsEmpty()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"PollIntervalSeconds": 12}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.CodeDirectory).IsEqualTo("");
    }

    /// <summary>
    /// An array the file does not name reads as a default ImmutableArray, which throws when the
    /// grouping enumerates it rather than reading as the empty the initializer says.
    /// </summary>
    [Test]
    public async Task AFileWrittenBeforeGroupPrefixesReadsAsEmpty()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"PollIntervalSeconds": 12}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.GroupPrefixes.IsDefault).IsFalse();
    }

    /// <summary>
    /// A set the file does not name reads as null, which throws at the first group drawn rather
    /// than reading as none open.
    /// </summary>
    [Test]
    public async Task AFileWrittenBeforeOpenGroupsReadsAsEmpty()
    {
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(AppPaths.Settings, """{"PollIntervalSeconds": 12}""");
        var read = SettingsHelper.Read();
        await Assert.That(read.OpenGroups).IsEmpty();
        await Assert.That(read.Window).IsNull();
    }

    public void Dispose()
    {
        AppPaths.Directory = original;
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, true);
        }
    }
}
