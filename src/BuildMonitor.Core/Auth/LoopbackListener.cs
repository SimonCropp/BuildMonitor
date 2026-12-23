/// <summary>
/// The redirect target of the browser flow: a socket on 127.0.0.1 that answers exactly one
/// request. A raw listener rather than HttpListener, which on Windows goes through http.sys and
/// its URL reservations.
/// </summary>
sealed class LoopbackListener : IDisposable
{
    TcpListener listener;

    public LoopbackListener(int port = 0)
    {
        listener = new(IPAddress.Loopback, port);
        listener.Start();
        Port = ((IPEndPoint) listener.LocalEndpoint).Port;
    }

    public int Port { get; }

    /// <summary>
    /// The query of the first request that carries a code or an error. A favicon probe or a
    /// stray request gets a 404 and does not count.
    /// <para>
    /// The browser is told how it went: signed in only for a code that answers this sign in's
    /// <paramref name="state"/>. Every callback was told it had signed in, so a refusal, or an
    /// answer to some other request, left the browser saying one thing while BuildMonitor said
    /// another. The page names no reason, since what the provider sent is not echoed into a page
    /// of this address; BuildMonitor shows it.
    /// </para>
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> WaitForCallback(string state, Cancel cancel)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(cancel);
            await using var stream = client.GetStream();
            var requestLine = await ReadRequestLine(stream, cancel);
            var query = Parse(requestLine);
            if (!query.ContainsKey("code") &&
                !query.ContainsKey("error"))
            {
                await Respond(stream, "404 Not Found", "", cancel);
                continue;
            }

            if (Answers(query, state) &&
                !query.ContainsKey("error"))
            {
                await Respond(stream, "200 OK", Page("Signed in. You can close this window."), cancel);
                return query;
            }

            await Respond(stream, "400 Bad Request", Page("The sign in did not complete. BuildMonitor says why."), cancel);
            return query;
        }
    }

    /// <summary>
    /// Whether a callback carries the state its sign in sent, so it is the answer to that request
    /// rather than to some other, and only then is anything else in it believed, an error included.
    /// </summary>
    public static bool Answers(IReadOnlyDictionary<string, string> query, string state) =>
        query.TryGetValue("state", out var returned) &&
        returned == state;

    static string Page(string message) =>
        $"<html><body style=\"font-family:sans-serif\"><h2>BuildMonitor</h2><p>{message}</p></body></html>";

    static async Task<string> ReadRequestLine(NetworkStream stream, Cancel cancel)
    {
        var buffer = new byte[8192];
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total), cancel);
            if (read == 0)
            {
                break;
            }

            total += read;
            var text = Encoding.ASCII.GetString(buffer, 0, total);
            var end = text.IndexOf("\r\n", StringComparison.Ordinal);
            if (end >= 0)
            {
                return text[..end];
            }
        }

        return Encoding.ASCII.GetString(buffer, 0, total);
    }

    /// <summary>
    /// "GET /callback?code=x&amp;state=y HTTP/1.1" to its query parameters.
    /// </summary>
    public static IReadOnlyDictionary<string, string> Parse(string requestLine)
    {
        var parts = requestLine.Split(' ');
        if (parts.Length < 2)
        {
            return ImmutableDictionary<string, string>.Empty;
        }

        var target = parts[1];
        var question = target.IndexOf('?');
        if (question < 0)
        {
            return ImmutableDictionary<string, string>.Empty;
        }

        var result = new Dictionary<string, string>();
        foreach (var pair in target[(question + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            var name = equals < 0 ? pair : pair[..equals];
            var value = equals < 0 ? "" : pair[(equals + 1)..];
            result[Uri.UnescapeDataString(name)] = Uri.UnescapeDataString(value.Replace('+', ' '));
        }

        return result;
    }

    static async Task Respond(NetworkStream stream, string status, string body, Cancel cancel)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var header = $"HTTP/1.1 {status}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {bytes.Length}\r\nConnection: close\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header), cancel);
        await stream.WriteAsync(bytes, cancel);
        await stream.FlushAsync(cancel);
    }

    public void Dispose() =>
        listener.Stop();
}
