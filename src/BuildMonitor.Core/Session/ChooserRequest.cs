/// <summary>
/// A folder chooser the applier asked for, held for the loop to show once the mutation that asked
/// has returned. The chooser is modal: shown from inside the applier, it held the host's gate for as
/// long as it was up, so every poll's result, every socket verb that changes the state and the
/// launcher's Show waited behind it, and the launcher gave up after three seconds.
/// </summary>
sealed class ChooserRequest
{
    Lock gate = new();
    bool asked;
    string? start;

    /// <param name="from">Where the chooser opens, or null for wherever the desktop likes. A
    /// request is a flag of its own for that reason: a null start is still a request.</param>
    public void Ask(string? from)
    {
        lock (gate)
        {
            asked = true;
            start = from;
        }
    }

    /// <summary>
    /// The request, once: a chooser that has closed is not shown again by the next frame.
    /// </summary>
    public bool TryTake(out string? from)
    {
        lock (gate)
        {
            from = start;
            if (!asked)
            {
                return false;
            }

            asked = false;
            start = null;
            return true;
        }
    }
}
