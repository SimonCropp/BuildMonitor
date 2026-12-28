/// <summary>
/// list_code_scanning_alerts against an in-process tray.
/// </summary>
public class CodeAlertToolTests
{
    static MonitorTools Create(SessionState state, Func<Message, Response?>? answer = null)
    {
        var host = new SessionHost(state);
        var poller = new Poller(host, new MemorySecretStore(), new(), new FakeHttpHandler());
        var handler = new MessageHandler(
            host,
            poller,
            _ =>
            {
            },
            _ =>
            {
            },
            new(),
            () => Fixtures.Now);
        return new(new InProcessClient(handler, answer));
    }

    static SessionState WithAlerts(params CodeAlert[] alerts) =>
        MonitorSession.ApplyCodeAlerts(Fixtures.WithLocalRepos(), "gh", alerts);

    static SessionState WithCanonical() =>
        WithAlerts([.. CodeAlertFixtures.Canonical()]);

    static IEnumerable<string> Numbers(CodeAlertListDto list) =>
        list.Alerts.Select(_ => _.Number);

    [Test]
    public async Task ListsThemMostSevereFirst()
    {
        var list = await Create(WithCanonical()).ListCodeAlerts(null, null, Cancel.None);
        await Verify(list);
    }

    [Test]
    [Arguments("polyfill", "12")]
    [Arguments("sql-injection", "7")]
    [Arguments("useless assignment", "9")]
    [Arguments(" on-tag-do-release.yml ", "3")]
    [Arguments("nothing has this", "")]
    public async Task AFilterNarrowsThem(string filter, string expected)
    {
        var list = await Create(WithCanonical()).ListCodeAlerts(filter, null, Cancel.None);
        await Assert.That(string.Join(' ', Numbers(list))).IsEqualTo(expected);
    }

    [Test]
    [Arguments("high", "7")]
    [Arguments("Medium", "7 3")]
    [Arguments("warning", "7 3 9")]
    [Arguments("", "7 3 9 12")]
    public async Task ASeverityIsTheLeastListed(string severity, string expected)
    {
        var list = await Create(WithCanonical()).ListCodeAlerts(null, severity, Cancel.None);
        await Assert.That(string.Join(' ', Numbers(list))).IsEqualTo(expected);
    }

    /// <summary>
    /// A number parses as an enum, so it would be taken for a severity nobody named.
    /// </summary>
    [Test]
    [Arguments("severe")]
    [Arguments("3")]
    public async Task AnUnknownSeverityIsRefusedByName(string severity)
    {
        var tools = Create(WithCanonical());
        var exception = await Assert.That(async () => await tools.ListCodeAlerts(null, severity, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("pass critical, high");
    }

    /// <summary>
    /// Those left out are the least severe, and are counted, so the list is not read as all there
    /// is.
    /// </summary>
    [Test]
    public async Task PastTheLimitTheRestAreCounted()
    {
        var warnings = Enumerable.Range(1, MonitorTools.CodeAlertLimit).Select(_ => CodeAlertFixtures.Make(_, AlertSeverity.Warning));
        var tools = Create(WithAlerts([.. warnings, CodeAlertFixtures.Make(500, AlertSeverity.Note), CodeAlertFixtures.Make(501, AlertSeverity.Critical)]));

        var list = await tools.ListCodeAlerts(null, null, Cancel.None);
        await Assert.That(list.Alerts.Count).IsEqualTo(MonitorTools.CodeAlertLimit);
        await Assert.That(list.LeftOut).IsEqualTo(2);
        await Assert.That(list.Alerts[0].Number).IsEqualTo("501");
        await Assert.That(Numbers(list)).DoesNotContain("500");

        var narrowed = await tools.ListCodeAlerts(null, "error", Cancel.None);
        await Assert.That(narrowed.LeftOut).IsNull();
    }

    /// <summary>
    /// Off, the list says so rather than reading as nothing found.
    /// </summary>
    [Test]
    public async Task NotWatchingSaysSo()
    {
        var state = Fixtures.WithBuilds();
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            ShowCodeAlerts = false
        });
        var list = await Create(state).ListCodeAlerts(null, null, Cancel.None);
        await Assert.That(list.Watching).IsFalse();
        await Assert.That(list.Alerts).IsEmpty();
        await Assert.That(list.Problems).IsNull();
    }

    /// <summary>
    /// A connection that has not answered yet, and one whose last poll failed, are named, so an
    /// empty list is not read as clean code. A connection whose service has no alerts is not.
    /// </summary>
    [Test]
    public async Task AConnectionThatCouldNotSayIsNamed()
    {
        var notPolled = await Create(Fixtures.WithBuilds()).ListCodeAlerts(null, null, Cancel.None);
        await Assert.That(notPolled.Problems!).IsEquivalentTo(["GitHub: not polled yet"]);

        var failed = MonitorSession.CodeAlertsFailed(WithCanonical(), "gh", "502 Bad Gateway");
        var list = await Create(failed).ListCodeAlerts(null, null, Cancel.None);
        await Assert.That(list.Problems!).IsEquivalentTo(["GitHub: 502 Bad Gateway"]);
        await Assert.That(list.Alerts.Count).IsEqualTo(4);
    }

    /// <summary>
    /// A tray older than the verb is told apart from a refusal, since only restarting it helps.
    /// </summary>
    [Test]
    public async Task AnOlderTraySaysToRestart()
    {
        var tools = Create(WithCanonical(), _ => _.Verb == Verb.CodeAlerts ? Response.Error(LocalServer.Unreadable) : null);
        var exception = await Assert.That(async () => await tools.ListCodeAlerts(null, null, Cancel.None)).Throws<InvalidOperationException>();
        await Assert.That(exception!.Message).Contains("older than this server");
    }
}
