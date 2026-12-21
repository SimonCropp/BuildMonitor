/// <summary>
/// A pull request put off from its row's menu for a few days: its row, its count on the tray and
/// its place in what an assistant is told is waiting all wait until then.
/// </summary>
public class PullRequestDeferTests
{
    const string url = "https://github.com/VerifyTests/Verify/pull/1412";

    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    static int ButtonIndex(SessionState state, CommandKind command) =>
        ScreenBuilder.Buttons(state).ToList().FindIndex(_ => _.Command == command);

    static bool Shown(SessionState state) =>
        PullRequestProjection.Rows(state).Any(_ => _.PullRequest?.Url == url);

    static PullRequest Review(SessionState state) =>
        state.PullRequests.Single(_ => _.Url == url);

    /// <summary>
    /// The review request, deferred from its menu as a user would.
    /// </summary>
    static SessionState Deferred(RecordingActions actions, string label = "Defer 3 days")
    {
        var pullRequests = PullRequestFixtures.OnPullRequests();
        var state = Apply(pullRequests, new(RightClickedRow: PullRequestFixtures.RowOf(pullRequests, "1412")), actions);
        var item = state.Menu!.Items.ToList().FindIndex(_ => _.Label == label);
        return Apply(state, new(ClickedMenuItem: item), actions);
    }

    [Test]
    public async Task APullRequestOffersEachSpan()
    {
        var pullRequests = PullRequestFixtures.OnPullRequests();
        var state = MonitorSession.OpenPullRequestMenu(pullRequests, PullRequestFixtures.RowOf(pullRequests, "640"));
        await Assert.That(state.Menu!.Items.Where(_ => _.Command == CommandKind.Defer).Select(_ => _.Label))
            .IsEquivalentTo(["Defer 1 day", "Defer 3 days", "Defer 7 days"]);
    }

    /// <summary>
    /// A section's header stands for every pull request under it, so it puts them all off together,
    /// as several picked out are.
    /// </summary>
    [Test]
    public async Task AHeaderDefersEveryOneUnderIt()
    {
        var actions = new RecordingActions();
        var pullRequests = PullRequestFixtures.OnPullRequests();
        var header = PullRequestProjection.Rows(pullRequests)[0];
        var state = Apply(pullRequests, new(RightClickedRow: 0), actions);
        var item = state.Menu!.Items.ToList().FindIndex(_ => _.Label == $"Defer {header.Count} pull requests for 3 days");
        state = Apply(state, new(ClickedMenuItem: item), actions);
        await Assert.That(state.Status).IsEqualTo($"Deferred the {header.Count} pull requests for 3 days");
        await Assert.That(actions.SavedSettings!.Deferrals.Select(_ => _.Key))
            .IsEquivalentTo(header.Members.Select(_ => _.Url));
    }

    [Test]
    public async Task DeferringHidesTheRowAndSaves()
    {
        var actions = new RecordingActions();
        var state = Deferred(actions);
        await Assert.That(Shown(state)).IsFalse();
        await Assert.That(state.Status).IsEqualTo("Deferred the VerifyTests/Verify pull request #1412 for 3 days");
        await Assert.That(actions.Calls).IsEquivalentTo(["SaveSettings"]);
        var deferral = actions.SavedSettings!.Deferrals.Single();
        await Assert.That(deferral.Key).IsEqualTo(url);
        await Assert.That(deferral.Until - DateTimeOffset.UtcNow).IsGreaterThan(TimeSpan.FromDays(3) - TimeSpan.FromMinutes(1));
    }

    [Test]
    public async Task UndoTakesItBack()
    {
        var actions = new RecordingActions();
        var state = Deferred(actions);
        state = Apply(state, new(ClickedButton: ButtonIndex(state, CommandKind.UndoExclude)), actions);
        await Assert.That(state.Settings.Deferrals).IsEmpty();
        await Assert.That(Shown(state)).IsTrue();
        await Assert.That(state.Status).IsEqualTo("Showing the VerifyTests/Verify pull request #1412 again");
    }

    /// <summary>
    /// The review's count on the tray goes with it: a deferral that left the hover asking for it
    /// would put off nothing.
    /// </summary>
    [Test]
    public async Task TheTrayNoLongerCountsIt()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 1, Fixtures.Now);
        await Assert.That(ScreenBuilder.Tray(state).Tooltip).EndsWith(", 1 review requested");
    }

    [Test]
    public async Task AnAssistantIsNotToldOfIt()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 1, Fixtures.Now);
        await Assert.That(Snapshot.PullRequests(state).PullRequests.Any(_ => _.Url == url)).IsFalse();
    }

    /// <summary>
    /// The pull request as the next poll brings it back, with <paramref name="change"/> made.
    /// </summary>
    static ImmutableArray<PullRequest> Polled(SessionState state, Func<PullRequest, PullRequest> change)
    {
        var canonical = PullRequestFixtures.Canonical();
        var index = canonical.IndexOf(Review(state));
        return canonical.SetItem(index, change(canonical[index]));
    }

    [Test]
    public async Task ItRemembersWhatWasLastDone()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 1, Fixtures.Now);
        await Assert.That(state.Settings.Deferrals.Single().Activity).IsEqualTo(Review(pullRequests).Modified);
    }

    /// <summary>
    /// A push, a comment or a review since is news, not what was put off, so it ends the deferral
    /// with the poll that finds it.
    /// </summary>
    [Test]
    public async Task ActivityEndsIt()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 7, Fixtures.Now);
        state = MonitorSession.ApplyPullRequests(state, "gh", Polled(state, _ => _ with
        {
            Modified = Fixtures.Now
        }));
        await Assert.That(Shown(state)).IsTrue();
        await Assert.That(state.Settings.Deferrals).IsEmpty();
    }

    /// <summary>
    /// A label, an assignee or a review request moves only when it was updated, which is no push,
    /// comment or review, so the deferral stands.
    /// </summary>
    [Test]
    public async Task AnUpdateAloneKeepsIt()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 7, Fixtures.Now);
        state = MonitorSession.ApplyPullRequests(state, "gh", Polled(state, _ => _ with
        {
            Updated = Fixtures.Now
        }));
        await Assert.That(Shown(state)).IsFalse();
        await Assert.That(state.Settings.Deferrals).IsNotEmpty();
    }

    /// <summary>
    /// A poll that ends nothing leaves the settings the same instance, which every projection is
    /// cached against.
    /// </summary>
    [Test]
    public async Task APollThatEndsNothingKeepsTheSettings()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 7, Fixtures.Now);
        var polled = MonitorSession.ApplyPullRequests(state, "gh", Polled(state, _ => _ with
        {
            Title = "Renamed"
        }));
        await Assert.That(ReferenceEquals(polled.Settings, state.Settings)).IsTrue();
    }

    /// <summary>
    /// A poll of the builds ends it too where the state already holds activity since, so it is
    /// lifted, logged and saved whichever poll comes next.
    /// </summary>
    [Test]
    public async Task ABuildPollEndsItAfterActivity()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var deferred = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 7, Fixtures.Now);
        var moved = deferred with
        {
            PullRequests = Polled(deferred, _ => _ with
            {
                Modified = Fixtures.Now
            })
        };
        var state = MonitorSession.ApplyPoll(moved, Fixtures.GitHub.Id, [], Fixtures.GitHubBuilds(), Fixtures.Now);
        await Assert.That(state.Settings.Deferrals).IsEmpty();
    }

    [Test]
    public async Task TheLogSaysItMoved()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var deferral = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 7, Fixtures.Now).Settings.Deferrals.Single();
        var moved = Polled(pullRequests, _ => _ with
        {
            Modified = Fixtures.Now
        });
        var reason = DeferralLog.Reason(deferral, [], [], moved, Fixtures.Now);
        await Assert.That(reason).StartsWith("it was pushed to, commented on or reviewed at ");
    }

    /// <summary>
    /// A poll of the builds has no build to end it with, as no build has a pull request's key.
    /// </summary>
    [Test]
    public async Task ABuildPollKeepsIt()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 7, Fixtures.Now);
        var polled = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], Fixtures.GitHubBuilds(), Fixtures.Now);
        await Assert.That(ReferenceEquals(polled.Settings, state.Settings)).IsTrue();
    }

    [Test]
    public async Task ItEndsWhenDue()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 1, Fixtures.Now);
        state = MonitorSession.ApplyPoll(state, Fixtures.GitHub.Id, [], Fixtures.GitHubBuilds(), Fixtures.Now + TimeSpan.FromDays(1));
        await Assert.That(state.Settings.Deferrals).IsEmpty();
        await Assert.That(Shown(state)).IsTrue();
    }

    [Test]
    public async Task DeferringAgainReplacesTheFirst()
    {
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 7, Fixtures.Now);
        state = MonitorSession.DeferPullRequest(state, Review(pullRequests), 1, Fixtures.Now);
        await Assert.That(state.Settings.Deferrals.Single().Until).IsEqualTo(Fixtures.Now.AddDays(1));
    }

    [Test]
    public async Task TheFiltersPageEndsIt()
    {
        var actions = new RecordingActions();
        var pullRequests = PullRequestFixtures.WithPullRequests();
        var state = MonitorSession.OpenFilters(MonitorSession.DeferPullRequest(pullRequests, Review(pullRequests), 3, Fixtures.Now));
        state = Apply(state, new(ClickedField: FormFields.Deferral(0)), actions);
        state = Apply(state, new(Key: CommandKind.Save), actions);
        await Assert.That(state.Settings.Deferrals).IsEmpty();
        await Assert.That(Shown(state)).IsTrue();
        await Assert.That(actions.SavedSettings!.Deferrals).IsEmpty();
    }
}
