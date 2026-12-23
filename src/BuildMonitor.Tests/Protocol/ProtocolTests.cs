public class ProtocolTests
{
    [Test]
    public async Task MessageRoundTrip()
    {
        var message = new Message(Verb.Open, "gh/DiffEngine/test.yml/main", "line one\nline: two");
        var text = message.Build();
        await Assert.That(Message.TryParse(text, out var parsed)).IsTrue();
        await Assert.That(parsed).IsEqualTo(message);
        await Verify(Encoding.UTF8.GetString(text))
            .Snapshot(
                """
                version: 1
                verb: open
                key: Z2gvRGlmZkVuZ2luZS90ZXN0LnltbC9tYWlu
                body: bGluZSBvbmUKbGluZTogdHdv


                """);
    }

    /// <summary>
    /// The run line is written only when there is a run, so a message for the run the key shows is
    /// what it was before the line existed.
    /// </summary>
    [Test]
    public async Task MessageWithARunRoundTrip()
    {
        var message = new Message(Verb.Log, "gh/Lode/test.yml/main", "200", "494");
        await Assert.That(Message.TryParse(message.Build(), out var parsed)).IsTrue();
        await Assert.That(parsed).IsEqualTo(message);
        await Assert.That(Encoding.UTF8.GetString(new Message(Verb.Log, "key", "200").Build())).DoesNotContain("run:");
    }

    [Test]
    public async Task ResponseRoundTrip()
    {
        var response = Response.Error("No build with key x");
        await Assert.That(Response.TryParse(response.Build(), out var parsed)).IsTrue();
        await Assert.That(parsed).IsEqualTo(response);
    }

    /// <summary>
    /// JSON goes out as the UTF-8 the serializer wrote and is read back from the UTF-8 that
    /// arrived, and reads the same as text either side: a sent listing and one received are equal.
    /// </summary>
    [Test]
    public async Task JsonResponseRoundTrip()
    {
        var connections = new List<ConnectionDto>
        {
            new("github", "GitHub, née \"Actions\"", "github", "Connected", null, null, 3)
        };
        var response = Response.Success(connections, DtoContext.Default.ListConnectionDto);
        await Assert.That(Response.TryParse(response.Build(), out var parsed)).IsTrue();
        await Assert.That(parsed).IsEqualTo(response);
        var read = parsed!.Read(DtoContext.Default.ListConnectionDto)!;
        await Assert.That(read.Single().Name).IsEqualTo("GitHub, née \"Actions\"");
        await Assert.That(parsed.Body).IsEqualTo(JsonSerializer.Serialize(connections, DtoContext.Default.ListConnectionDto));
    }

    [Test]
    public async Task UnknownLinesAreIgnoredAndUnknownVerbsRejected()
    {
        await Assert.That(Message.TryParse("version: 9\nverb: ping\nfuture: x\n\n"u8, out var message)).IsTrue();
        await Assert.That(message!.Verb).IsEqualTo(Verb.Ping);
        await Assert.That(Message.TryParse("verb: dance\n\n"u8, out _)).IsFalse();
        await Assert.That(Message.TryParse("nothing"u8, out _)).IsFalse();
    }

    [Test]
    public async Task BadBase64IsEmptyNotAnException()
    {
        await Assert.That(Message.TryParse("version: 1\nverb: get\nkey: !!!\n\n"u8, out var message)).IsTrue();
        await Assert.That(message!.Key).IsEqualTo("");
    }

    /// <summary>
    /// What a page gets by posting a text/plain form to the loopback port: the browser's request
    /// line and headers, then a body whose field name carries the verb. Lines without a colon are
    /// skipped, so without the version line having to come first this parsed as quit.
    /// </summary>
    [Test]
    public async Task ABrowserFormIsNotAMessage()
    {
        var posted = "POST / HTTP/1.1\r\nHost: 127.0.0.1:3796\r\nContent-Type: text/plain\r\nContent-Length: 16\r\n\r\nverb: quit\r\n=\r\n\r\n"u8;
        await Assert.That(Message.TryParse(posted, out _)).IsFalse();
        await Assert.That(Message.TryParse("verb: quit\nversion: 1\n\n"u8, out _)).IsFalse();
    }
}
