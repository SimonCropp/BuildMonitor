/// <summary>
/// One line of the pull request list before it is composed for display: a header, of a section or
/// of one repository's others, or a pull request or a code scanning alert under its open header.
/// What <see cref="SessionState.PullRequestPosition"/> indexes, as <see cref="Row"/> is what the
/// builds' selection indexes.
/// </summary>
/// <param name="Kind"><see cref="RowKind.Group"/> for a header, which opens and closes as a group of
/// builds does, and <see cref="RowKind.Member"/> for what is drawn under it.</param>
/// <param name="Section">The section the row is in.</param>
/// <param name="PullRequest">Null for a header, so nothing that acts on one pull request can act on
/// a row that stands for several, and for an alert.</param>
/// <param name="Name">What its header is called, on the header and on each row under it, whose menu
/// collapses it by name.</param>
/// <param name="Members">A header's pull requests, open or closed, which its menu acts on together
/// as on several picked out. Empty on a pull request's row, and on the alerts' header.</param>
/// <param name="Expanded">Whether what a header holds follows it.</param>
/// <param name="Repo">The repository of an <see cref="PullRequestSection.Others"/> header, and of
/// the rows under it, as <see cref="PullRequest.RepoName"/>: what tells one of those headers from
/// another. Null in the other sections, which have one header each.</param>
/// <param name="Alert">The alert of a row under <see cref="PullRequestSection.Alerts"/>, and null on
/// every other.</param>
/// <param name="Alerts">How many alerts the alerts' header holds, open or closed. A count rather
/// than the alerts, since nothing acts on all of them together.</param>
record PullRequestRow(
    RowKind Kind,
    PullRequestSection Section,
    PullRequest? PullRequest,
    string Name,
    ImmutableArray<PullRequest> Members = default,
    bool Expanded = false,
    string? Repo = null,
    CodeAlert? Alert = null,
    int Alerts = 0)
{
    /// <summary>
    /// Whether the row is a header. Asked by its kind rather than by having no pull request, which
    /// an alert's row has none of either: taken for a header, one would open and close its section
    /// where a click should open the alert.
    /// </summary>
    public bool IsHeader =>
        Kind == RowKind.Group;

    /// <summary>
    /// The page of the pull request or the alert, which tells it from every other through a poll,
    /// or null for a header.
    /// </summary>
    public string? Url =>
        PullRequest?.Url ?? Alert?.Url;

    /// <summary>
    /// How many pull requests a header holds, open or closed, or how many alerts. Zero on any other
    /// row.
    /// </summary>
    public int Count
    {
        get
        {
            if (Members.IsDefault)
            {
                return Alerts;
            }

            return Members.Length;
        }
    }

    /// <summary>
    /// What names the header the row is, or is under, in <see cref="SessionState.ClosedWhileFiltering"/>:
    /// its section, and for one repository's others the repository too. The section leads, so a
    /// repository called "Yours" is not taken for the section.
    /// </summary>
    public string HeaderId => Id(Section, Repo);

    public static string Id(PullRequestSection section, string? repo) =>
        $"{section}:{repo}";

    /// <summary>
    /// Whether <paramref name="other"/> is the same header, or a row under the same one.
    /// </summary>
    public bool SameHeader(PullRequestRow other) =>
        Section == other.Section &&
        string.Equals(Repo, other.Repo, StringComparison.OrdinalIgnoreCase);
}
