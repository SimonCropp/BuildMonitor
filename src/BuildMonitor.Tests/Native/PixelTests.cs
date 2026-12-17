/// <summary>
/// The native heads drawing each canonical state, captured offscreen. Opt in, because they need
/// a display (xvfb on Linux) and a rasteriser pinned by the CI job; Linux and macOS run the same
/// tests against different renderers, so the baselines are told apart by platform.
/// </summary>
[NotInParallel(nameof(PixelTests))]
public class PixelTests
{
    const int width = 1000;
    const int height = 640;
    // Where the Linux head lays the lists side by side: its font is larger than the Windows head's,
    // so it reports Panes.SplitColumns at about 1950 pixels rather than 1530.
    const int splitWidth = 1960;

    static IMonitorWindow? window;

    // A GL context belongs to the thread that made it, and TUnit does not promise to run a class's
    // hooks and tests on one thread, so everything that touches the window goes through this one.
    static OwnerThread? owner;

    [Before(Class)]
    public static void Open()
    {
        if (Environment.GetEnvironmentVariable(PixelTestAttribute.Variable) != "true")
        {
            return;
        }

        Bm.Resolve();
        owner = new();
        window = owner.Run(() =>
        {
            var opened = NativeMonitorWindow.Open("BuildMonitor", width, height, hidden: true, null, out var error);
            if (opened is null)
            {
                throw new(error!);
            }

            return opened;
        });
    }

    [After(Class)]
    public static void Close()
    {
        owner?.Run(() =>
        {
            window?.Dispose();
            return true;
        });
        owner?.Dispose();
        owner = null;
        window = null;
    }

    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 1)]
    public Task Builds() =>
        Capture(Fixtures.WithBuilds());

    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 2)]
    public Task Options() =>
        Capture(Fixtures.Options());

    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 3)]
    public Task ConnectionNew() =>
        Capture(Fixtures.ConnectionNew());

    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 4)]
    public Task Filters() =>
        Capture(Fixtures.Filters());

    // The rows of the repositories found under the code directory, whose chip is a folder rather
    // than a word. The only native baseline that shows it drawn.
    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 5)]
    public Task LocalRepos() =>
        Capture(Fixtures.WithLocalRepos());

    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 6)]
    public Task Connections() =>
        Capture(Fixtures.Connections());

    // A pipeline's pull requests on rows of their own, each sorted by its own status, and its main
    // green at the bottom.
    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 7)]
    public Task Lanes() =>
        Capture(Fixtures.WithLanes());

    // A closed group with the host's mark, behind its arrow, among builds that are not indented
    // for it. The other baselines show no group, so nothing else draws how these heads size and
    // place one.
    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 8)]
    public Task Groups() =>
        Capture(Fixtures.WithTwoFailures());

    // A prefix group, open: it names no one repository, so its row has no mark, and its members
    // are indented under it, one naming the repository it came from.
    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 9)]
    public Task PrefixGroup() =>
        Capture(MonitorSession.ToggleGroup(Fixtures.WithPrefixGroup(), Fixtures.VerifyPassing));

    // Pull requests watched in a window too narrow for both lists: the builds behind their tab,
    // the pull requests' beside it marked for the reviews waiting. The tabs take the header's
    // place, and no other baseline draws them.
    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 10)]
    public Task BuildsTab() =>
        Capture(PullRequestFixtures.WithPullRequests());

    // The pull requests' tab: the two sections, each row's checks, review mark and age, and the
    // folder chip on the one checked out under the code directory. Drawn by the code that draws a
    // build's row, less the bar, and with a narrower timing and chip column.
    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 11)]
    public Task PullRequests() =>
        Capture(PullRequestFixtures.OnPullRequests(Fixtures.WithLocalRepos()));

    // Both lists side by side, each under its own tab, the two halved as the managed side halves
    // them. Wider than the other captures, as a window has to be before it lays the lists out so.
    [Test]
    [PixelTest]
    [NotInParallel(nameof(PixelTests), Order = 12)]
    public Task Split() =>
        Capture(PullRequestFixtures.Split(), splitWidth);

    /// <summary>
    /// raylib does three things at the end of a frame it has drawn, behind one flag: puts it on the
    /// screen, reads input, and waits for the next frame. raylib 6.0's CMake turned that flag on, and
    /// bm_present leaves all three to raylib, so a frame it drew never reached the window. A capture
    /// draws into a texture and never gets that far, so every snapshot above kept passing. The wait
    /// is the one of the three that can be timed from here, so it stands for all of them.
    /// <para>
    /// Timed in the window, shown for as long as this takes, with every present a screen that is
    /// not the one before it. bm_present draws only into a window that is showing, and only a
    /// screen that is new to it, and a frame it does not draw it waits out by itself, whatever the
    /// flag. Last in the order, so the frames drawn here come after every capture rather than
    /// between two of them.
    /// </para>
    /// <para>
    /// Linux only. The macOS head waits for the next frame in its event pump rather than after
    /// drawing one, and its window can only be made on the main thread, which a test host does not
    /// run its tests on.
    /// </para>
    /// </summary>
    [Test]
    [PixelTest]
    [RunOn(TUnit.Core.Enums.OS.Linux)]
    [NotInParallel(nameof(PixelTests), Order = 13)]
    public async Task PresentWaitsForTheNextFrame()
    {
        // The same rows built twice. The head tells one screen from the next by whether it is the
        // instance it was last handed, so taking turns makes every present a screen to draw.
        Screen[] screens =
        [
            ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now),
            ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now)
        ];
        var elapsed = owner!.Run(() =>
        {
            var watch = new Stopwatch();
            window!.SetHidden(false);
            try
            {
                // So the timing starts on a frame boundary
                window.Present(screens[1]);
                watch.Start();
                for (var frame = 0; frame < 60; frame++)
                {
                    window.Present(screens[frame % 2]);
                }

                watch.Stop();
            }
            finally
            {
                window.SetHidden(true);
            }

            return watch.Elapsed;
        });

        // Sixty frames at sixty a second. Unpaced, they went by as fast as each could be drawn.
        await Assert.That(elapsed).IsGreaterThan(TimeSpan.FromMilliseconds(750));
    }

    static async Task Capture(SessionState state, int captureWidth = width)
    {
        // Pinned rather than System, so a capture does not depend on the theme of whoever ran it.
        var screen = ScreenBuilder.Build(
            state with
            {
                Settings = state.Settings with
                {
                    Theme = Theme.Dark
                }
            },
            Fixtures.Now);
        using var path = new TempFile("png");
        var captured = owner!.Run(() => window!.Capture(screen, captureWidth, height, path));
        await Assert.That(captured).IsTrue();
        await VerifyFile(path)
            .UniqueForOSPlatform();
    }
}

/// <summary>
/// One thread that runs whatever it is handed, in order, and blocks the caller until it is done.
/// </summary>
sealed class OwnerThread :
    IDisposable
{
    BlockingCollection<Action> work = new();
    Thread thread;

    public OwnerThread()
    {
        thread = new(() =>
        {
            foreach (var action in work.GetConsumingEnumerable())
            {
                action();
            }
        })
        {
            IsBackground = true,
            Name = nameof(OwnerThread)
        };
        thread.Start();
    }

    public T Run<T>(Func<T> func)
    {
        var source = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        work.Add(() =>
        {
            try
            {
                source.SetResult(func());
            }
            catch (Exception exception)
            {
                source.SetException(exception);
            }
        });
        return source.Task.GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        work.CompleteAdding();
        thread.Join();
        work.Dispose();
    }
}

public sealed class PixelTestAttribute() :
    SkipAttribute($"Set {Variable}=true to run pixel snapshots.")
{
    public const string Variable = "BUILDMONITOR_PIXEL_TESTS";

    public override Task<bool> ShouldSkip(TestRegisteredContext context) =>
        Task.FromResult(Environment.GetEnvironmentVariable(Variable) != "true");
}
