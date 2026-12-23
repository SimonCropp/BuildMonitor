/// <summary>
/// The launcher's and the MCP server's side of the socket. One connection per message, each signed
/// with this user's tray key and trusted only when its answer is signed back, see
/// <see cref="TrayKey"/>.
/// </summary>
sealed class ProtocolClient : IProtocolClient
{
    Func<byte[]?> key;

    /// <summary>
    /// The key is read from the file the tray wrote as each message is sent rather than once, since
    /// a launcher asks before the tray it starts has bound the port and written it.
    /// </summary>
    public ProtocolClient(int port) :
        this(port, () => TrayKey.Read(TrayKey.PathFor(port)))
    {
    }

    public ProtocolClient(int port, Func<byte[]?> key)
    {
        Port = port;
        this.key = key;
    }

    int Port { get; }

    /// <summary>
    /// How long the verb may take. A read is answered from the state at once, but a retry, a cancel
    /// or a pull request's comments is a call to the service, and a log is a call for the jobs and
    /// then one a job. A verb that calls out and is left at the default works until its service is
    /// slow, and then says the tray did not answer.
    /// The tray sends nothing until it has the answer, so this is also how long the read waits.
    /// </summary>
    public static TimeSpan Limit(Verb verb) =>
        verb switch
        {
            Verb.Retry or Verb.Cancel or Verb.RunNext or Verb.PullRequestComments => TimeSpan.FromSeconds(30),
            Verb.Log => TimeSpan.FromSeconds(60),
            // The same log fetch Log is given a minute for, and then a download each on top of it.
            // Nothing is sent until they have all landed, so this is also how long the caller waits.
            Verb.Triage => TimeSpan.FromMinutes(5),
            _ => TimeSpan.FromSeconds(3)
        };

    /// <summary>
    /// A connection that fails is no tray listening; one that was made and then not answered in
    /// time is a tray that may still be doing what it was asked, which said the same as no tray at
    /// all, so an assistant told BuildMonitor was not running while it finished a retry or a
    /// download. A cancellation of the caller's own is passed on as one.
    /// </summary>
    public async Task<Response> Send(Message message, Cancel cancel)
    {
        var limit = Limit(message.Verb);
        using var timeout = CancelSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(limit);
        using var client = new TcpClient(AddressFamily.InterNetwork);
        RefuseFast(client.Client);
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, Port, timeout.Token);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is SocketException or IOException or OperationCanceledException)
        {
            throw new TrayUnreachableException(Port, exception);
        }

        var signingKey = key();
        var nonce = TrayKey.CreateNonce();
        ReadOnlyMemory<byte> text;
        try
        {
            await using var stream = client.GetStream();
            await stream.WriteAsync(TrayKey.AddRequestLines(message.Build(), signingKey, nonce), timeout.Token);
            await stream.FlushAsync(timeout.Token);
            text = await LocalServer.ReadMessage(stream, timeout.Token, limit);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new TrayUnreachableException(TrayFault.NoAnswer, $"The BuildMonitor tray on port {Port} did not answer {message.Verb.ToString().ToLowerInvariant()} within {limit.TotalSeconds:0} seconds. It may still be doing it: check before asking again.", exception);
        }
        catch (Exception exception) when (exception is SocketException or IOException or InvalidDataException)
        {
            throw new TrayUnreachableException(Port, exception);
        }

        // The text of an answer that is not proven is not passed on either: it may be a squatter's,
        // written for whoever reads the error.
        if (!TrayKey.IsProven(text.Span, signingKey, nonce))
        {
            throw new TrayUnreachableException(TrayFault.Unproven, $"Something other than this user's BuildMonitor tray answered on port {Port}: a BuildMonitor that was running before an update, another user's, or another program. Quit any BuildMonitor that is running and start it again, or set {(global::Port.Variable)} to another port.", null);
        }

        if (Response.TryParse(text.Span, out var response))
        {
            return response;
        }

        return Response.Error("Unreadable response");
    }

    /// <summary>
    /// Windows answers a refused connection by sending the SYN again, so asking a port nothing
    /// listens on took two seconds where it should take none: every start of the launcher, which
    /// asks before it starts the tray, and every MCP call while the tray was down. The option that
    /// stops it exists from Windows 10 1709, the one libuv, curl and the JDK set for the same
    /// reason; where it is missing, the connection is only as slow as it was.
    /// </summary>
    static void RefuseFast(Socket socket)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        // SIO_TCP_INITIAL_RTO, with TCP_INITIAL_RTO_PARAMETERS { Rtt = TCP_INITIAL_RTO_UNSPECIFIED_RTT,
        // MaxSynRetransmissions = TCP_INITIAL_RTO_NO_SYN_RETRANSMISSIONS }.
        const int initialRto = unchecked((int) 0x98000011);
        byte[] parameters = [0xFF, 0xFF, 0xFE, 0x00];
        try
        {
            socket.IOControl(initialRto, parameters, null);
        }
        catch (SocketException)
        {
        }
    }

    /// <summary>
    /// Whether this user's tray answers on the port. A refused connection answers at once; a firewall
    /// in stealth mode makes it wait out the timeout instead.
    /// </summary>
    public async Task<bool> IsRunning(Cancel cancel)
    {
        try
        {
            var response = await Send(new(Verb.Ping), cancel);
            return response.Ok;
        }
        catch (TrayUnreachableException)
        {
            return false;
        }
    }
}
