/// <summary>
/// Retries, cancels and moves land in no order, and each used to set the status as it did: five
/// rows retried, two refused, and the line said whichever retry finished last had worked.
/// </summary>
public class ActionOutcomesTests
{
    [Test]
    public async Task AFailureStandsAgainstALaterSuccess()
    {
        var outcomes = new ActionOutcomes();
        var state = outcomes.Failed(Fixtures.WithBuilds(), "Retrying Docs failed: 409 Conflict");
        state = outcomes.Succeeded(state, "Retried Verify #12");
        await Assert.That(state.Status).IsEqualTo("Retrying Docs failed: 409 Conflict");
    }

    [Test]
    public async Task FailuresAfterTheFirstAreCounted()
    {
        var outcomes = new ActionOutcomes();
        var state = outcomes.Failed(Fixtures.WithBuilds(), "Retrying Docs failed: 409 Conflict");
        state = outcomes.Failed(state, "Retrying Verify failed: 409 Conflict");
        state = outcomes.Succeeded(state, "Retried Build #3");
        state = outcomes.Failed(state, "Retrying Deploy failed: 409 Conflict");
        await Assert.That(state.Status).IsEqualTo("Retrying Docs failed: 409 Conflict (and 2 more failed)");
    }

    /// <summary>
    /// Any input clears the line, which is what says the failure was read.
    /// </summary>
    [Test]
    public async Task OnceReadTheNextOutcomeSaysItsOwnPiece()
    {
        var outcomes = new ActionOutcomes();
        var state = outcomes.Failed(Fixtures.WithBuilds(), "Retrying Docs failed: 409 Conflict");
        state = InputApplier.Apply(state, new(Key: CommandKind.ScrollDown), new RecordingActions().Actions, new FakeWindow());
        state = outcomes.Succeeded(state, "Retried Verify #12");
        await Assert.That(state.Status).IsEqualTo("Retried Verify #12");
        state = outcomes.Failed(MonitorSession.SetStatus(state, ""), "Cancelling Docs failed: 409 Conflict");
        await Assert.That(state.Status).IsEqualTo("Cancelling Docs failed: 409 Conflict");
    }

    [Test]
    public async Task AFailureReplacesASuccess()
    {
        var outcomes = new ActionOutcomes();
        var state = outcomes.Succeeded(Fixtures.WithBuilds(), "Retried Verify #12");
        state = outcomes.Failed(state, "Retrying Docs failed: 409 Conflict");
        await Assert.That(state.Status).IsEqualTo("Retrying Docs failed: 409 Conflict");
    }
}
