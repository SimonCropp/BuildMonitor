/// <summary>
/// Whether the update page has anything to offer: the newest release on NuGet against the version
/// running.
/// </summary>
public class UpdateCheckTests
{
    /// <summary>
    /// The shape of NuGet's flat container index, oldest first, prereleases among the rest.
    /// </summary>
    const string index =
        """
        {
          "versions": [
            "0.1.0-beta.36",
            "1.0.0",
            "2.4.0",
            "2.5.0",
            "2.6.0-beta.1"
          ]
        }
        """;

    [Test]
    public async Task ANewerReleaseIsOffered()
    {
        var check = UpdateCheck.Read(index, "2.4.0+dfba51adbd3fe72cb2ffad41d639892a06bb8879");

        await Assert.That(check).IsEqualTo(new UpdateCheck("2.5.0", true, null));
        await Assert.That(check.Offered).IsTrue();
    }

    /// <summary>
    /// The commit after the plus is not part of the comparison, so the release running is the
    /// newest.
    /// </summary>
    [Test]
    public async Task TheNewestReleaseIsNotOffered()
    {
        var check = UpdateCheck.Read(index, "2.5.0+7bdd70b");

        await Assert.That(check).IsEqualTo(new UpdateCheck("2.5.0", false, null));
        await Assert.That(check.Offered).IsFalse();
    }

    /// <summary>
    /// A prerelease past the newest release is not what an update installs, since it runs without
    /// --prerelease.
    /// </summary>
    [Test]
    public async Task PrereleasesAreLeftOut()
    {
        var check = UpdateCheck.Read(index, "2.5.0");

        await Assert.That(check.Newest).IsEqualTo("2.5.0");
        await Assert.That(check.Newer).IsFalse();
    }

    /// <summary>
    /// A prerelease is older than the release of the same version.
    /// </summary>
    [Test]
    public async Task APrereleaseOfTheNewestIsOffered()
    {
        var check = UpdateCheck.Read(index, "2.5.0-beta.3+abc");

        await Assert.That(check.Newer).IsTrue();
    }

    /// <summary>
    /// A local build of a version not published yet.
    /// </summary>
    [Test]
    public async Task ABuildAheadOfTheNewestIsNotOffered()
    {
        var check = UpdateCheck.Read(index, "2.6.0");

        await Assert.That(check.Newer).IsFalse();
    }

    /// <summary>
    /// Compared as numbers, so 2.10.0 is after 2.9.0, and a part left out reads as zero.
    /// </summary>
    [Test]
    public async Task VersionsCompareAsNumbers()
    {
        var check = UpdateCheck.Read("""{"versions":["2.9.0","2.10.0"]}""", "2.9");

        await Assert.That(check).IsEqualTo(new UpdateCheck("2.10.0", true, null));
        await Assert.That(UpdateCheck.Read("""{"versions":["2.9.0"]}""", "2.9").Newer).IsFalse();
    }

    /// <summary>
    /// Offered still, since the update itself may get further than the check did.
    /// </summary>
    [Test]
    public async Task NoReleaseIsAFailure()
    {
        var check = UpdateCheck.Read("""{"versions":["0.1.0-beta.1"]}""", "0.1.0-beta.1");

        await Assert.That(check.Error).IsEqualTo("No release of BuildMonitor is published");
        await Assert.That(check.Offered).IsTrue();
    }

    [Test]
    public async Task FetchReadsTheFlatContainerIndex()
    {
        var handler = new FakeHttpHandler()
            .Get("https://api.nuget.org/v3-flatcontainer/buildmonitor/index.json", index);

        var check = await UpdateCheck.Fetch(handler, Cancel.None);

        await Assert.That(check.Newest).IsEqualTo("2.5.0");
        await Assert.That(handler.Requests).IsEquivalentTo(["GET https://api.nuget.org/v3-flatcontainer/buildmonitor/index.json"]);
    }
}
