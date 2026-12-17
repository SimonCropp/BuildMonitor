/// <summary>
/// The body that holds the two lists: where each goes, and which list a click is counted in.
/// </summary>
[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(Painting.Key)]
public class PanesPanelTests
{
    [Before(Test)]
    public void PinTheTheme() =>
        Palette.Use(Theme.Dark);

    /// <summary>
    /// Side by side, a click in the pull requests is counted in their rows. Counted in the builds',
    /// the click on a pull request selected the build at its row.
    /// </summary>
    [Test]
    public async Task AClickIsCountedInTheListItLandedIn()
    {
        using var form = Host(PullRequestFixtures.Split(), 1600, out var panel);
        Click(panel.PullRequestsCanvas, 1);
        var input = panel.Drain();
        await Assert.That(input.Pane).IsEqualTo(Pane.PullRequests);
        await Assert.That(input.ClickedRow).IsEqualTo(1);
    }

    /// <summary>
    /// A click in each list in one frame: the input names one list, so the second waits for the
    /// next frame rather than being counted in the first one's rows.
    /// </summary>
    [Test]
    public async Task AClickInEachListWaitsItsTurn()
    {
        using var form = Host(PullRequestFixtures.Split(), 1600, out var panel);
        Click(panel.PullRequestsCanvas, 1);
        Click(panel.BuildsCanvas, 2);
        var first = panel.Drain();
        var second = panel.Drain();
        await Assert.That((first.Pane, first.ClickedRow)).IsEqualTo((Pane.Builds, 2));
        await Assert.That((second.Pane, second.ClickedRow)).IsEqualTo((Pane.PullRequests, 1));
        await Assert.That(panel.Drain().Any).IsFalse();
    }

    /// <summary>
    /// Side by side, the pull requests start where the header puts their tab, and the line between
    /// the two takes the one pixel before them.
    /// </summary>
    [Test]
    public async Task SideBySideThePullRequestsStartWhereTheirTabDoes()
    {
        using var form = Host(PullRequestFixtures.Split(), 1600, out var panel);
        var split = PanesPanel.SplitAt(panel, panel.ClientSize.Width);
        await Assert.That(panel.PullRequestsCanvas.Parent!.Left).IsEqualTo(split);
        await Assert.That(panel.BuildsCanvas.Parent!.Right).IsEqualTo(split - 1);
        await Assert.That(panel.PullRequestsCanvas.Visible).IsTrue();
        await Assert.That(panel.BuildsCanvas.Visible).IsTrue();
    }

    /// <summary>
    /// Behind tabs only the shown list is drawn, and the other is laid out as tall, so the rows the
    /// session is told fit are the ones either list has.
    /// </summary>
    [Test]
    public async Task BehindTabsOnlyTheShownListShows()
    {
        using var form = Host(PullRequestFixtures.OnPullRequests(), 1000, out var panel);
        await Assert.That(panel.PullRequestsCanvas.Visible).IsTrue();
        await Assert.That(panel.BuildsCanvas.Visible).IsFalse();
        await Assert.That(panel.BuildsCanvas.VisibleRows).IsEqualTo(panel.PullRequestsCanvas.VisibleRows);
    }

    /// <summary>
    /// With one list the panel is the builds alone, as the window was before there were two.
    /// </summary>
    [Test]
    public async Task OneListIsTheBuildsAlone()
    {
        using var form = Host(Fixtures.WithBuilds(), 1600, out var panel);
        await Assert.That(panel.BuildsCanvas.Visible).IsTrue();
        await Assert.That(panel.PullRequestsCanvas.Visible).IsFalse();
        await Assert.That(panel.BuildsCanvas.Parent!.Width).IsEqualTo(panel.ClientSize.Width);
    }

    /// <summary>
    /// Shown, off screen, since a control's visibility is only its own once its form is.
    /// </summary>
    static Form Host(SessionState state, int width, out PanesPanel panel)
    {
        var form = new Form
        {
            StartPosition = FormStartPosition.Manual,
            Location = new(-20000, -20000),
            ClientSize = new(width, 400)
        };
        panel = new()
        {
            Dock = DockStyle.Fill
        };
        form.Controls.Add(panel);
        form.Show();
        var screen = ScreenBuilder.Build(state, Fixtures.Now);
        panel.Apply(screen, screen.Builds!);
        return form;
    }

    /// <summary>
    /// At the row's right end, past its chips, where a click selects the row rather than opening
    /// something.
    /// </summary>
    static void Click(RowsCanvas canvas, int row)
    {
        var method = typeof(Control).GetMethod("OnMouseDown", BindingFlags.NonPublic | BindingFlags.Instance)!;
        method.Invoke(canvas, [new MouseEventArgs(MouseButtons.Left, 1, canvas.Width - 3, canvas.RowHeight * row + canvas.RowHeight / 2, 0)]);
    }
}
