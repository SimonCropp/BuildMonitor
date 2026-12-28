/// <summary>
/// What a poll for code scanning alerts does to the state, and which of them are shown.
/// </summary>
public class CodeAlertStateTests
{
    static SessionState Polled(params CodeAlert[] alerts) =>
        MonitorSession.ApplyCodeAlerts(Fixtures.WithBuilds(), "gh", alerts);

    static IEnumerable<string> Shown(SessionState state) =>
        AlertList.Shown(state).Select(_ => _.Number);

    /// <summary>
    /// In order of severity, whatever order the host answers in, and the newest first among those
    /// equally severe.
    /// </summary>
    [Test]
    public async Task TheMostSevereFirstThenTheNewest()
    {
        var state = Polled(
            CodeAlertFixtures.Make(8, AlertSeverity.Note),
            CodeAlertFixtures.Make(7, AlertSeverity.Unrated),
            CodeAlertFixtures.Make(6, AlertSeverity.High),
            CodeAlertFixtures.Make(5, AlertSeverity.Critical),
            CodeAlertFixtures.Make(4, AlertSeverity.Error),
            CodeAlertFixtures.Make(3, AlertSeverity.High),
            CodeAlertFixtures.Make(2, AlertSeverity.Medium),
            CodeAlertFixtures.Make(1, AlertSeverity.Warning),
            CodeAlertFixtures.Make(9, AlertSeverity.Low));

        await Assert.That(string.Join(' ', Shown(state))).IsEqualTo("5 3 6 4 2 1 9 8 7");
    }

    [Test]
    public async Task APollReplacesTheConnectionsAlerts()
    {
        var state = Polled(CodeAlertFixtures.Make(1), CodeAlertFixtures.Make(2));
        var fixedOne = MonitorSession.ApplyCodeAlerts(state, "gh", [CodeAlertFixtures.Make(2)]);
        await Assert.That(Shown(fixedOne)).IsEquivalentTo(["2"]);
    }

    /// <summary>
    /// The same state rather than an equal one, which is what keeps a poll that found nothing new
    /// from drawing the window again.
    /// </summary>
    [Test]
    public async Task APollThatFoundTheSameChangesNothing()
    {
        var state = Polled(CodeAlertFixtures.Make(1));
        await Assert.That(ReferenceEquals(MonitorSession.ApplyCodeAlerts(state, "gh", [CodeAlertFixtures.Make(1)]), state)).IsTrue();
    }

    /// <summary>
    /// Two GitHub connections, a work account's and a personal one's, can both watch a repository.
    /// </summary>
    [Test]
    public async Task AnAlertTwoConnectionsListIsShownOnce()
    {
        var state = Fixtures.WithBuilds();
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            Connections = [.. state.Settings.Connections, Fixtures.GitHub with {Id = "gh2", Name = "Work"}]
        });
        state = MonitorSession.ApplyCodeAlerts(state, "gh", [CodeAlertFixtures.Make(1)]);
        state = MonitorSession.ApplyCodeAlerts(state, "gh2", [CodeAlertFixtures.Make(1, connectionId: "gh2"), CodeAlertFixtures.Make(2, connectionId: "gh2")]);
        await Assert.That(Shown(state)).IsEquivalentTo(["1", "2"]);
    }

    /// <summary>
    /// Turned off, they go, and a poll already on its way when the option was saved does not bring
    /// them back.
    /// </summary>
    [Test]
    public async Task NothingIsKeptWhileTheOptionIsOff()
    {
        var state = Polled(CodeAlertFixtures.Make(1));
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            ShowCodeAlerts = false
        });
        await Assert.That(state.CodeAlerts).IsEmpty();
        await Assert.That(state.CodeAlertPolls).IsEmpty();

        var late = MonitorSession.ApplyCodeAlerts(state, "gh", [CodeAlertFixtures.Make(1)]);
        await Assert.That(late.CodeAlerts).IsEmpty();
        await Assert.That(MonitorSession.CodeAlertsFailed(late, "gh", "502").CodeAlertPolls).IsEmpty();
    }

    [Test]
    public async Task RemovingAConnectionTakesItsAlerts()
    {
        var state = Polled(CodeAlertFixtures.Make(1));
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            Connections = [Fixtures.Jenkins]
        });
        await Assert.That(state.CodeAlerts).IsEmpty();
        await Assert.That(state.CodeAlertPolls).IsEmpty();
    }

    /// <summary>
    /// What was found before a failure is still listed, and the footer says why it may be stale. The
    /// next poll that answers clears it, though it found the same.
    /// </summary>
    [Test]
    public async Task AFailedPollKeepsTheAlertsAndSaysWhy()
    {
        var state = MonitorSession.CodeAlertsFailed(Polled(CodeAlertFixtures.Make(1)), "gh", "502 Bad Gateway");
        await Assert.That(Shown(state)).IsEquivalentTo(["1"]);
        await Assert.That(ScreenBuilder.Status(state, Fixtures.Now)).IsEqualTo("GitHub code scanning: 502 Bad Gateway");

        var answered = MonitorSession.ApplyCodeAlerts(state, "gh", [CodeAlertFixtures.Make(1)]);
        await Assert.That(ScreenBuilder.Status(answered, Fixtures.Now)).IsEqualTo("Polled 5s ago");
    }

    [Test]
    public async Task AnExcludedRepositoryHidesItsAlerts()
    {
        var state = Polled(CodeAlertFixtures.Make(1), CodeAlertFixtures.Make(2, repo: "SimonCropp/Polyfill"));
        state = MonitorSession.ExcludeAlertRepo(state, CodeAlertFixtures.Make(1));
        await Assert.That(Shown(state)).IsEquivalentTo(["2"]);
    }
}
