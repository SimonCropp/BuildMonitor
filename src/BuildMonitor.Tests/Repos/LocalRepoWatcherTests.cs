/// <summary>
/// The watcher is the one part of the feature that touches the disk while the app runs, so these
/// go through a real directory rather than a double.
/// </summary>
public class LocalRepoWatcherTests
{
    static readonly TimeSpan settle = TimeSpan.FromMilliseconds(20);

    [Test]
    public async Task ScansWhatIsThereWhenItIsPointedAtADirectory()
    {
        using var root = new TempDirectory();
        Repo(root, "DiffEngine", "https://github.com/VerifyTests/DiffEngine.git");
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle);

        watcher.Sync(root);

        var repos = await Until(host, _ => _.Count > 0);
        await Assert.That(LocalRepos.Find(repos, "VerifyTests/DiffEngine")).IsEqualTo(Path.Combine(root, "DiffEngine"));
    }

    /// <summary>
    /// The second checkout can only have been found by watching: the scan that ran when Sync was
    /// called could not have seen it.
    /// </summary>
    [Test]
    public async Task NoticesACheckoutThatAppearsAfterwards()
    {
        using var root = new TempDirectory();
        Repo(root, "DiffEngine");
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle);
        watcher.Sync(root);
        await Until(host, _ => _.Count == 1);

        MoveIn(root, "Verify");

        var repos = await Until(host, _ => _.Count == 2);
        await Assert.That(LocalRepos.Find(repos, "Verify")).IsEqualTo(Path.Combine(root, "Verify"));
    }

    [Test]
    public async Task NoticesACheckoutThatAppearsInAnOrganisationFolder()
    {
        using var root = new TempDirectory();
        Repo(root, "DiffEngine");
        var organisation = Path.Combine(root, "VerifyTests");
        Directory.CreateDirectory(organisation);
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle);
        watcher.Sync(root);
        await Until(host, _ => _.Count == 1);

        MoveIn(organisation, "Verify");

        var repos = await Until(host, _ => _.Count == 2);
        await Assert.That(LocalRepos.Find(repos, "Verify")).IsEqualTo(Path.Combine(organisation, "Verify"));
    }

    /// <summary>
    /// One watcher per folder a checkout can appear in, and none on a checkout or a folder at the
    /// deepest level: watching those as well came to 184 watchers rather than 5.
    /// </summary>
    [Test]
    public async Task WatchesOnlyTheFoldersACheckoutCanAppearIn()
    {
        using var root = new TempDirectory();
        Repo(root, "DiffEngine");
        var organisation = Path.Combine(root, "VerifyTests");
        Repo(organisation, "Verify");
        Directory.CreateDirectory(Path.Combine(organisation, "Notes"));
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle);
        watcher.Sync(root);
        await Until(host, _ => _.Count == 2);

        await Assert.That(watcher.Watched).IsEquivalentTo([root.Path, organisation]);
    }

    /// <summary>
    /// No watcher hears a checkout's .git go, since the checkout is not watched, so only the scan
    /// on a clock can take its folder away.
    /// </summary>
    [Test]
    public async Task NoticesACheckoutLosingItsGitAtTheNextRescan()
    {
        using var root = new TempDirectory();
        Repo(root, "DiffEngine");
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle, TimeSpan.FromMilliseconds(100));
        watcher.Sync(root);
        await Until(host, _ => _.Count == 1);

        Directory.Delete(Path.Combine(root, "DiffEngine", ".git"), true);

        await Until(host, _ => _.Count == 0);
    }

    /// <summary>
    /// A rescan that finds what was there already leaves the state as it was, rather than handing
    /// the window a new one to build every row from, and keeps the watchers it had.
    /// </summary>
    [Test]
    public async Task ARescanThatFindsNothingNewChangesNothing()
    {
        using var root = new TempDirectory();
        Repo(root, "DiffEngine");
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle, TimeSpan.FromMilliseconds(50));
        watcher.Sync(root);
        await Until(host, _ => _.Count == 1);
        var found = host.State;
        var watched = watcher.Watched;

        await Task.Delay(400);

        await Assert.That(host.State).IsSameReferenceAs(found);
        await Assert.That(watcher.Watched).IsEquivalentTo(watched);
    }

    /// <summary>
    /// Pointed at another directory, what it shows is that one's, and stays so: no scan of the
    /// first lands after it.
    /// </summary>
    [Test]
    public async Task PointedElsewhereItKeepsToTheNewDirectory()
    {
        using var first = new TempDirectory();
        Repo(first, "DiffEngine");
        using var second = new TempDirectory();
        Repo(second, "Verify");
        Repo(second, "Scry");
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle, TimeSpan.FromMilliseconds(30));
        watcher.Sync(first);
        await Until(host, _ => _.Count == 1);

        watcher.Sync(second);
        await Until(host, _ => _.Count == 2);
        await Task.Delay(300);

        await Assert.That(host.State.ScannedCodeDirectory).IsEqualTo(second.Path);
        await Assert.That(host.State.LocalRepos.Count).IsEqualTo(2);
        await Assert.That(watcher.Watched).IsEquivalentTo([second.Path]);
    }

    [Test]
    public async Task PointingItAtNothingClearsWhatItFound()
    {
        using var root = new TempDirectory();
        Repo(root, "DiffEngine");
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle);
        watcher.Sync(root);
        await Until(host, _ => _.Count > 0);

        watcher.Sync("");

        await Until(host, _ => _.Count == 0);
    }

    /// <summary>
    /// A path the user typed and has not created yet is ordinary, and must not take the tray down
    /// with it.
    /// </summary>
    [Test]
    public async Task ADirectoryThatIsNotThereFindsNothing()
    {
        var host = new SessionHost(SessionState.Start(new()));
        using var watcher = new LocalRepoWatcher(host, settle);

        watcher.Sync(Path.Combine(Path.GetTempPath(), $"BuildMonitorGone_{Guid.NewGuid():N}"));
        await Task.Delay(200);

        await Assert.That(host.State.LocalRepos).IsEmpty();
    }

    /// <summary>
    /// Polls rather than waits on a signal: the scan lands from the thread pool, which is how
    /// every other background part of the app reports back.
    /// </summary>
    static async Task<ImmutableDictionary<string, string>> Until(SessionHost host, Func<ImmutableDictionary<string, string>, bool> wanted)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (true)
        {
            var repos = host.State.LocalRepos;
            if (wanted(repos))
            {
                return repos;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new($"The watcher never reported what was wanted; it last held {repos.Count} repositories");
            }

            await Task.Delay(20);
        }
    }

    /// <summary>
    /// A checkout put in place whole, by one rename, rather than as its folder and then its .git.
    /// Made in place, a rescan that landed between the two found a plain folder, and the twenty
    /// milliseconds these tests settle for is less than a loaded runner can stall a thread between
    /// two directory creations. At the deepest level nothing watches that folder by design, so the
    /// .git that followed was heard by nothing and the test waited out its deadline. One level up
    /// the rescan does watch it, but only from when it rearms, so a .git made between the scan and
    /// the rearm was missed the same way. The app settles for 750, and git clone makes its .git as
    /// soon as its folder.
    /// </summary>
    static void MoveIn(string root, string name)
    {
        using var staging = new TempDirectory();
        Repo(staging, name);
        Directory.Move(Path.Combine(staging, name), Path.Combine(root, name));
    }

    static void Repo(string root, string name, string? origin = null)
    {
        var directory = Path.Combine(root, name);
        Directory.CreateDirectory(Path.Combine(directory, ".git"));
        if (origin is not null)
        {
            File.WriteAllText(
                Path.Combine(directory, ".git", "config"),
                $"[remote \"origin\"]\n\turl = {origin}\n");
        }
    }
}
