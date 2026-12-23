/// <summary>
/// Whether the credential of a connection may go to an address: one a request names, or one a
/// redirect leads to.
/// <para>
/// The transport's own redirect following drops the Authorization header the moment a redirect
/// leaves the host it was sent to, which is the right default: most services hand a download off to
/// storage with a signature already in the URL, and a blob store refuses a credential it does not
/// know. Azure DevOps is the exception. It serves an artifact by redirecting from the organization's
/// address to a separate artifacts host that still wants the personal access token, so every
/// artifact request arrived there anonymous and was answered with a sign in page.
/// </para>
/// <para>
/// The same rule decides which requests carry the credential at all. It was a default header of
/// the client, so it went wherever a request went, and Jenkins and GoCD name their own URLs from
/// the root URL they were configured with: a server set up as http://localhost:8080/ had the token
/// sent there, and one whose root URL still named plain HTTP had it sent in the clear.
/// </para>
/// <para>
/// An allow list rather than a rule about shared parent domains, because being wrong here sends the
/// user's token to a host that should never see it. A service not named here keeps the transport's
/// behaviour.
/// </para>
/// </summary>
static class CredentialHosts
{
    /// <summary>
    /// Azure DevOps, which spreads one credential over several hosts: the organization's address,
    /// the artifacts hosts (<c>artprodeus21.artifacts.visualstudio.com</c> and its regional
    /// siblings), the pipeline artifact blob hosts under <c>vsassets.io</c>, and the older
    /// <c>{organization}.visualstudio.com</c> addresses that still answer. Azure DevOps Server keeps
    /// all of it on one host, which the same origin rule already covers.
    /// </summary>
    static string[] azureDevOps =
    [
        "dev.azure.com",
        "visualstudio.com",
        "vsassets.io"
    ];

    /// <summary>
    /// True when the credential sent to <paramref name="from"/> may be sent to <paramref name="to"/>
    /// as well: the same scheme, host and port, the same host moved up from HTTP to HTTPS, or two
    /// hosts of the one service over HTTPS. Never down from HTTPS to HTTP, where anyone on the path
    /// reads it. Both ends must be in the same family, so a redirect that leaves a service never
    /// carries the credential, however well known the host it points at.
    /// </summary>
    public static bool Follows(Uri from, Uri to)
    {
        if (from.Scheme == Uri.UriSchemeHttps &&
            to.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        if (OwnOrigin.Same(from, to) ||
            Upgraded(from, to))
        {
            return true;
        }

        return to.Scheme == Uri.UriSchemeHttps &&
               InFamily(from.Host, azureDevOps) &&
               InFamily(to.Host, azureDevOps);
    }

    /// <summary>
    /// A server reached over plain HTTP that sends its clients on to HTTPS, each on its default
    /// port: the same server, and the credential is safer for the move.
    /// </summary>
    static bool Upgraded(Uri from, Uri to) =>
        from.Scheme == Uri.UriSchemeHttp &&
        to.Scheme == Uri.UriSchemeHttps &&
        from.IsDefaultPort &&
        to.IsDefaultPort &&
        string.Equals(from.Host, to.Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Matched on a label boundary rather than as a suffix, so <c>notvisualstudio.com</c> is not
    /// read as a host of the service <c>visualstudio.com</c> names.
    /// </summary>
    static bool InFamily(string host, string[] family) =>
        family.Any(_ => string.Equals(host, _, StringComparison.OrdinalIgnoreCase) ||
                        host.EndsWith($".{_}", StringComparison.OrdinalIgnoreCase));
}
