[TUnit.Core.Executors.STAThreadExecutor]
[NotInParallel(nameof(HeaderPanelTests))]
public class HeaderPanelTests
{
    [Test]
    public async Task TypingIsReportedAndApplyingIsNot()
    {
        using var panel = new HeaderPanel();
        panel.Apply("6 pipelines, 1 failing, 4 running", "");
        await Assert.That(panel.DrainSearch()).IsNull();

        var box = Box(panel);
        box.Text = "docs";
        await Assert.That(panel.DrainSearch()).IsEqualTo("docs");
        await Assert.That(panel.DrainSearch()).IsNull();

        // The session's text goes into a box without the focus and is not echoed back as an edit.
        panel.Apply("6 pipelines, 1 failing, 4 running", "main");
        await Assert.That(box.Text).IsEqualTo("main");
        await Assert.That(panel.DrainSearch()).IsNull();
    }

    [Test]
    public async Task ClearingEmptiesTheBoxOnlyWhenItHasText()
    {
        using var panel = new HeaderPanel();
        panel.Apply("6 pipelines, 1 failing, 4 running", "docs");
        await Assert.That(panel.ClearSearch()).IsTrue();
        await Assert.That(panel.DrainSearch()).IsEqualTo("");
        await Assert.That(panel.ClearSearch()).IsFalse();
    }

    /// <summary>
    /// The cross shows only while there is something to clear, and clicking it reports the empty
    /// box as the edit it is, the way typing the text away would.
    /// </summary>
    [Test]
    public async Task TheCrossShowsWithTextAndClearsIt()
    {
        using var panel = new HeaderPanel();
        var cross = Cross(panel);
        panel.Apply("6 pipelines, 1 failing, 4 running", "");
        await Assert.That(cross.Visible).IsFalse();

        panel.Apply("6 pipelines, 1 failing, 4 running", "docs");
        await Assert.That(cross.Visible).IsTrue();
        panel.DrainSearch();

        cross.PerformClick();
        await Assert.That(Box(panel).Text).IsEqualTo("");
        await Assert.That(panel.DrainSearch()).IsEqualTo("");
        await Assert.That(cross.Visible).IsFalse();
    }

    /// <summary>
    /// A tab asks for its list rather than showing it, so the session decides, and the ask is
    /// reported once.
    /// </summary>
    [Test]
    public async Task AClickOnATabAsksForItsList()
    {
        using var panel = new HeaderPanel
        {
            Width = 1000
        };
        var screen = ScreenBuilder.Build(PullRequestFixtures.WithPullRequests(), Fixtures.Now);
        panel.Apply(screen.Builds!.Header, "", screen.Panes);
        var tab = Tabs(panel).Single(_ => _.Tab.Pane == Pane.PullRequests);
        typeof(Control).GetMethod("OnClick", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(tab, [EventArgs.Empty]);
        await Assert.That(panel.DrainTab()).IsEqualTo(CommandKind.ShowPullRequestsPane);
        await Assert.That(panel.DrainTab()).IsEqualTo(CommandKind.None);
    }

    /// <summary>
    /// Side by side, each tab stands over its own list: the builds' within their half, and the pull
    /// requests' past the line between the two.
    /// </summary>
    [Test]
    public async Task SideBySideEachTabStandsOverItsList()
    {
        using var panel = new HeaderPanel
        {
            Width = 1600
        };
        var screen = ScreenBuilder.Build(PullRequestFixtures.Split(), Fixtures.Now);
        panel.Apply(screen.Builds!.Header, "", screen.Panes);
        var split = PanesPanel.SplitAt(panel, panel.Width);
        await Assert.That(Tabs(panel).Single(_ => _.Tab.Pane == Pane.Builds).Right).IsLessThanOrEqualTo(split);
        await Assert.That(Tabs(panel).Single(_ => _.Tab.Pane == Pane.PullRequests).Left).IsGreaterThan(split);
    }

    /// <summary>
    /// With one list there are no tabs, and the header is the counts' line it always was.
    /// </summary>
    [Test]
    public async Task OneListHasNoTabs()
    {
        using var panel = new HeaderPanel
        {
            Width = 1000
        };
        var screen = ScreenBuilder.Build(Fixtures.WithBuilds(), Fixtures.Now);
        panel.Apply(screen.Builds!.Header, "", screen.Panes);
        await Assert.That(screen.Panes).IsNull();
        await Assert.That(Tabs(panel).All(_ => _.Tab.Label.Length == 0)).IsTrue();
    }

    static IEnumerable<TabButton> Tabs(HeaderPanel panel) =>
        Descendants(panel).OfType<TabButton>();

    static TextBox Box(HeaderPanel panel) =>
        Descendants(panel).OfType<TextBox>().Single();

    static FormsButton Cross(HeaderPanel panel) =>
        Descendants(panel).OfType<FormsButton>().Single(_ => _.Text == "×");

    static IEnumerable<Control> Descendants(Control control)
    {
        foreach (Control child in control.Controls)
        {
            yield return child;
            foreach (var grandchild in Descendants(child))
            {
                yield return grandchild;
            }
        }
    }
}
