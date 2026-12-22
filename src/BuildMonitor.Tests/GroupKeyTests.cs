public class GroupKeyTests
{
    [Test]
    [Arguments("Verify")]
    [Arguments("VERIFY")]
    [Arguments("verify")]
    [Arguments("ÄÖÜ.Net")]
    [Arguments("İstanbul")]
    [Arguments("")]
    public async Task TheIdLowerCasesTheProject(string project) =>
        await Assert.That(new GroupKey(project).Id).IsEqualTo(project.ToLowerInvariant());

    [Test]
    public async Task TheIdIgnoresSpaces() =>
        await Assert.That(new GroupKey("Order Entry Service").Id).IsEqualTo(new GroupKey("OrderEntryService").Id);

    [Test]
    [Arguments(new[] { "OrderEntryService", "Order Entry Service" }, "Order Entry Service")]
    [Arguments(new[] { "Order Entry Service", "OrderEntryService" }, "Order Entry Service")]
    // Equally long, so the first alphabetically, whichever came first.
    [Arguments(new[] { "OrderEntry Service", "Order EntryService" }, "Order EntryService")]
    [Arguments(new[] { "Order EntryService", "OrderEntry Service" }, "Order EntryService")]
    public async Task AGroupIsNamedByItsLongestThenFirstKey(string[] projects, string expected) =>
        await Assert.That(GroupKey.Name(projects.Select(_ => new GroupKey(_))).Project).IsEqualTo(expected);

    /// <summary>
    /// Named from the builds as it is from the key of each, whichever order they come in and however
    /// many of one repository follow each other.
    /// </summary>
    [Test]
    [Arguments(new[] { "owner/OrderEntryService", "owner/OrderEntryService", "other/Order Entry Service" }, false)]
    [Arguments(new[] { "other/Order Entry Service", "owner/OrderEntryService", "owner/OrderEntryService" }, false)]
    [Arguments(new[] { "owner/OrderEntry Service", "owner/Order EntryService" }, false)]
    [Arguments(new[] { "owner/Order EntryService", "owner/OrderEntry Service" }, false)]
    [Arguments(new[] { "VerifyTests/Verify", "VerifyTests/Verify.Http", "Verify Tests/DiffEngine" }, true)]
    [Arguments(new[] { "TheProjectApi", "owner/The Project UI", "TheProjectApi" }, false)]
    public async Task AGroupIsNamedFromItsBuildsAsFromTheirKeys(string[] repositories, bool byOrg)
    {
        ImmutableArray<string> prefixes = ["TheProject"];
        ImmutableArray<Build> members = [..repositories.Select(_ => Build(_, BuildStatus.Succeeded))];
        var expected = GroupKey.Name(members.Select(_ => GroupKey.Of(_, prefixes, byOrg)!));
        await Assert.That(GroupKey.Name(members, prefixes, byOrg)).IsEqualTo(expected);
    }

    [Test]
    public async Task AProjectTooLongForTheStackIsLowerCasedToo()
    {
        var project = new string('A', 300);
        await Assert.That(new GroupKey(project).Id).IsEqualTo(new('a', 300));
    }

    [Test]
    [Arguments("VerifyTests/Verify", BuildStatus.Succeeded, "verify")]
    [Arguments("Verify", BuildStatus.Succeeded, "verify")]
    [Arguments("owner/", BuildStatus.Succeeded, "")]
    // Only passes group: a failure keeps the row of its own that says which pipeline broke.
    [Arguments("VerifyTests/Verify", BuildStatus.Failed, null)]
    [Arguments("VerifyTests/Verify", BuildStatus.Running, null)]
    [Arguments("VerifyTests/Verify", BuildStatus.Queued, null)]
    [Arguments("VerifyTests/Verify", BuildStatus.Cancelled, null)]
    [Arguments("VerifyTests/Verify", BuildStatus.Unknown, null)]
    public async Task ABuildsIdIsItsKeysId(string repo, BuildStatus status, string? expected)
    {
        var build = Build(repo, status);
        await Assert.That(GroupKey.IdOf(build, [])).IsEqualTo(expected);
        await Assert.That(GroupKey.Of(build, [])?.Id).IsEqualTo(expected);
    }

    [Test]
    // The project column's name, so the owner is no part of the match.
    [Arguments("owner/TheProjectApi", "TheProject")]
    [Arguments("owner/theprojectui", "TheProject")]
    [Arguments("owner/THEPROJECT", "TheProject")]
    // The longest match, for someone who wants a narrower group inside a wider one.
    [Arguments("owner/TheProjectManager.Messages", "TheProjectManager")]
    // Spaces and periods in the name do not stop the prefix matching.
    [Arguments("The Project Web", "TheProject")]
    [Arguments("owner/The.Project.Api", "TheProject")]
    // No prefix matches, so the repository name still keys the group.
    [Arguments("owner/DiffEngine", "DiffEngine")]
    public async Task APrefixKeysTheGroupAheadOfTheProject(string repo, string expected)
    {
        ImmutableArray<string> prefixes = ["TheProject", "TheProjectManager"];
        var build = Build(repo, BuildStatus.Succeeded);
        await Assert.That(GroupKey.Of(build, prefixes)!.Project).IsEqualTo(expected);
        await Assert.That(GroupKey.IdOf(build, prefixes)).IsEqualTo(expected.ToLowerInvariant());
    }

    /// <summary>
    /// The group the service files the pipeline under, where nothing typed matches it: an Octopus
    /// project group names a family of projects nobody had to describe.
    /// </summary>
    [Test]
    public async Task TheServicesOwnGroupKeysAheadOfTheProject()
    {
        var build = Build("Deploy Api", BuildStatus.Succeeded) with
        {
            ProjectGroup = "Storefront"
        };
        await Assert.That(GroupKey.Of(build, [])!.Project).IsEqualTo("Storefront");
        await Assert.That(GroupKey.IdOf(build, [])).IsEqualTo("storefront");
    }

    /// <summary>
    /// A typed prefix is the one of the two someone asked for, so it wins.
    /// </summary>
    [Test]
    public async Task APrefixBeatsTheServicesOwnGroup()
    {
        var build = Build("TheProjectApi", BuildStatus.Succeeded)
            with
            {
                ProjectGroup = "Storefront"
            };
        await Assert.That(GroupKey.Of(build, ["TheProject"])!.Project).IsEqualTo("TheProject");
        await Assert.That(GroupKey.IdOf(build, ["TheProject"])).IsEqualTo("theproject");
    }

    /// <summary>
    /// A prefix is no reason to group a build that is not passing: the row that says what broke
    /// would be the one the group hid.
    /// </summary>
    [Test]
    public async Task APrefixDoesNotGroupAFailure()
    {
        var build = Build("owner/TheProjectApi", BuildStatus.Failed);
        await Assert.That(GroupKey.IdOf(build, ["TheProject"])).IsNull();
        await Assert.That(GroupKey.Of(build, ["TheProject"])).IsNull();
    }

    static Build Build(string repo, BuildStatus status) =>
        Fixtures.Build(Fixtures.GitHub.Id, "test.yml", "test.yml", repo, "main", "1", status);

    /// <summary>
    /// Grouping by owner puts every repository of one organisation in one group, off by default.
    /// </summary>
    [Test]
    public async Task TheOwnerKeysAheadOfTheRepositoryWhenAskedFor()
    {
        var build = Build("VerifyTests/Verify.Http", BuildStatus.Succeeded);
        await Assert.That(GroupKey.Of(build, [], byOrg: true)!.Project).IsEqualTo("VerifyTests");
        await Assert.That(GroupKey.IdOf(build, [], byOrg: true)).IsEqualTo("verifytests");
        await Assert.That(GroupKey.IdOf(build, [])).IsEqualTo("verify.http");
    }

    /// <summary>
    /// The owner loses to both a prefix and the service's own group.
    /// </summary>
    [Test]
    public async Task APrefixAndTheServicesOwnGroupBeatTheOwner()
    {
        var prefixed = Build("VerifyTests/TheProjectApi", BuildStatus.Succeeded);
        await Assert.That(GroupKey.IdOf(prefixed, ["TheProject"], byOrg: true)).IsEqualTo("theproject");
        var grouped = Build("VerifyTests/Deploy", BuildStatus.Succeeded) with
        {
            ProjectGroup = "Storefront"
        };
        await Assert.That(GroupKey.IdOf(grouped, [], byOrg: true)).IsEqualTo("storefront");
    }

    /// <summary>
    /// An Azure DevOps repository's name has no owner in it, so its project stands in for one.
    /// </summary>
    [Test]
    public async Task TheProjectKeysAnAzureDevOpsBuildWhenGroupingByOwner()
    {
        var build = Build("Api", BuildStatus.Succeeded) with
        {
            Project = "Storefront"
        };
        await Assert.That(GroupKey.Of(build, [], byOrg: true)!.Project).IsEqualTo("Storefront");
        await Assert.That(GroupKey.IdOf(build, [], byOrg: true)).IsEqualTo("storefront");
        await Assert.That(GroupKey.IdOf(build, [])).IsEqualTo("api");
    }

    /// <summary>
    /// A name with no owner in it keeps the repository's group.
    /// </summary>
    [Test]
    public async Task ANameWithNoOwnerKeysByTheRepository()
    {
        var build = Build("Verify", BuildStatus.Succeeded);
        await Assert.That(GroupKey.IdOf(build, [], byOrg: true)).IsEqualTo("verify");
    }

    /// <summary>
    /// A passing group's id never reads as a run set's, whatever the service names the group, and
    /// a colon anywhere else in the name is kept, so a group already open in the settings stays so.
    /// </summary>
    [Test]
    [Arguments("Run: Nightly", "runnightly")]
    [Arguments("run:", "run")]
    [Arguments("Nightly: Run", "nightly:run")]
    [Arguments("Runner: Linux", "runner:linux")]
    public async Task APassingGroupsIdIsNeverARunSets(string group, string expected)
    {
        var build = Build("Api", BuildStatus.Succeeded) with
        {
            ProjectGroup = group
        };
        await Assert.That(GroupKey.IdOf(build, [])).IsEqualTo(expected);
        await Assert.That(GroupKey.Of(build, [])!.Id).IsEqualTo(expected);
        await Assert.That(GroupKey.Of(build, [])!.IsRunSet).IsFalse();
    }
}
