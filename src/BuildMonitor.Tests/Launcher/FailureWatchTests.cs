/// <summary>
/// Which failures a channel announces. Each is told once, and only one that finished after the watch
/// began, so a tray just started or restarted, or one whose first poll the request quota spreads over
/// several cycles, does not announce every failure the account already had.
/// </summary>
public class FailureWatchTests
{
    static DateTimeOffset began = Fixtures.Now;
    static DateTimeOffset before = Fixtures.Now - TimeSpan.FromHours(3);
    static DateTimeOffset after = Fixtures.Now + TimeSpan.FromMinutes(2);

    static FailureWatch Watch() =>
        new(() => began);

    static BuildDto Failed(string key, string run, DateTimeOffset? at, string connection = "GitHub") =>
        new(
            key,
            connection,
            "test.yml",
            "VerifyTests/Verify",
            "main",
            run,
            nameof(BuildStatus.Failed),
            null,
            null,
            at,
            -1,
            "",
            "",
            null,
            null,
            null,
            null,
            null,
            null,
            false,
            false);

    static List<ConnectionDto> Polled(params string[] ids) =>
        [.. ids.Select(_ => new ConnectionDto(_, "GitHub", "GitHub Actions", "Ok", null, Fixtures.Now, 1))];

    static List<ConnectionDto> Unpolled(params string[] ids) =>
        [.. ids.Select(_ => new ConnectionDto(_, "GitHub", "GitHub Actions", "Unknown", null, null, 0))];

    [Test]
    public async Task AFailureIsNewsOnceAfterTheFirstLook()
    {
        var watch = Watch();
        await Assert.That(watch.Next([Failed("gh/a/main", "1", before)], Polled("gh"))).IsEmpty();

        var news = watch.Next([Failed("gh/a/main", "1", before), Failed("gh/b/main", "7", after)], Polled("gh"));
        await Assert.That(news.Select(_ => _.Key)).IsEquivalentTo(["gh/b/main"]);
        await Assert.That(watch.Next([Failed("gh/a/main", "1", before), Failed("gh/b/main", "7", after)], Polled("gh"))).IsEmpty();
    }

    /// <summary>
    /// A new run failing, or the same run failing again at another time, as a retry under the same
    /// number does, is news; the same failure seen again is not.
    /// </summary>
    [Test]
    public async Task ARetryThatFailsAgainIsNews()
    {
        var watch = Watch();
        watch.Next([Failed("gh/a/main", "1", before)], Polled("gh"));
        var news = watch.Next([Failed("gh/a/main", "1", after)], Polled("gh"));
        await Assert.That(news.Count).IsEqualTo(1);
    }

    /// <summary>
    /// The tray this server started, before its first poll, lists nothing, and its first poll lists
    /// every failure the account has. None of them is news.
    /// </summary>
    [Test]
    public async Task AConnectionsFirstPollIsNotNews()
    {
        var watch = Watch();
        await Assert.That(watch.Next([], Unpolled("gh"))).IsEmpty();
        await Assert.That(watch.Next([Failed("gh/a/main", "1", before), Failed("gh/b/main", "2", before)], Polled("gh"))).IsEmpty();
        await Assert.That(watch.Next([Failed("gh/a/main", "1", before), Failed("gh/b/main", "2", before), Failed("gh/c/main", "3", after)], Polled("gh")).Select(_ => _.Key))
            .IsEquivalentTo(["gh/c/main"]);
    }

    /// <summary>
    /// The request quota puts a large account's later groups off past its first cycle, so the
    /// connection reads as polled while most of its pipelines are yet to be fetched. Their failures
    /// arriving a cycle later are as old as the first group's, and no more news.
    /// </summary>
    [Test]
    public async Task AGroupFetchedForTheFirstTimeAfterTheRestIsNotNews()
    {
        var watch = Watch();
        watch.Next([Failed("gh/a/main", "1", before)], Polled("gh"));
        var news = watch.Next([Failed("gh/a/main", "1", before), Failed("gh/late/main", "40", before)], Polled("gh"));
        await Assert.That(news).IsEmpty();
    }

    /// <summary>
    /// A pipeline quiet long enough that the tray polls it rarely may be seen first with its new run
    /// already failed. It failed during the session, so it is news.
    /// </summary>
    [Test]
    public async Task AQuietPipelinesFirstRunFailingIsNews()
    {
        var watch = Watch();
        watch.Next([], Polled("gh"));
        var news = watch.Next([Failed("gh/quiet/main", "1", after)], Polled("gh"));
        await Assert.That(news.Select(_ => _.Key)).IsEquivalentTo(["gh/quiet/main"]);
    }

    /// <summary>
    /// The tray learns of a failure at its next poll, so one that finished a moment before the
    /// session began, and is first listed after, is still news.
    /// </summary>
    [Test]
    public async Task AFailureJustBeforeTheWatchBeganIsNews()
    {
        var watch = Watch();
        watch.Next([], Polled("gh"));
        var news = watch.Next([Failed("gh/a/main", "1", began - TimeSpan.FromMinutes(1))], Polled("gh"));
        await Assert.That(news.Count).IsEqualTo(1);
    }

    /// <summary>
    /// A tray restarting answers with nothing, then lists again the failures it had. They were seen
    /// before it restarted, so they are not news when they come back.
    /// </summary>
    [Test]
    public async Task ATrayRestartingDoesNotRetellItsFailures()
    {
        var watch = Watch();
        watch.Next([Failed("gh/a/main", "1", before)], Polled("gh"));
        watch.Next([Failed("gh/a/main", "1", before)], Polled("gh"));
        await Assert.That(watch.Next([], Unpolled("gh"))).IsEmpty();
        await Assert.That(watch.Next([Failed("gh/a/main", "1", before)], Polled("gh"))).IsEmpty();
    }

    /// <summary>
    /// A failure with no finish to date it goes by its connection: news once that connection had
    /// been polled. Two connections may share a name, so it is told by the id the key begins with:
    /// by name, the second one's first poll read as news because the first had been polled.
    /// </summary>
    [Test]
    public async Task AnUndatedFailureGoesByItsConnectionsId()
    {
        var watch = Watch();
        watch.Next([], [.. Polled("first"), .. Unpolled("second")]);
        var news = watch.Next([Failed("first/a/main", "1", null), Failed("second/b/main", "5", null)], Polled("first", "second"));
        await Assert.That(news.Select(_ => _.Key)).IsEquivalentTo(["first/a/main"]);
    }
}
