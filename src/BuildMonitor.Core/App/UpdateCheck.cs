/// <summary>
/// What the update page found published, against the version running. Without it the page offered
/// an update whatever was installed, and taking it on the newest version closed the tray, stopped
/// every MCP server and started the same version again, for nothing.
/// </summary>
/// <param name="Newest">The newest stable version published, as NuGet writes it, or null where
/// the check could not find it.</param>
/// <param name="Newer">Whether <paramref name="Newest"/> is newer than the version running.</param>
/// <param name="Error">Why the check could not find it, or null when it did.</param>
record UpdateCheck(string? Newest, bool Newer, string? Error)
{
    /// <summary>
    /// Every version of the package NuGet holds, which is where <c>dotnet tool update</c> takes it
    /// from. Prereleases are listed too, and an update without <c>--prerelease</c> never goes to
    /// one, so only the stable ones count.
    /// </summary>
    public static readonly Uri Index = new($"https://api.nuget.org/v3-flatcontainer/{Updater.PackageId.ToLowerInvariant()}/index.json");

    /// <summary>
    /// Short, since the page has nothing to offer until this answers, and a check that hangs is a
    /// page that never offers the update at all.
    /// </summary>
    static TimeSpan timeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Whether the page offers the update. A check that failed still does: the update goes through
    /// the user's own NuGet sources, which may reach what this could not, and a check that failed
    /// should not be what stands between the user and an update.
    /// </summary>
    public bool Offered => Newer || Error is not null;

    public static UpdateCheck Failed(string error) =>
        new(null, false, error);

    public static async Task<UpdateCheck> Fetch(HttpMessageHandler handler, Cancel cancel)
    {
        using var client = new HttpClient(handler, disposeHandler: false)
        {
            Timeout = timeout
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BuildMonitor");
        var json = await client.GetStringAsync(Index, cancel);
        return Read(json, VersionReader.VersionString);
    }

    /// <summary>
    /// <paramref name="running"/> is the informational version, whose build metadata, the commit
    /// after the plus, says nothing about which is newer. A prerelease of the newest version is
    /// older than it, and a build of a version not yet published, as a local one usually is, is
    /// newer than anything there.
    /// </summary>
    public static UpdateCheck Read(string json, string running)
    {
        using var document = JsonDocument.Parse(json);
        Version? newest = null;
        string? newestText = null;
        foreach (var element in document.RootElement.GetProperty("versions").EnumerateArray())
        {
            if (element.GetString() is not { } text ||
                text.Contains('-') ||
                Parse(text) is not { } version)
            {
                continue;
            }

            if (newest is null ||
                version > newest)
            {
                newest = version;
                newestText = text;
            }
        }

        if (newest is null)
        {
            return Failed($"No release of {Updater.PackageId} is published");
        }

        var withoutMetadata = running.Split('+')[0];
        var parts = withoutMetadata.Split('-', 2);
        // A version that cannot be read is no reason to refuse the update: it is offered, as it
        // always was.
        if (Parse(parts[0]) is not { } current)
        {
            return new(newestText, true, null);
        }

        var prerelease = parts.Length > 1;
        return new(newestText, newest > current || (newest == current && prerelease), null);
    }

    /// <summary>
    /// With the parts left out read as zero, since <see cref="Version"/> holds a missing part as
    /// -1, and would put 2.5 before 2.5.0.
    /// </summary>
    static Version? Parse(string text)
    {
        if (!Version.TryParse(text, out var version))
        {
            return null;
        }

        return new(version.Major, version.Minor, Math.Max(version.Build, 0), Math.Max(version.Revision, 0));
    }
}
