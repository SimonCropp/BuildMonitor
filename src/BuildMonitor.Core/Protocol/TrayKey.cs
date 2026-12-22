/// <summary>
/// The secret a tray and its clients prove to each other that they belong to the same user. The
/// port is loopback, but loopback is every user's and every web page's: with nothing asked of a
/// caller, another user on a terminal server or a shared desktop read the tray's builds and logs and
/// retried or cancelled runs with its owner's tokens, and whoever bound the port first was trusted
/// by every user's launcher and MCP server, which then handed an assistant whatever it was told.
/// <para>
/// Each tray makes a key when it binds and writes it where only its user can read it. A request
/// carries a nonce and the nonce signed with the key, and the answer carries the nonce signed the
/// other way, so neither side ever sends the key itself: a port squatter learns nothing it could
/// use, and its answers are refused.
/// </para>
/// </summary>
static class TrayKey
{
    const int keyLength = 32;
    const int nonceLength = 16;
    static ReadOnlySpan<byte> RequestPurpose => "BuildMonitor request\n"u8;
    static ReadOnlySpan<byte> AnswerPurpose => "BuildMonitor answer\n"u8;

    /// <summary>
    /// Per port, so a second profile on its own port, which BuildMonitor_Port is for, keeps a key of
    /// its own rather than overwriting the first tray's.
    /// </summary>
    public static string PathFor(int port) =>
        Path.Combine(AppPaths.Directory, $"tray-{port}.key");

    public static byte[] Create() =>
        RandomNumberGenerator.GetBytes(keyLength);

    public static byte[] CreateNonce() =>
        RandomNumberGenerator.GetBytes(nonceLength);

    /// <summary>
    /// Written beside and then moved over the last one, so a client reading as the tray starts reads
    /// the old key or the new one, never half of one. Readable by the user alone on macOS and Linux;
    /// on Windows the per-user application data directory already is.
    /// </summary>
    public static void Write(string path, byte[] key)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = $"{path}.{Environment.ProcessId}.tmp";
        var options = new FileStreamOptions
        {
            Mode = FileMode.Create,
            Access = FileAccess.Write
        };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using (var stream = new FileStream(temp, options))
        {
            stream.Write(Encoding.ASCII.GetBytes(Convert.ToBase64String(key)));
        }

        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Null where there is no key to read: no tray has bound the port yet, or one older than the key
    /// holds it. A request then carries no valid signature, and nothing that answers it is trusted.
    /// </summary>
    public static byte[]? Read(string path)
    {
        try
        {
            return Convert.FromBase64String(File.ReadAllText(path).Trim());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Deleted only while it still holds this tray's key, so a tray leaving cannot take away the key
    /// of one that has already bound the port after it.
    /// </summary>
    public static void Delete(string path, byte[] key)
    {
        if (Read(path) is { } held &&
            CryptographicOperations.FixedTimeEquals(held, key))
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public static byte[] SignRequest(byte[] key, ReadOnlySpan<byte> nonce) =>
        Sign(key, RequestPurpose, nonce);

    public static byte[] SignAnswer(byte[] key, ReadOnlySpan<byte> nonce) =>
        Sign(key, AnswerPurpose, nonce);

    static byte[] Sign(byte[] key, ReadOnlySpan<byte> purpose, ReadOnlySpan<byte> nonce)
    {
        Span<byte> data = stackalloc byte[purpose.Length + nonce.Length];
        purpose.CopyTo(data);
        nonce.CopyTo(data[purpose.Length..]);
        return HMACSHA256.HashData(key, data);
    }

    /// <summary>
    /// The request with its nonce and signature added as two more lines before the empty line that
    /// ends it, so the version line stays first and a tray older than them skips them.
    /// </summary>
    public static byte[] AddRequestLines(byte[] message, byte[]? key, byte[] nonce)
    {
        var signature = Array.Empty<byte>();
        if (key is not null)
        {
            signature = SignRequest(key, nonce);
        }

        return AddLines(message, ("nonce"u8.ToArray(), nonce), ("auth"u8.ToArray(), signature));
    }

    /// <summary>
    /// The answer with the nonce signed the other way, before the empty line that ends it.
    /// </summary>
    public static byte[] AddProof(byte[] answer, byte[] key, byte[] nonce) =>
        AddLines(answer, ("proof"u8.ToArray(), SignAnswer(key, nonce)));

    static byte[] AddLines(byte[] text, params (byte[] Name, byte[] Value)[] lines)
    {
        var builder = new List<byte>(text.Length + 128);
        // Every message ends in the empty line: its own fields, then one '\n'.
        builder.AddRange(text.AsSpan(0, text.Length - 1));
        foreach (var (name, value) in lines)
        {
            builder.AddRange(name);
            builder.AddRange(": "u8);
            builder.AddRange(Encoding.ASCII.GetBytes(Convert.ToBase64String(value)));
            builder.Add((byte) '\n');
        }

        builder.Add((byte) '\n');
        return [.. builder];
    }

    /// <summary>
    /// The nonce of a request whose signature is this key's, or null: no nonce, no signature, or one
    /// made with another key, which is another user's, a stale file's, or a caller with none.
    /// </summary>
    public static byte[]? VerifiedNonce(ReadOnlySpan<byte> text, byte[] key)
    {
        var nonce = Field(text, "nonce"u8);
        var signature = Field(text, "auth"u8);
        if (nonce is not {Length: nonceLength} ||
            signature is null ||
            !CryptographicOperations.FixedTimeEquals(signature, SignRequest(key, nonce)))
        {
            return null;
        }

        return nonce;
    }

    /// <summary>
    /// Whether an answer was signed for this nonce with this key: whether it came from the tray this
    /// user's key belongs to.
    /// </summary>
    public static bool IsProven(ReadOnlySpan<byte> text, byte[]? key, byte[] nonce)
    {
        if (key is null ||
            Field(text, "proof"u8) is not { } proof)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(proof, SignAnswer(key, nonce));
    }

    static byte[]? Field(ReadOnlySpan<byte> text, ReadOnlySpan<byte> wanted)
    {
        while (ProtocolLines.TryReadField(ref text, out var name, out var value))
        {
            if (name.SequenceEqual(wanted))
            {
                return ProtocolLines.DecodeBytes(value).ToArray();
            }
        }

        return null;
    }
}
