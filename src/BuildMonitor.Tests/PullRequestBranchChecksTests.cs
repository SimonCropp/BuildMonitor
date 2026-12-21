/// <summary>
/// A pull request's checks count the tray's own builds of its head commit on its branch, so one
/// whose host reports no checks, as an Azure DevOps pull request with no build validation does, is
/// red while its branch's build is.
/// </summary>
public class PullRequestBranchChecksTests
{
    const string head = "0da0b8a08a4963af2b0e278bd690881976b2bcb4";

    const string earlier = "bea316dfd4fb0910830f1b3c19f8078739b5b6d8";

    static Build Run(string run, BuildStatus status, string sha, TimeSpan ago, string pipeline = "ci", string branch = "branch-1") =>
        Fixtures.Build(
            "gh",
            pipeline,
            pipeline,
            "Web",
            branch,
            run,
            status,
            started: Fixtures.Now - ago,
            finished: status is BuildStatus.Queued or BuildStatus.Running ? null : Fixtures.Now - ago + TimeSpan.FromMinutes(2),
            sha: sha);

    static PullRequest Ours(PullRequestChecks checks = PullRequestChecks.None, string? headCommit = head) =>
        PullRequestFixtures.Make(1, PullRequestRole.Authored) with
        {
            Checks = checks,
            HeadCommit = headCommit
        };

    static SessionState State(PullRequest pullRequest, params Build[] builds)
    {
        var state = MonitorSession.ApplyPoll(PullRequestFixtures.Watching(), "gh", [], [.. builds], Fixtures.Now);
        return MonitorSession.ApplyPullRequests(state, "gh", [pullRequest]);
    }

    static PullRequestChecks Shown(SessionState state) =>
        PullRequestList.Shown(state).Single().Checks;

    /// <summary>
    /// A failed build of the head commit on its branch fails a pull request its host says nothing
    /// of, and puts it with those waiting on their author.
    /// </summary>
    [Test]
    public async Task AFailedBuildOfTheHeadCommitFailsIt()
    {
        var state = State(Ours(), Run("5370", BuildStatus.Failed, head, TimeSpan.FromHours(1)));
        await Assert.That(Shown(state)).IsEqualTo(PullRequestChecks.Failing);
        await Assert.That(PullRequestList.SectionOf(PullRequestList.Shown(state).Single())).IsEqualTo(PullRequestSection.Yours);
    }

    /// <summary>
    /// A failure from before the last push says nothing of the commit the pull request is at.
    /// </summary>
    [Test]
    public async Task AFailureOfAnEarlierCommitIsLeftOut()
    {
        var state = State(Ours(), Run("5369", BuildStatus.Failed, earlier, TimeSpan.FromHours(2)));
        await Assert.That(Shown(state)).IsEqualTo(PullRequestChecks.None);
    }

    /// <summary>
    /// The head commit built on another branch is not this pull request's branch building.
    /// </summary>
    [Test]
    public async Task ABuildOfAnotherBranchIsLeftOut()
    {
        var state = State(Ours(), Run("5370", BuildStatus.Failed, head, TimeSpan.FromHours(1), branch: "main"));
        await Assert.That(Shown(state)).IsEqualTo(PullRequestChecks.None);
    }

    /// <summary>
    /// A pipeline counts by its newest run of the commit, so a failure run again and passed is a pass.
    /// </summary>
    [Test]
    public async Task AFailureRunAgainAndPassedPasses()
    {
        var state = State(
            Ours(),
            Run("5370", BuildStatus.Failed, head, TimeSpan.FromHours(2)),
            Run("5371", BuildStatus.Succeeded, head, TimeSpan.FromHours(1)));
        await Assert.That(Shown(state)).IsEqualTo(PullRequestChecks.Passing);
    }

    /// <summary>
    /// One pipeline still running the commit while another passed it is still running, as a rollup
    /// of several checks reads.
    /// </summary>
    [Test]
    public async Task OneStillRunningIsPending()
    {
        var state = State(
            Ours(),
            Run("10", BuildStatus.Succeeded, head, TimeSpan.FromHours(1)),
            Run("20", BuildStatus.Running, head, TimeSpan.FromMinutes(5), pipeline: "e2e"));
        await Assert.That(Shown(state)).IsEqualTo(PullRequestChecks.Pending);
    }

    /// <summary>
    /// The host's word and the builds' together: either failing fails it.
    /// </summary>
    [Test]
    [Arguments("Passing", BuildStatus.Failed, "Failing")]
    [Arguments("Failing", BuildStatus.Succeeded, "Failing")]
    [Arguments("Passing", BuildStatus.Running, "Pending")]
    [Arguments("Pending", BuildStatus.Succeeded, "Pending")]
    [Arguments("None", BuildStatus.Succeeded, "Passing")]
    [Arguments("None", BuildStatus.Cancelled, "None")]
    public async Task CombinesWithTheHostsChecks(string host, BuildStatus built, string expected) =>
        await Assert.That(BranchChecks.Combine(Enum.Parse<PullRequestChecks>(host), [built])).IsEqualTo(Enum.Parse<PullRequestChecks>(expected));

    /// <summary>
    /// A pull request whose provider names no head commit, as GitHub's, keeps its host's checks:
    /// GitHub's rollup counts every build of the commit already.
    /// </summary>
    [Test]
    public async Task NoHeadCommitKeepsTheHostsChecks()
    {
        var state = State(Ours(PullRequestChecks.Passing, headCommit: null), Run("5370", BuildStatus.Failed, head, TimeSpan.FromHours(1)));
        await Assert.That(Shown(state)).IsEqualTo(PullRequestChecks.Passing);
    }

    /// <summary>
    /// The rows follow a poll of builds alone: the pull requests are the same, and the failure run
    /// again and passed takes the pull request back to waiting on its review.
    /// </summary>
    [Test]
    public async Task TheRowsFollowABuildPoll()
    {
        var state = State(Ours(), Run("5370", BuildStatus.Failed, head, TimeSpan.FromHours(1)));
        await Assert.That(PullRequestProjection.Rows(state).Single(_ => _.PullRequest is not null).Section).IsEqualTo(PullRequestSection.Yours);
        var polled = MonitorSession.ApplyPoll(
            state,
            "gh",
            [],
            [
                Run("5370", BuildStatus.Failed, head, TimeSpan.FromHours(1)),
                Run("5371", BuildStatus.Succeeded, head, TimeSpan.FromMinutes(30))
            ],
            Fixtures.Now);
        await Assert.That(polled.PullRequests == state.PullRequests).IsTrue();
        // Waiting starts closed, so the pull request is its header's count rather than a row.
        var rows = PullRequestProjection.Rows(polled);
        await Assert.That(rows.Single().Section).IsEqualTo(PullRequestSection.Waiting);
        await Assert.That(rows.Single().Count).IsEqualTo(1);
    }
}
