/// <summary>
/// The clone chip, its menu item and its click all go through <see cref="GitHubDesktop.CloneLink(SessionState, Build)"/>,
/// so these pin each half of that rule and then that every surface agrees with it.
/// </summary>
public class GitHubDesktopTests
{
    const string verifyLink = "x-github-client://openRepo/https://github.com/VerifyTests/Verify";

    static int FailedRow(SessionState state) =>
        Fixtures.RowOf(state, _ => _.Build?.Key == "gh/Verify/test.yml/feature/inline");

    static int RunningRow(SessionState state) =>
        Fixtures.RowOf(state, _ => _.Build?.Key == "gh/DiffEngine/test.yml/main");

    static Build BuildAt(SessionState state, int row) =>
        MonitorSession.SelectedBuild(MonitorSession.SelectRow(state, row))!;

    static IEnumerable<ChipKind> ChipsAt(SessionState state, int row) =>
        ScreenBuilder.Build(state, Fixtures.Now).Builds!.Rows[row].Chips.Select(_ => _.Kind);

    static SessionState Apply(SessionState state, MonitorInput input, RecordingActions actions) =>
        InputApplier.Apply(state, input, actions.Actions, new FakeWindow());

    [Test]
    public async Task AGitHubRepositoryWithNoCheckoutIsOfferedAClone()
    {
        var state = Fixtures.WithGitHubDesktop();
        await Assert.That(GitHubDesktop.CloneLink(state, BuildAt(state, FailedRow(state)))).IsEqualTo(verifyLink);
    }

    [Test]
    public async Task NoCloneWithoutGitHubDesktop()
    {
        var state = Fixtures.WithLocalRepos();
        await Assert.That(GitHubDesktop.CloneLink(state, BuildAt(state, FailedRow(state)))).IsNull();
        await Assert.That(ChipsAt(state, FailedRow(state))).DoesNotContain(ChipKind.Clone);
    }

    /// <summary>
    /// The index is empty before the first scan lands and while no code directory is set, the same
    /// as a scan that found nothing. Taken as one, every GitHub row offered a clone, the
    /// repositories already checked out included.
    /// </summary>
    [Test]
    public async Task NoCloneBeforeACodeDirectoryHasBeenScanned()
    {
        var state = MonitorSession.FoundGitHubDesktop(Fixtures.WithBuilds(), true);
        await Assert.That(GitHubDesktop.CloneLink(state, BuildAt(state, FailedRow(state)))).IsNull();
        await Assert.That(ChipsAt(state, FailedRow(state))).DoesNotContain(ChipKind.Clone);
    }

    /// <summary>
    /// A rescan with the code directory cleared, which is what the options page saves.
    /// </summary>
    [Test]
    public async Task NoCloneOnceTheCodeDirectoryIsCleared()
    {
        var state = MonitorSession.ApplyLocalRepos(Fixtures.WithGitHubDesktop(), ImmutableDictionary<string, string>.Empty, null);
        await Assert.That(GitHubDesktop.CloneLink(state, BuildAt(state, FailedRow(state)))).IsNull();
    }

    [Test]
    public async Task ACheckedOutRepositoryOffersItsFolderRatherThanAClone()
    {
        var state = Fixtures.WithGitHubDesktop();
        var row = RunningRow(state);
        await Assert.That(GitHubDesktop.CloneLink(state, BuildAt(state, row))).IsNull();
        await Assert.That(ChipsAt(state, row)).Contains(ChipKind.OpenDirectory);
        await Assert.That(ChipsAt(state, row)).DoesNotContain(ChipKind.Clone);
    }

    [Test]
    [Arguments("https://gitlab.com/VerifyTests/Verify")]
    [Arguments("https://bitbucket.org/VerifyTests/Verify")]
    [Arguments("https://example.com/github/Verify")]
    [Arguments(null)]
    public async Task ARepositoryNotOnGitHubIsNotOffered(string? url)
    {
        var state = Fixtures.WithGitHubDesktop();
        var build = BuildAt(state, FailedRow(state)) with
        {
            RepoUrl = url
        };
        await Assert.That(GitHubDesktop.CloneLink(state, build)).IsNull();
    }

    /// <summary>
    /// An enterprise server carries the GitHub mark, so it is offered too: Desktop clones from one
    /// as readily as from github.com. A trailing slash is dropped, since Desktop adds the .git to
    /// whatever it is handed.
    /// </summary>
    [Test]
    [Arguments("https://github.example.com/team/app", "x-github-client://openRepo/https://github.example.com/team/app")]
    [Arguments("https://github.com/VerifyTests/Verify/", verifyLink)]
    public async Task TheLinkCarriesTheRepositoryPage(string url, string expected)
    {
        var state = Fixtures.WithGitHubDesktop();
        var build = BuildAt(state, FailedRow(state)) with
        {
            RepoUrl = url
        };
        await Assert.That(GitHubDesktop.CloneLink(state, build)).IsEqualTo(expected);
    }

    [Test]
    public async Task ClickingTheCloneChipHandsTheRepositoryToGitHubDesktop()
    {
        var actions = new RecordingActions();
        var builds = Fixtures.WithGitHubDesktop();
        var row = FailedRow(builds);
        await Assert.That(ChipsAt(builds, row)).Contains(ChipKind.Clone);

        var state = Apply(builds, new(ClickedChipRow: row, ClickedChip: ChipKind.Clone), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"OpenUrl {verifyLink}"]);
        await Assert.That(state.Status).IsEqualTo("Opened GitHub Desktop to clone VerifyTests/Verify");
    }

    /// <summary>
    /// A stale frame can still report a clone on a row whose checkout has been found since, and
    /// the applier asks the rule again rather than trusting the chip.
    /// </summary>
    [Test]
    public async Task AStaleCloneClickOnACheckedOutRowDoesNothing()
    {
        var actions = new RecordingActions();
        var builds = Fixtures.WithGitHubDesktop();
        var state = Apply(builds, new(ClickedChipRow: RunningRow(builds), ClickedChip: ChipKind.Clone), actions);
        await Assert.That(actions.Calls).IsEmpty();
        await Assert.That(state.Status).IsEqualTo(builds.Status);
    }

    [Test]
    public async Task TheMenuOffersTheCloneTheRowDoes()
    {
        var actions = new RecordingActions();
        var builds = Fixtures.WithGitHubDesktop();
        var menu = Apply(builds, new(RightClickedRow: FailedRow(builds)), actions);
        var index = menu.Menu!.Items.ToList().FindIndex(_ => _.Command == CommandKind.CloneRepo);
        await Assert.That(menu.Menu.Items[index].Label).IsEqualTo("Clone in GitHub Desktop");

        Apply(menu, new(ClickedMenuItem: index), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"OpenUrl {verifyLink}"]);
    }

    [Test]
    public async Task TheMenuOfACheckedOutRowHasNoClone()
    {
        var builds = Fixtures.WithGitHubDesktop();
        var menu = Apply(builds, new(RightClickedRow: RunningRow(builds)), new());
        await Assert.That(menu.Menu!.Items.Select(_ => _.Command)).DoesNotContain(CommandKind.CloneRepo);
    }

    /// <summary>
    /// The drop down holds the chips a narrow row has no room for, from the same list, so the clone
    /// is in it too.
    /// </summary>
    [Test]
    public async Task TheDropDownOffersTheClone()
    {
        var builds = Fixtures.WithGitHubDesktop();
        var menu = MonitorSession.OpenOverflow(builds, FailedRow(builds), ChipKind.Clone).Menu!;
        await Assert.That(menu.Items.Select(_ => _.Label)).IsEquivalentTo(["Clone"]);
        await Assert.That(menu.Items.Select(_ => _.Command)).IsEquivalentTo([CommandKind.CloneRepo]);
    }

    const string forkLink = "x-github-client://openRepo/https://github.com/jdoe/Verify";

    static PullRequest PullRequestOf(SessionState state, string number) =>
        state.PullRequests.Single(_ => _.Number == number);

    /// <summary>
    /// A pull request from a fork is offered a clone of the fork, where its branch is pushed: a
    /// clone of the repository it merges into has nothing of the branch to check out and nowhere to
    /// push a fix to. The chip, the click and what the status says all name the fork.
    /// </summary>
    [Test]
    public async Task APullRequestFromAForkIsOfferedACloneOfTheFork()
    {
        var actions = new RecordingActions();
        var state = PullRequestFixtures.OnPullRequests(Fixtures.WithGitHubDesktop());
        var chip = PullRequestChips.Of(state, PullRequestOf(state, "1412")).Single();
        await Assert.That(chip.Kind).IsEqualTo(ChipKind.Clone);
        await Assert.That(chip.Tooltip.ReplaceLineEndings(" ")).IsEqualTo("Clone in GitHub Desktop: https://github.com/jdoe/Verify");

        state = Apply(state, new(ClickedChipRow: PullRequestFixtures.RowOf(state, "1412"), ClickedChip: ChipKind.Clone), actions);
        await Assert.That(actions.Calls).IsEquivalentTo([$"OpenUrl {forkLink}"]);
        await Assert.That(state.Status).IsEqualTo("Opened GitHub Desktop to clone jdoe/Verify");
    }

    [Test]
    public async Task APullRequestFromABranchOfItsRepositoryIsOfferedACloneOfTheRepository()
    {
        var state = PullRequestFixtures.OnPullRequests(Fixtures.WithGitHubDesktop());
        await Assert.That(GitHubDesktop.CloneLink(state, PullRequestOf(state, "1409"))).IsEqualTo(verifyLink);
    }

    /// <summary>
    /// A fork is on its repository's host, so one on an enterprise server is cloned from there.
    /// </summary>
    [Test]
    public async Task AForkOnAnEnterpriseServerIsClonedFromThatServer()
    {
        var pullRequest = PullRequestFixtures.Make(1) with
        {
            RepoName = "team/app",
            RepoUrl = "https://github.example.com/team/app",
            HeadRepository = "someone/app"
        };
        await Assert.That(GitHubDesktop.CloneUrl(pullRequest)).IsEqualTo("https://github.example.com/someone/app");
        await Assert.That(GitHubDesktop.CloneName(pullRequest)).IsEqualTo("someone/app");
    }

    /// <summary>
    /// A checkout of the fork is the pull request's checkout, ahead of one of the repository it
    /// merges into: the fork is where its branch is.
    /// </summary>
    [Test]
    public async Task ACheckoutOfTheForkOffersItsFolderRatherThanAClone()
    {
        var state = MonitorSession.ApplyLocalRepos(
            PullRequestFixtures.OnPullRequests(Fixtures.WithGitHubDesktop()),
            LocalRepos.Index(
            [
                new("/code/Verify", "Verify", "VerifyTests/Verify"),
                new("/code/forks/Verify", "Verify", "jdoe/Verify")
            ]),
            "/code");
        var pullRequest = PullRequestOf(state, "1412");
        await Assert.That(PullRequestChips.Directory(state, pullRequest)).IsEqualTo("/code/forks/Verify");
        await Assert.That(GitHubDesktop.CloneLink(state, pullRequest)).IsNull();
        await Assert.That(PullRequestChips.Of(state, pullRequest).Select(_ => _.Kind)).IsEquivalentTo([ChipKind.Triage, ChipKind.OpenDirectory]);
    }

    /// <summary>
    /// With only the repository it merges into checked out, that checkout is opened rather than a
    /// second one cloned, as it was before forks were cloned: a fork's branch can be fetched into it.
    /// </summary>
    [Test]
    public async Task ACheckoutOfTheRepositoryItMergesIntoOffersItsFolderRatherThanAClone()
    {
        var state = MonitorSession.ApplyLocalRepos(
            PullRequestFixtures.OnPullRequests(Fixtures.WithGitHubDesktop()),
            LocalRepos.Index([new("/code/Verify", "Verify", "VerifyTests/Verify")]),
            "/code");
        var pullRequest = PullRequestOf(state, "1412");
        await Assert.That(PullRequestChips.Directory(state, pullRequest)).IsEqualTo("/code/Verify");
        await Assert.That(GitHubDesktop.CloneLink(state, pullRequest)).IsNull();
    }

    [Test]
    public async Task FindingItAgainIsTheSameState()
    {
        var state = Fixtures.WithGitHubDesktop();
        await Assert.That(MonitorSession.FoundGitHubDesktop(state, true)).IsSameReferenceAs(state);
        await Assert.That(MonitorSession.FoundGitHubDesktop(state, false).GitHubDesktop).IsFalse();
    }

    /// <summary>
    /// Asked while the app that opens the links was being updated, its program is missing and the
    /// answer is no. Taken as final, no row offered a clone until the tray was restarted.
    /// </summary>
    [Test]
    public async Task OneNotFoundAtFirstIsAskedForAgain()
    {
        var host = new SessionHost(Fixtures.WithLocalRepos());
        var asked = 0;
        await GitHubDesktop.Find(host, () => ++asked == 2, [TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero]);
        await Assert.That(asked).IsEqualTo(2);
        await Assert.That(ChipsAt(host.State, FailedRow(host.State))).Contains(ChipKind.Clone);
    }

    [Test]
    public async Task OneFoundAtOnceIsNotAskedForAgain()
    {
        var host = new SessionHost(Fixtures.WithLocalRepos());
        var asked = 0;
        await GitHubDesktop.Find(host, () => ++asked == 1, [TimeSpan.Zero]);
        await Assert.That(asked).IsEqualTo(1);
        await Assert.That(host.State.GitHubDesktop).IsTrue();
    }

    /// <summary>
    /// A machine without it is asked a few times and then left alone, and one it was removed from
    /// stops offering the clone.
    /// </summary>
    [Test]
    public async Task OneNeverFoundIsGivenUpOn()
    {
        var host = new SessionHost(Fixtures.WithGitHubDesktop());
        var asked = 0;
        await GitHubDesktop.Find(
            host,
            () =>
            {
                asked++;
                return false;
            },
            [TimeSpan.Zero, TimeSpan.Zero]);
        await Assert.That(asked).IsEqualTo(3);
        await Assert.That(ChipsAt(host.State, FailedRow(host.State))).DoesNotContain(ChipKind.Clone);
    }

    /// <summary>
    /// Looked for again on the way in, as the AI apps are, so one installed since the tray started
    /// is offered without a restart.
    /// </summary>
    [Test]
    public async Task OpeningTheOptionsLooksForIt()
    {
        var actions = new RecordingActions();
        Apply(Fixtures.WithBuilds(), new(Key: CommandKind.OpenOptions), actions);
        await Assert.That(actions.Calls).Contains("FindGitHubDesktop");
    }
}
