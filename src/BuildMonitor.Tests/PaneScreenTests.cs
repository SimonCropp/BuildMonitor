/// <summary>
/// The builds page holding its two lists, rendered as text: the tabs a narrow window shows, the two
/// lists side by side in a wide one, and the pull request list in each state it can be in. Every
/// other screen test leaves pull requests unwatched, so their snapshots hold the builds alone.
/// </summary>
public class PaneScreenTests
{
    /// <summary>
    /// The fixtures' 120 columns hold one list at a time. The builds' tab is shown, with the counts
    /// that used to sit beside the title now on it.
    /// </summary>
    [Test]
    public Task BuildsTab() =>
        Verify(Fixtures.Render(PullRequestFixtures.WithPullRequests()));

    /// <summary>
    /// Review requests first, the longest waiting first, then the user's own, the one sent back
    /// first. Each leads with its checks' square and its repository, then its number and title, the
    /// word the pixel heads draw as the review's mark, and how long it has waited.
    /// </summary>
    [Test]
    public Task PullRequestsTab() =>
        Verify(Fixtures.Render(PullRequestFixtures.OnPullRequests()));

    /// <summary>
    /// DiffEngine is checked out, so its row carries the folder chip, as its builds' rows do.
    /// </summary>
    [Test]
    public Task PullRequestsWithLocalRepos() =>
        Verify(Fixtures.Render(PullRequestFixtures.OnPullRequests(Fixtures.WithLocalRepos())));

    [Test]
    public Task Split() =>
        Verify(Fixtures.Render(PullRequestFixtures.Split()));

    [Test]
    public Task SplitFocusedOnPullRequests() =>
        Verify(Fixtures.Render(MonitorSession.ShowPane(PullRequestFixtures.Split(), Pane.PullRequests)));

    /// <summary>
    /// The filter box is one for both lists, and each list says what it matched.
    /// </summary>
    [Test]
    public Task SearchedAcrossPanes() =>
        Verify(Fixtures.Render(MonitorSession.Search(PullRequestFixtures.Split(), "verify")));

    /// <summary>
    /// A closed section keeps its header and count, as a closed group of builds does.
    /// </summary>
    [Test]
    public Task SectionClosed() =>
        Verify(Fixtures.Render(MonitorSession.ToggleSection(PullRequestFixtures.OnPullRequests(), PullRequestSection.Yours)));

    /// <summary>
    /// The user's own waiting only on a review, opened from their closed header, the most recently
    /// touched first.
    /// </summary>
    [Test]
    public Task WaitingOnReviewOpened() =>
        Verify(Fixtures.Render(MonitorSession.ToggleSection(PullRequestFixtures.OnPullRequests(), PullRequestSection.Waiting)));

    [Test]
    public Task PullRequestsLoading() =>
        Verify(Fixtures.Render(MonitorSession.ShowPane(PullRequestFixtures.Watching(), Pane.PullRequests)));

    [Test]
    public Task PullRequestsEmpty() =>
        Verify(Fixtures.Render(MonitorSession.ShowPane(MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", []), Pane.PullRequests)));

    /// <summary>
    /// A search that has never answered says why in the list, and the footer says it too, where it
    /// is seen from the builds' tab.
    /// </summary>
    [Test]
    public Task PullRequestsError() =>
        Verify(Fixtures.Render(MonitorSession.ShowPane(MonitorSession.PullRequestsFailed(PullRequestFixtures.Watching(), "gh", "Searching for pull requests failed: Bad credentials"), Pane.PullRequests)));

    /// <summary>
    /// A connection that needs signing in is never asked, so its list says that rather than that
    /// nothing is waiting.
    /// </summary>
    [Test]
    public async Task PullRequestsUnaskedWhileSignedOut()
    {
        var state = MonitorSession.SetHealth(PullRequestFixtures.Watching(), "gh", ConnectionHealth.NeedsAuth);
        var screen = ScreenBuilder.Build(MonitorSession.ShowPane(state, Pane.PullRequests), Fixtures.Now);
        await Assert.That(screen.PullRequests!.Empty).IsEqualTo("Sign in to GitHub to see its pull requests");
    }

    /// <summary>
    /// Hung from the pull requests' own left edge, beside the builds rather than over them.
    /// </summary>
    [Test]
    public Task PullRequestMenuOpen()
    {
        var state = PullRequestFixtures.Split();
        state = MonitorSession.ShowPane(state, Pane.PullRequests);
        return Verify(Fixtures.Render(MonitorSession.OpenPullRequestMenu(state, PullRequestFixtures.RowOf(state, "1412"))));
    }

    [Test]
    public Task SectionMenuOpen()
    {
        var state = PullRequestFixtures.OnPullRequests();
        return Verify(Fixtures.Render(MonitorSession.OpenPullRequestMenu(state, 0)));
    }

    /// <summary>
    /// A build's menu in a split window stays over the builds.
    /// </summary>
    [Test]
    public Task BuildMenuInSplit()
    {
        var state = PullRequestFixtures.Split();
        return Verify(Fixtures.Render(MonitorSession.OpenMenu(state, 2)));
    }

    /// <summary>
    /// The pull request list scrolled past the window, with the last row selected.
    /// </summary>
    [Test]
    public Task PullRequestsScrolled()
    {
        var state = MonitorSession.Resize(PullRequestFixtures.OnPullRequests(), 120, 10);
        return Verify(Fixtures.Render(MonitorSession.ScrollEnd(MonitorSession.SelectPullRequestRow(state, 7))))
            .Snapshot(
                """
                +----------------------------------------------------------------------------------------------------------------------+
                | [Builds: 6 pipelines, 1 failing, 4 running] [*Waiting on you: 2 to review, 3 yours, 2 in review*] Filter: [        > |
                +----------------------------------------------------------------------------------------------------------------------+
                |   +     DiffEngine        conflict #640 Tray rewrite                                5d                               |
                |         BuildMonitor      draft    #171 Draft: Pull request pane                    1h                               |
                |   +     Verify            approved #1409 Async scrubbers                            2h                               |
                | >   [+] Waiting on review          2 pull requests                                                                   |
                +----------------------------------------------------------------------------------------------------------------------+
                | [Refresh] [Connections] [Options] [Filters] [Hide]                                                     Polled 5s ago |
                +----------------------------------------------------------------------------------------------------------------------+
                tray: Failed "BuildMonitor: Verify failing, 4 running, 2 reviews requested"
                  Open
                  Waiting on you
                  Refresh
                  Connections
                  Options
                  Filters
                  Open logs
                  Raise issue
                  Update
                  Exit
                """);
    }
}
