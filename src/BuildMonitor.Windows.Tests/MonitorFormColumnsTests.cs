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
}
