/// <summary>
/// The tray's loopback listener. Binding the port is also the single instance gate: whoever
/// holds it is the tray, and a second start that cannot bind sends the first a show instead.
/// Every request must carry the signature of the key this tray made when it bound, see
/// <see cref="TrayKey"/>.
/// </summary>
sealed class LocalServer : IDisposable
{
    TcpListener listener;
    string? keyFile;

    LocalServer(TcpListener listener, int port, byte[] key, string? keyFile)
    {
        this.listener = listener;
        this.keyFile = keyFile;
        Port = port;
        Key = key;
    }

    public int Port { get; }

    /// <summary>
    /// What a client signs its requests with, and this tray its answers.
    /// </summary>
    public byte[] Key { get; }

    public static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// The longest request read. A request is a verb, a key and a line or two, far under this; with
    /// no limit, a client that never sent the empty line had the buffer doubled until it overflowed,
    /// a gigabyte and a half held for each such connection.
    /// </summary>
    public const int MaxRequestLength = 1024 * 1024;

    /// <summary>
    /// The answer to a message the tray cannot read, which is also what a tray older than a verb
    /// answers it with, so a caller can tell a verb the tray does not have from one it refused.
    /// </summary>
    public const string Unreadable = "Unreadable message";

    public const string Unauthorized = "This tray answers only the user who started it, and the request was not signed with that user's key. If BuildMonitor was updated while it ran, quit it and start it again.";

    /// <param name="keyFile">
    /// Where the key is written for this user's clients to read, or null to keep it in memory, as a
    /// test does with a client it hands the key to.
    /// </param>
    public static bool TryBind(int port, [NotNullWhen(true)] out LocalServer? server, string? keyFile = null)
    {
        server = null;
        var listener = new TcpListener(IPAddress.Loopback, port)
        {
            // Without this a second bind succeeds on some platforms and two trays race.
            ExclusiveAddressUse = true
        };
        try
        {
            listener.Start();
        }
        catch (SocketException)
        {
            return false;
        }

        var key = TrayKey.Create();
        if (keyFile is not null)
        {
            try
            {
                TrayKey.Write(keyFile, key);
            }
            catch
            {
                // Held with no key its clients can read, the port would keep every other tray from
                // starting while answering none of them.
                listener.Stop();
                throw;
            }
        }

        server = new(listener, ((IPEndPoint) listener.LocalEndpoint).Port, key, keyFile);
        return true;
    }

    /// <summary>
    /// Accepts until cancelled. Each client is answered on its own task, because a retry can
    /// take seconds and the launcher's ping should not wait behind it.
    /// </summary>
    public async Task Listen(Func<Message, Task<Response>> handle, Cancel cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (ObjectDisposedException)
            {
                return;
            }
            // On Linux, disposing the listener while an accept is pending can abort the accept with
            // a SocketException before the cancellation reaches it, so shutdown would throw.
            catch (SocketException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            // A connection reset while it waited in the backlog fails that accept, not the listener,
            // which Kestrel's accept loop says too. Ended here, the tray went on polling and drawing
            // and answered nothing more: the launcher could not show it, and every MCP call said no
            // tray was running. The pause keeps a lasting failure, such as running out of handles,
            // from spinning.
            catch (SocketException exception)
            {
                Log.Warning(exception, "Accepting a connection failed");
                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100), cancel);
                }
                catch (OperationCanceledException)
                {
                    return;
                }

                continue;
            }

            _ = Task.Run(() => Serve(client, handle, Key, cancel), Cancel.None);
        }
    }

    static async Task Serve(TcpClient client, Func<Message, Task<Response>> handle, byte[] key, Cancel cancel)
    {
        using (client)
        {
            try
            {
                await using var stream = client.GetStream();
                var text = await ReadMessage(stream, cancel, maxLength: MaxRequestLength);
                var answer = await Answer(text, handle, key);
                await stream.WriteAsync(answer, cancel);
                await stream.FlushAsync(cancel);
            }
            catch (Exception exception) when (exception is IOException or SocketException or OperationCanceledException or InvalidDataException)
            {
                // The client went away, or sent more than any request is; nothing to answer.
            }
        }
    }

    /// <summary>
    /// The answer to one request as it goes on the wire, signed for the request's nonce where the
    /// request was signed. One that was not, or that is not a message at all, is answered unsigned
    /// and is not handled, so a caller without this user's key can neither act nor read.
    /// </summary>
    public static async Task<byte[]> Answer(ReadOnlyMemory<byte> text, Func<Message, Task<Response>> handle, byte[] key)
    {
        if (!Message.TryParse(text.Span, out var message))
        {
            return Response.Error(Unreadable).Build();
        }

        if (TrayKey.VerifiedNonce(text.Span, key) is not { } nonce)
        {
            Log.Warning("Refused an unsigned {Verb} request", message.Verb);
            return Response.Error(Unauthorized).Build();
        }

        Response response;
        try
        {
            response = await handle(message);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Handling {Verb} failed", message.Verb);
            response = Response.Error(exception.Message);
        }

        return TrayKey.AddProof(response.Build(), key, nonce);
    }

    /// <summary>
    /// Reads until the empty line that ends a message, or the client stops sending. The wait is
    /// <see cref="ReadTimeout"/> unless the caller allows longer, which the side waiting on an
    /// answer the tray has to fetch from a CI service does. Kept as the UTF-8 that arrived rather
    /// than decoded a chunk at a time into a builder, which held a log as UTF-16 twice over before
    /// parsing began. Past <paramref name="maxLength"/> it throws <see cref="InvalidDataException"/>
    /// rather than grow the buffer again.
    /// </summary>
    public static async Task<ReadOnlyMemory<byte>> ReadMessage(Stream stream, Cancel cancel, TimeSpan? readTimeout = null, int maxLength = int.MaxValue)
    {
        using var timeout = CancelSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(readTimeout ?? ReadTimeout);
        var limit = Math.Min(maxLength, Array.MaxLength);
        var buffer = new byte[Math.Min(4096, limit)];
        var length = 0;
        while (true)
        {
            if (length == buffer.Length)
            {
                if (length >= limit)
                {
                    throw new InvalidDataException($"A message longer than {limit} bytes");
                }

                Array.Resize(ref buffer, (int) Math.Min((long) buffer.Length * 2, limit));
            }

            var read = await stream.ReadAsync(buffer.AsMemory(length), timeout.Token);
            if (read == 0)
            {
                break;
            }

            length += read;
            if (EndsMessage(buffer.AsSpan(0, length)))
            {
                break;
            }
        }

        return buffer.AsMemory(0, length);
    }

    /// <summary>
    /// Whether what has been read ends in the empty line. Read off the last bytes rather than off
    /// the whole text, which a log of a few megabytes would scan once a chunk.
    /// </summary>
    static bool EndsMessage(ReadOnlySpan<byte> text) =>
        text.EndsWith("\n\n"u8) ||
        text.EndsWith("\r\n\r\n"u8);

    /// <summary>
    /// The key file goes first, while the port is still held, so a tray that binds the moment this
    /// one lets go writes its own key after this one's is gone.
    /// </summary>
    public void Dispose()
    {
        if (keyFile is not null)
        {
            TrayKey.Delete(keyFile, Key);
        }

        listener.Stop();
    }
}
