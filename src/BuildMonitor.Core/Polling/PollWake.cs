/// <summary>
/// What ends a poll loop's sleep early. A request, such as a refresh, is noted where the loop's next
/// cycle finds it and then wakes the loop, and the loop drains the wakes it has already planned for
/// before it sleeps. A drain landing between a request's two halves found no wake to take while the
/// cycle after it answered the request, so the wake was still to come when the loop next slept, and
/// ended that sleep for nothing. Asking and draining take turns, so a drain sees both or neither.
/// </summary>
sealed class PollWake
{
    Lock gate = new();
    Channel<bool> wakes = Channel.CreateBounded<bool>(
        new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite
        });

    /// <summary>
    /// Notes a request and wakes the loop for it. In that order, or the cycle it woke could run
    /// before there was anything to find. A drain waits on <paramref name="note"/>, so it only
    /// sets fields.
    /// </summary>
    public void Ask(Action note)
    {
        lock (gate)
        {
            note();
            Set();
        }
    }

    /// <summary>
    /// Wakes the loop with nothing asked of it.
    /// </summary>
    public void Set() =>
        wakes.Writer.TryWrite(true);

    /// <summary>
    /// Takes back every wake so far, whose requests have all been noted.
    /// </summary>
    public void Drain()
    {
        lock (gate)
        {
            while (wakes.Reader.TryRead(out _))
            {
            }
        }
    }

    /// <summary>
    /// Sleeps until the next wake, or not at all when one has arrived since the drain.
    /// </summary>
    public async Task Wait(Cancel cancel) =>
        await wakes.Reader.ReadAsync(cancel);
}
