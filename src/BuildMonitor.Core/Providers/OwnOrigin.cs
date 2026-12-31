/// <summary>
/// A URL a server reported about itself, moved onto the address the connection reaches it by.
/// <para>
/// Jenkins writes every URL it reports from the root URL it was configured with, and GoCD writes an
/// artifact's from its site URL, and neither need be the address the user connects through: a
/// server set up as http://localhost:8080/ behind a proxy, or one whose root URL still names plain
/// HTTP after the proxy moved to HTTPS. Requests to those URLs went where the server said, and the
/// credential went with them. It now goes only to the connection's own origin (see
/// <see cref="CredentialHosts"/>), so without this each of them would arrive anonymous and be
/// refused, where moving it keeps such a server working through the address the user gave.
/// </para>
/// </summary>
static class OwnOrigin
{
    /// <summary>
    /// <paramref name="reported"/> with its scheme, host and port replaced by those of
    /// <paramref name="connection"/>, and its path and query kept exactly as the server wrote them,
    /// so a job name escaped twice, as a multibranch branch with a slash is, stays escaped twice.
    /// A relative URL, or one already on the connection's origin, comes back as it was.
    /// </summary>
    [return: Uri]
    public static string Rebase(Uri connection, [Uri] string reported)
    {
        if (!Uri.TryCreate(reported, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
            Same(connection, uri))
        {
            return reported;
        }

        var authority = reported.IndexOf("://", StringComparison.Ordinal) + 3;
        var rest = reported.IndexOfAny(['/', '?', '#'], authority);
        var origin = connection.GetLeftPart(UriPartial.Authority);
        if (rest < 0)
        {
            return $"{origin}/";
        }

        if (reported[rest] == '/')
        {
            return $"{origin}{reported[rest..]}";
        }

        return $"{origin}/{reported[rest..]}";
    }

    /// <summary>
    /// The same scheme, host and port, which is what a browser calls one origin.
    /// </summary>
    public static bool Same(Uri first, Uri second) =>
        string.Equals(first.Scheme, second.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(first.Host, second.Host, StringComparison.OrdinalIgnoreCase) &&
        first.Port == second.Port;
}
