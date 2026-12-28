public class PollWakeTests
{
    /// <summary>
    /// A drain that landed between a refresh's flag and its wake left the wake behind, so the loop
    /// polled once for the flag and again for the wake. It needed the refresh's thread to stall
    /// there, which a busy CI machine managed and nothing else did.
    /// </summary>
    [Test]
    public async Task ADrainDuringARequestTakesItsWake()
    {
        var wake = new PollWake();
        var noting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var stalled = new ManualResetEventSlim();
        var ask = Task.Run(() => wake.Ask(
            () =>
            {
                noting.SetResult();
                stalled.Wait();
            }));
        await noting.Task;

        var drain = Task.Run(wake.Drain);
        // Time for a drain that does not wait for the request to finish without its wake.
        await Task.WhenAny(drain, Task.Delay(200));
        stalled.Set();
        await ask;
        await drain;

        using var cancel = new CancelSource();
        var sleep = wake.Wait(cancel.Token);
        await Assert.That(sleep.IsCompleted).IsFalse();
        await cancel.CancelAsync();
        await Assert.That(async () => await sleep).Throws<OperationCanceledException>();
    }

    [Test]
    public async Task ARequestAfterTheDrainEndsTheSleep()
    {
        var wake = new PollWake();
        var noted = false;
        wake.Drain();

        wake.Ask(() => noted = true);

        await wake.Wait(Cancel.None).WaitAsync(TimeSpan.FromSeconds(20));
        await Assert.That(noted).IsTrue();
    }
}
