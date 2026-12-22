/// <summary>
/// Opens a URL in the user's browser, on whichever desktop this is: see <see cref="LinkOpener"/>.
/// </summary>
static class LinkLauncher
{
    /// <summary>
    /// Replaceable so tests never open a browser.
    /// </summary>
    public static Action<string> OpenUrl { get; set; } = Launch;

    static void Launch(string url)
    {
        if (!Opens(url))
        {
            Log.Warning("Refused to open {Url}: only a web address or a GitHub Desktop link is opened", url);
            return;
        }

        if (!LinkOpener.TryOpen(url, out var error))
        {
            Log.Error(error, "Could not open {Url}", url);
        }
    }

    /// <summary>
    /// Whether <paramref name="url"/> is one this opens: an absolute http or https address, or
    /// GitHub Desktop's own scheme, which the clone chip hands it. Most of what arrives here was
    /// written by a CI server, a build's or a job's link, and the desktop opens whatever it is
    /// given the way a double click would, so a server that reported a file path, a share or a
    /// scheme some other program answers had a click on its row run that.
    /// </summary>
    public static bool Opens(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.Scheme == Uri.UriSchemeHttp ||
               uri.Scheme == Uri.UriSchemeHttps ||
               uri.Scheme == GitHubDesktop.Scheme;
    }
}
