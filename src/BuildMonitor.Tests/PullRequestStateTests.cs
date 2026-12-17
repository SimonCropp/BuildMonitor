/// <summary>
/// How a poll's pull requests land in the state, and which of them are shown in what order.
/// </summary>
public class PullRequestStateTests
{
    const string otherConnection = "jenkins";

    [Test]
    public async Task APollReplacesTheConnectionsPullRequests()
    {
        var state = PullRequestFixtures.Watching();
        state = MonitorSession.ApplyPullRequests(state, "gh", [PullRequestFixtures.Make(1), PullRequestFixtures.Make(2)]);
        state = MonitorSession.ApplyPullRequests(state, "gh", [PullRequestFixtures.Make(2), PullRequestFixtures.Make(3)]);
        await Assert.That(state.PullRequests.Select(_ => _.Number)).IsEquivalentTo(["2", "3"]);
        await Assert.That(state.PullRequestPolls["gh"].Error).IsNull();
    }

    /// <summary>
    /// The same instance back, so the host sees no change and builds no screen for a poll that
    /// found what the last one did.
    /// </summary>
    [Test]
    public async Task APollThatFoundTheSameChangesNothing()
    {
        var state = MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", [PullRequestFixtures.Make(1)]);
        var again = MonitorSession.ApplyPullRequests(state, "gh", [PullRequestFixtures.Make(1)]);
        await Assert.That(ReferenceEquals(again, state)).IsTrue();
    }

    /// <summary>
    /// Two connections to one host both list it, and it is shown once, under the connection that
    /// listed it first.
    /// </summary>
    [Test]
    public async Task APullRequestTwoConnectionsListIsShownOnce()
    {
        var state = PullRequestFixtures.Watching();
        state = MonitorSession.ApplyPullRequests(state, "gh", [PullRequestFixtures.Make(1)]);
        state = MonitorSession.ApplyPullRequests(state, otherConnection, [PullRequestFixtures.Make(1, connectionId: otherConnection), PullRequestFixtures.Make(2, connectionId: otherConnection)]);
        await Assert.That(state.PullRequests.Select(_ => (_.Number, _.ConnectionId))).IsEquivalentTo([("1", "gh"), ("2", otherConnection)]);
    }

    /// <summary>
    /// Off, nothing a poll in flight brings back is kept, and turning it off empties what there
    /// was, so list_pull_requests serves nothing stale once it is turned on again.
    /// </summary>
    [Test]
    public async Task NothingIsKeptWhileTheOptionIsOff()
    {
        var off = Fixtures.WithBuilds();
        await Assert.That(ReferenceEquals(MonitorSession.ApplyPullRequests(off, "gh", [PullRequestFixtures.Make(1)]), off)).IsTrue();

        var watching = MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", [PullRequestFixtures.Make(1)]);
        var turnedOff = MonitorSession.ApplySettings(watching, watching.Settings with
        {
            ShowPullRequests = false
        });
        await Assert.That(turnedOff.PullRequests).IsEmpty();
        await Assert.That(turnedOff.PullRequestPolls).IsEmpty();
    }

    [Test]
    public async Task RemovingAConnectionTakesItsPullRequests()
    {
        var state = PullRequestFixtures.Watching();
        state = MonitorSession.ApplyPullRequests(state, "gh", [PullRequestFixtures.Make(1)]);
        state = MonitorSession.ApplyPullRequests(state, otherConnection, [PullRequestFixtures.Make(2, connectionId: otherConnection)]);
        state = MonitorSession.RemoveConnection(state, "gh");
        await Assert.That(state.PullRequests.Select(_ => _.Number)).IsEquivalentTo(["2"]);
        await Assert.That(state.PullRequestPolls.Keys).IsEquivalentTo([otherConnection]);
    }

    /// <summary>
    /// A failure keeps what the poll before found and says why, until a poll works again.
    /// </summary>
    [Test]
    public async Task AFailedPollKeepsThePullRequestsAndSaysWhy()
    {
        var state = MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", [PullRequestFixtures.Make(1)]);
        state = MonitorSession.PullRequestsFailed(state, "gh", "502 Bad Gateway");
        await Assert.That(state.PullRequests.Select(_ => _.Number)).IsEquivalentTo(["1"]);
        await Assert.That(state.PullRequestPolls["gh"].Error).IsEqualTo("502 Bad Gateway");

        state = MonitorSession.ApplyPullRequests(state, "gh", [PullRequestFixtures.Make(1)]);
        await Assert.That(state.PullRequestPolls["gh"].Error).IsNull();
    }

    /// <summary>
    /// Review requests first, the one waiting longest first. Then the user's own: those waiting on
    /// them, sent back, failing or in conflict, ahead of those waiting on others, and of each, the
    /// most recently touched first.
    /// </summary>
    [Test]
    public async Task ReviewRequestsComeFirstThenThoseWaitingOnTheAuthor()
    {
        var newer = PullRequestFixtures.Make(1) with
        {
            Created = Fixtures.Now - TimeSpan.FromHours(2)
        };
        var older = PullRequestFixtures.Make(2) with
        {
            Created = Fixtures.Now - TimeSpan.FromDays(3)
        };
        var waitingOnOthers = PullRequestFixtures.Make(3, PullRequestRole.Authored) with
        {
            Updated = Fixtures.Now - TimeSpan.FromMinutes(1)
        };
        var sentBack = PullRequestFixtures.Make(4, PullRequestRole.Authored) with
        {
            Review = PullRequestReview.ChangesRequested,
            Updated = Fixtures.Now - TimeSpan.FromDays(2)
        };
        var failing = PullRequestFixtures.Make(5, PullRequestRole.Authored) with
        {
            Checks = PullRequestChecks.Failing,
            Updated = Fixtures.Now - TimeSpan.FromDays(1)
        };
        var state = MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", [waitingOnOthers, newer, sentBack, older, failing]);
        await Assert.That(string.Join(",", PullRequestList.Shown(state).Select(_ => _.Number))).IsEqualTo("2,1,5,4,3");
    }

    /// <summary>
    /// One of the user's own waits only on others while a review it needs is still to come and
    /// nothing is theirs to do first. Approved or needing no review, the author can merge it, and a
    /// draft is theirs to finish, whatever its checks say.
    /// </summary>
    [Test]
    [Arguments("Required", "Passing", false, false, "Waiting")]
    [Arguments("Required", "Pending", false, false, "Waiting")]
    [Arguments("Required", "None", false, false, "Waiting")]
    [Arguments("Required", "Failing", false, false, "Yours")]
    [Arguments("Required", "Passing", false, true, "Yours")]
    [Arguments("Required", "Passing", true, false, "Yours")]
    [Arguments("ChangesRequested", "Passing", false, false, "Yours")]
    [Arguments("Approved", "Passing", false, false, "Yours")]
    [Arguments("None", "Passing", false, false, "Yours")]
    public async Task TheUsersOwnAreSplitByWhatTheyWaitOn(string review, string checks, bool draft, bool conflicts, string expected)
    {
        var pullRequest = PullRequestFixtures.Make(1, PullRequestRole.Authored) with
        {
            Review = Enum.Parse<PullRequestReview>(review),
            Checks = Enum.Parse<PullRequestChecks>(checks),
            Draft = draft,
            Conflicts = conflicts
        };
        await Assert.That(PullRequestList.SectionOf(pullRequest)).IsEqualTo(Enum.Parse<PullRequestSection>(expected));
    }

    /// <summary>
    /// A review request is never waiting on anyone but the user, whatever its own review says.
    /// </summary>
    [Test]
    public async Task AReviewRequestIsAlwaysToReview() =>
        await Assert.That(PullRequestList.SectionOf(PullRequestFixtures.Make(1))).IsEqualTo(PullRequestSection.Review);

    /// <summary>
    /// An exclude hides its repository's pull requests at once, without waiting for a poll.
    /// </summary>
    [Test]
    public async Task AnExcludedRepositoryHidesItsPullRequests()
    {
        var state = MonitorSession.ApplyPullRequests(PullRequestFixtures.Watching(), "gh", [PullRequestFixtures.Make(1), PullRequestFixtures.Make(2, repo: "VerifyTests/DiffEngine")]);
        state = MonitorSession.ApplySettings(state, state.Settings with
        {
            Filters = [new(FilterKind.Exact, FilterTarget.Repo, "VerifyTests/DiffEngine")]
        });
        await Assert.That(PullRequestList.Shown(state).Select(_ => _.Number)).IsEquivalentTo(["1"]);
    }
}
