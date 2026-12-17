/// <summary>
/// The tools that read one build, asked for an older run of its key by the number list_runs
/// reports. Runs on one branch share the key, so without the number only the latest could be read,
/// and a failure two runs back that list_runs showed had no log to compare against.
/// </summary>
[NotInParallel(nameof(AppPaths))]
public class OlderRunTests :
    IDisposable
{
    const string failingBuild = "gh/Verify/test.yml/feature/inline";
    const string verify = "https://api.github.com/repos/VerifyTests/Verify/actions";

    string original = AppPaths.Directory;
    string directory = Path.Combine(Path.GetTempPath(), $"BuildMonitorOlderRun_{Guid.NewGuid():N}");

    public OlderRunTests() =>
        AppPaths.Directory = directory;

    /// <summary>
    /// The fixture's failing run 77 of feature/inline, and run 75 before it on the same branch,
    /// which failed another way. Each carries the reference a real poll would have left, which is
    /// what the provider composes its URLs from.
    /// </summary>
    static (MonitorTools Tools, InProcessClient Client) Create(FakeHttpHandler http)
    {
        var host = new SessionHost(Fixtures.WithBuilds());
        host.Mutate(_ =>
        {
            var latest = _.Builds.Single(_ => _.Key == failingBuild);
            var older = latest with
            {
                RunNumber = "75",
                Queued = latest.Queued - TimeSpan.FromHours(3),
                Started = latest.Started - TimeSpan.FromHours(3),
                Finished = latest.Finished - TimeSpan.FromHours(3),
                CommitSha = "older",
                ProviderRef = "VerifyTests/Verify|75|failure"
            };
            return _ with
            {
                Builds = _.Builds
                    .Replace(latest, latest with { ProviderRef = "VerifyTests/Verify|77|failure" })
                    .Add(older)
            };
        });
        var poller = new Poller(host, new MemorySecretStore(), new(), http);
        var handler = new MessageHandler(
            host,
            poller,
            _ =>
            {
            },
            _ =>
            {
            },
            new(),
            () => Fixtures.Now);
        var client = new InProcessClient(handler);
        return (new(client), client);
    }

    /// <summary>
    /// Each run's failed job and its log: run 77's job 72 and run 75's job 52.
    /// </summary>
    static FakeHttpHandler Handler() =>
        new FakeHttpHandler()
            .Get($"{verify}/runs/77/jobs?filter=latest&per_page=100&page=1", """{"total_count":1,"jobs":[{"id":72,"name":"build","conclusion":"failure"}]}""")
            .Get($"{verify}/jobs/72/logs", "error CS1002: ; expected\n")
            .Get($"{verify}/runs/75/jobs?filter=latest&per_page=100&page=1", """{"total_count":1,"jobs":[{"id":52,"name":"test","conclusion":"failure"}]}""")
            .Get($"{verify}/jobs/52/logs", "Permission denied\n");

    [Test]
    public async Task ListRunsListsTheOlderRunOnTheSameKey()
    {
        var (tools, _) = Create(Handler());
        var runs = await tools.ListRuns(failingBuild, Cancel.None);
        await Assert.That(string.Join(", ", runs.Select(_ => $"{_.Run} {_.Key}")))
            .IsEqualTo($"77 {failingBuild}, 76 gh/Verify/test.yml/main, 75 {failingBuild}");
    }

    [Test]
    public async Task GetBuildReadsTheRunAskedFor()
    {
        var (tools, _) = Create(Handler());
        await Assert.That((await tools.GetBuild(failingBuild, Cancel.None)).Run).IsEqualTo("77");
        var older = await tools.GetBuild(failingBuild, "75", Cancel.None);
        await Assert.That(older.Run).IsEqualTo("75");
        await Assert.That(older.Commit).IsEqualTo("older");
        await Assert.That((await tools.GetBuild(failingBuild, "77", Cancel.None)).Run).IsEqualTo("77");
    }

    /// <summary>
    /// An optional parameter a client sends as an empty string is left out, not a run named "".
    /// </summary>
    [Test]
    public async Task AnEmptyRunIsTheLatest()
    {
        var (tools, _) = Create(Handler());
        await Assert.That((await tools.GetBuild(failingBuild, " ", Cancel.None)).Run).IsEqualTo("77");
        await Assert.That(await tools.GetLog(failingBuild, "", 200, Cancel.None)).IsEqualTo("==> build <==\nerror CS1002: ; expected");
    }

    [Test]
    public async Task GetLogReadsTheOlderRun()
    {
        var (tools, _) = Create(Handler());
        await Assert.That(await tools.GetLog(failingBuild, null, 200, Cancel.None)).IsEqualTo("==> build <==\nerror CS1002: ; expected");
        await Assert.That(await tools.GetLog(failingBuild, "75", 200, Cancel.None)).IsEqualTo("==> test <==\nPermission denied");
    }

    [Test]
    public async Task DownloadArtifactsCollectsTheOlderRun()
    {
        var handler = Handler()
            .Get($"{verify}/runs/75/artifacts?per_page=100&page=1", """{"total_count":0,"artifacts":[]}""");
        var (tools, _) = Create(handler);
        var files = await tools.DownloadArtifacts(failingBuild, "75", Cancel.None);
        await Assert.That(files.Files).IsEquivalentTo(["log.txt"]);
        await Assert.That(await File.ReadAllTextAsync(Path.Combine(files.Directory, "log.txt"))).IsEqualTo("==> test <==\nPermission denied");
        await Assert.That(handler.Requests).DoesNotContain($"GET {verify}/runs/77/artifacts?per_page=100&page=1");
    }

    /// <summary>
    /// A run the tray does not hold, mistyped or polled out of the window, is refused before
    /// anything is fetched, pointing at list_runs, which says which runs can be asked for.
    /// </summary>
    [Test]
    public async Task AnUnknownRunPointsAtListRuns()
    {
        var handler = Handler();
        var (tools, _) = Create(handler);
        const string expected = $"No run 494 of {failingBuild} is held: list_runs lists the runs of a key that can be asked for";

        var getBuild = await Assert.That(async () => await tools.GetBuild(failingBuild, "494", Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(getBuild!.Message).IsEqualTo(expected);
        var getLog = await Assert.That(async () => await tools.GetLog(failingBuild, "494", 200, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(getLog!.Message).IsEqualTo(expected);
        var download = await Assert.That(async () => await tools.DownloadArtifacts(failingBuild, "494", Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(download!.Message).IsEqualTo(expected);

        // Run 76 is held, but on main, under another key.
        var otherKey = await Assert.That(async () => await tools.GetLog(failingBuild, "76", 200, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(otherKey!.Message).IsEqualTo($"No run 76 of {failingBuild} is held: list_runs lists the runs of a key that can be asked for");
        await Assert.That(handler.Requests).IsEmpty();
    }

    /// <summary>
    /// A tray older than the run line ignores it and answers for the run the key shows. Handed on,
    /// that would be the latest run's log passed off as the older one's, so it is refused instead,
    /// before the log is fetched.
    /// </summary>
    [Test]
    public async Task AnOlderTrayIsFoundOutRatherThanAnsweringForTheLatest()
    {
        var handler = Handler();
        var (_, client) = Create(handler);
        var olderTray = new MonitorTools(new IgnoresRun(client));
        var exception = await Assert.That(async () => await olderTray.GetLog(failingBuild, "75", 200, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).IsEqualTo("The tray running is older than this server and cannot read a run other than the latest: quit the tray from its menu and start BuildMonitor again.");
        await Assert.That(handler.Requests).IsEmpty();
        // The latest, asked for by its number, is what such a tray answers with anyway.
        await Assert.That((await olderTray.GetBuild(failingBuild, "77", Cancel.None)).Run).IsEqualTo("77");
    }

    /// <summary>
    /// The wire as a tray older than the run line reads it: the line dropped, as an unknown line is.
    /// </summary>
    sealed class IgnoresRun(IProtocolClient inner) : IProtocolClient
    {
        public Task<Response> Send(Message message, Cancel cancel) =>
            inner.Send(message with { Run = null }, cancel);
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
