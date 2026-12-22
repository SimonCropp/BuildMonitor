/// <summary>
/// A server that stops answering: before it sends anything, or, with <paramref name="midBody"/>,
/// once it has sent the headers and the first bytes of a file. Either way it waits until the
/// request is cancelled, so a test sees what the client's deadline makes of it.
/// </summary>
class StalledHttpHandler(bool midBody = false) :
    HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancel)
    {
        if (!midBody)
        {
            await Task.Delay(Timeout.Infinite, cancel);
        }

        var content = new StreamContent(new StalledStream());
        content.Headers.ContentType = new("application/zip");
        return new(HttpStatusCode.OK)
        {
            RequestMessage = request,
            Content = content
        };
    }

    /// <summary>
    /// One byte, then nothing until the read is cancelled.
    /// </summary>
    sealed class StalledStream :
        Stream
    {
        bool sent;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, Cancel cancel)
        {
            if (!sent)
            {
                sent = true;
                buffer.Span[0] = 1;
                return 1;
            }

            await Task.Delay(Timeout.Infinite, cancel);
            return 0;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
