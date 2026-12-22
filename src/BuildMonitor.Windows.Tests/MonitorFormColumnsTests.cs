/// <summary>
/// The window's width in characters of its font, which is what the session decides between the
/// two lists behind tabs and the two side by side by. Counted as a fixed 120, as it was before
/// there were two lists, no width of window would ever have split.
/// </summary>
[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(Painting.Key)]
public class MonitorFormColumnsTests
{
    [Test]
    [Arguments(MonitorProgram.WindowWidth, PaneArrangement.Tabs)]
    [Arguments(1400, PaneArrangement.Tabs)]
    [Arguments(1600, PaneArrangement.Split)]
    [Arguments(1920, PaneArrangement.Split)]
    public async Task TheWidthDecides(int width, PaneArrangement expected)
    {
        using var form = new MonitorForm(ScreenBuilder.Title, width, MonitorProgram.WindowHeight);
        var state = MonitorSession.Resize(PullRequestFixtures.WithPullRequests(), form.Columns, 30);
        await Assert.That(Panes.Arrangement(state)).IsEqualTo(expected);
    }

    /// <summary>
    /// None while minimized, so the session keeps the width it had. A minimized window's client
    /// area is empty, and counted as one column it put a window wide enough for the two lists side
    /// by side behind tabs, which it came back from the taskbar showing.
    /// </summary>
    [Test]
    public async Task AMinimizedWindowReportsNoColumns()
    {
        using var form = new MonitorForm(ScreenBuilder.Title, 1600, MonitorProgram.WindowHeight)
        {
            Opacity = 0,
            ShowInTaskbar = false
        };
        form.Show();
        Application.DoEvents();
        await Assert.That(form.Drain().Columns).IsGreaterThan(0);

        form.WindowState = FormWindowState.Minimized;
        var input = form.Drain();
        await Assert.That(input.Minimized).IsTrue();
        await Assert.That(input.Columns).IsEqualTo(0);
    }
}
