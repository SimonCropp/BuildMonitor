/// <summary>
/// What the status line says as background retries, cancels and moves land, which they do in no
/// order. Each one used to set the status as it finished, so a refusal was replaced by whichever
/// success came a moment after it, before anyone could read it: five marked rows retried, two of
/// them refused, read "Retried Docs #12". A failure now stands against the successes that land
/// after it until the user's next input clears the line, and a failure after it is counted beside
/// it rather than put in its place, each one being in the log.
/// </summary>
sealed class ActionOutcomes
{
    // Read and written only inside the host's mutations, which run one at a time.
    string? first;
    string? standing;
    int more;

    public SessionState Succeeded(SessionState state, string done)
    {
        if (Stands(state))
        {
            return state;
        }

        return MonitorSession.SetStatus(state, done);
    }

    public SessionState Failed(SessionState state, string failure)
    {
        if (Stands(state))
        {
            more++;
            standing = $"{first} (and {more} more failed)";
        }
        else
        {
            first = failure;
            standing = failure;
            more = 0;
        }

        return MonitorSession.SetStatus(state, standing);
    }

    /// <summary>
    /// Whether the line still shows the last failure: once any input has cleared it, the failure
    /// has been seen, and what lands next says its own piece.
    /// </summary>
    bool Stands(SessionState state) =>
        standing is not null &&
        state.Status == standing;
}
