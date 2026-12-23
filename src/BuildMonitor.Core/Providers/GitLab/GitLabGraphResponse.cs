/// <summary>
/// A GraphQL answer. GraphQL reports failures as a 200 carrying errors, which the HTTP layer
/// cannot see, so the caller has to look.
/// </summary>
class GitLabGraphResponse
{
    /// <summary>
    /// Whether the answer has a data entry at all, null or not. GraphQL leaves it out only when it
    /// refused the query before running it, as a GitLab without one of the fields asked for refuses
    /// it every time, and sends it, null or partial, when the query ran into something on the way,
    /// as a timeout is. Told apart by the errors alone, one query that timed out sent the whole
    /// connection to REST for an hour.
    /// </summary>
    public bool Ran { get; private set; }

    public GitLabGraphData? Data
    {
        get;
        init
        {
            field = value;
            Ran = true;
        }
    }

    public List<GitLabGraphError>? Errors { get; init; }
}
