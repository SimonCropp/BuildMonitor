/// <summary>
/// An organization that has not granted the sign in access, on a connection that otherwise works:
/// its builds were missing with the connection reading as ok, and nothing said why.
/// </summary>
public class NoAccessTests
{
    const string grantUrl = "https://github.com/settings/connections/applications/Ov23lidsjnhnW0pniEFX";

    static int ButtonIndex(SessionState state, CommandKind command) =>
        ScreenBuilder.Buttons(state).ToList().FindIndex(_ => _.Command == command);

    [Test]
    public Task Screen() =>
        Verify(Fixtures.Render(Fixtures.NoAccess()));

    [Test]
    public Task Connections() =>
        Verify(Fixtures.Render(MonitorSession.OpenConnections(Fixtures.NoAccess())));

    [Test]
    public async Task TheFooterNamesItAndItsTooltipSaysWhatToDo()
    {
        var screen = ScreenBuilder.Build(Fixtures.NoAccess(), Fixtures.Now);
        await Assert.That(screen.Status).IsEqualTo("GitHub: no access to WebScry · Polled 5s ago");
        await Assert.That(screen.StatusTooltip.Replace('\n', ' ')).IsEqualTo("GitHub: no access to WebScry. The organisation has not let BuildMonitor in, so only the runs of your own open pull requests show. Grant access or ask an owner to, then Refresh, or exclude the organisation in Filters.");
    }

    /// <summary>
    /// It can stand for days, and in place of the poll it left a refresh showing nothing. The
    /// connection is not named twice, and the tooltip keeps the line about its poll.
    /// </summary>
    [Test]
    public async Task ARefreshStillShowsHowFarItHasGot()
    {
        var state = MonitorSession.SetHealth(Fixtures.NoAccess(), Fixtures.GitHub.Id, ConnectionHealth.Polling);
        var screen = ScreenBuilder.Build(state, Fixtures.Now);
        await Assert.That(screen.Status).IsEqualTo("GitHub: no access to WebScry · polling");
        await Assert.That(screen.StatusTooltip).EndsWith("\nGitHub: polling");
    }

    [Test]
    public async Task AnotherConnectionsPollIsNamed()
    {
        var state = MonitorSession.SetHealth(Fixtures.NoAccess(), Fixtures.Jenkins.Id, ConnectionHealth.Polling);
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("GitHub: no access to WebScry · Jenkins: polling");
        state = MonitorSession.SetHealth(state, Fixtures.GitHub.Id, ConnectionHealth.Polling);
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("GitHub: no access to WebScry · GitHub: polling (+1 more)");
    }

    [Test]
    public async Task GrantAccessOpensTheAppsOwnPage()
    {
        var actions = new RecordingActions();
        var state = Fixtures.NoAccess();
        InputApplier.Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.GrantAccess)), actions.Actions, new FakeWindow());
        await Assert.That(actions.Calls).IsEquivalentTo([$"OpenUrl {grantUrl}"]);
    }

    /// <summary>
    /// A click on the footer copies it, but this line is about a page rather than an error to paste.
    /// </summary>
    [Test]
    public async Task ClickingTheFooterOpensTheAppsOwnPage()
    {
        var actions = new RecordingActions();
        var state = ClickFooter(Fixtures.NoAccess(), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"OpenUrl {grantUrl}"]);
        await Assert.That(state.Clipboard).IsNull();
    }

    /// <summary>
    /// With something else in front of it, the line clicked is that, so it is what is copied.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ClickingAnotherLineStillCopiesIt(bool message)
    {
        var actions = new RecordingActions();
        var state = message
            ? MonitorSession.SetStatus(Fixtures.NoAccess(), "Retrying Build")
            : MonitorSession.SetHealth(Fixtures.NoAccess(), Fixtures.Jenkins.Id, ConnectionHealth.Error, "500");
        var shown = ScreenBuilder.Status(state, Fixtures.Now);
        state = ClickFooter(state, actions);
        await Assert.That(actions.Calls).IsEmpty();
        await Assert.That(state.Clipboard?.Text).IsEqualTo(shown);
    }

    static SessionState ClickFooter(SessionState state, RecordingActions actions) =>
        InputApplier.Apply(state, new(Key: CommandKind.CopyStatus), actions.Actions, new FakeWindow());

    /// <summary>
    /// A connection that is not working is named first, so the button is about that one, and the
    /// organization waits behind the count.
    /// </summary>
    [Test]
    public async Task ABrokenConnectionComesFirst()
    {
        var state = MonitorSession.SetHealth(Fixtures.NoAccess(), Fixtures.Jenkins.Id, ConnectionHealth.Error, "500");
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("Jenkins: error: 500 (+1 more)");
        await Assert.That(ButtonIndex(state, CommandKind.GrantAccess)).IsEqualTo(-1);
        await Assert.That(ButtonIndex(state, CommandKind.EditUnhealthyConnection)).IsNotEqualTo(-1);
    }

    [Test]
    public async Task NothingBlockedGetsNoButton() =>
        await Assert.That(ButtonIndex(Fixtures.WithBuilds(), CommandKind.GrantAccess)).IsEqualTo(-1);

    /// <summary>
    /// Everything else on the connection polls, so the icon still says how the builds are.
    /// </summary>
    [Test]
    public async Task TheTrayIconIsLeftToTheBuilds() =>
        await Assert.That(ScreenBuilder.Tray(Fixtures.NoAccess()).Icon).IsEqualTo(ScreenBuilder.Tray(Fixtures.WithBuilds()).Icon);

    /// <summary>
    /// A cycle that fetched nothing new but found an organization in the way, or let in, is applied.
    /// </summary>
    [Test]
    public async Task FindingOneIsAChange()
    {
        var state = Fixtures.NoAccess();
        var outcome = new FetchOutcome(Fixtures.GitHubPipelines, [], [], [], ConnectionHealth.Ok, null, null, BuildAccess.Change);
        var same = outcome with
        {
            BlockedBy = ["WebScry"]
        };
        await Assert.That(MonitorSession.FetchChanges(state, Fixtures.GitHub.Id, same, Fixtures.Now)).IsFalse();
        await Assert.That(MonitorSession.FetchChanges(state, Fixtures.GitHub.Id, outcome, Fixtures.Now)).IsTrue();
    }

    [Test]
    public async Task AnAssistantIsTold()
    {
        var connections = Snapshot.Connections(Fixtures.NoAccess());
        await Assert.That(connections.Single(_ => _.Id == Fixtures.GitHub.Id).BlockedBy!).IsEquivalentTo(["WebScry"]);
        await Assert.That(connections.Single(_ => _.Id == Fixtures.Jenkins.Id).BlockedBy).IsNull();
    }
}
