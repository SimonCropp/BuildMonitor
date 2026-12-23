/// <summary>
/// Canned responses, except that a request whose address holds <paramref name="slow"/> times out
/// the way HttpJson's own deadline ends one: an <see cref="OperationCanceledException"/> that no
/// caller asked for.
/// </summary>
class TimingOutHttpHandler(string slow) : FakeHttpHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, Cancel cancel)
    {
        if (request.RequestUri!.ToString().Contains(slow, StringComparison.Ordinal))
        {
            throw new TaskCanceledException("The operation was canceled.", new TimeoutException());
        }

        return base.SendAsync(request, cancel);
    }
}
