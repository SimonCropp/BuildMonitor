/// <summary>
/// One line of the pull request list before it is composed for display: a header, of a section or
/// of one repository's others, or a pull request under its open header. What
/// <see cref="SessionState.PullRequestPosition"/> indexes, as <see cref="Row"/> is what the builds'
/// selection indexes.
/// </summary>
/// <param name="Kind"><see cref="RowKind.Group"/> for a header, which opens and closes as a group of
/// builds does, and <see cref="RowKind.Member"/> for a pull request, drawn under it.</param>
/// <param name="Section">The section the row is in.</param>
/// <param name="PullRequest">Null for a header, so nothing that acts on one pull request can act on
/// a row that stands for several.</param>
/// <param name="Name">What its header is called, on the header and on each row under it, whose menu
/// collapses it by name.</param>
/// <param name="Members">A header's pull requests, open or closed, which its menu acts on together
/// as on several picked out. Empty on a pull request's row.</param>
/// <param name="Expanded">Whether a header's pull requests follow it.</param>
/// <param name="Repo">The repository of an <see cref="PullRequestSection.Others"/> header, and of
/// the rows under it, as <see cref="PullRequest.RepoName"/>: what tells one of those headers from
/// another. Null in the other sections, which have one header each.</param>
record PullRequestRow(
    RowKind Kind,
    PullRequestSection Section,
    PullRequest? PullRequest,
    string Name,
    ImmutableArray<PullRequest> Members = default,
    bool Expanded = false,
    string? Repo = null)
{
    /// <summary>
    /// How many pull requests a header holds, open or closed. Zero on a pull request's row.
    /// </summary>
    public int Count
    {
        get
        {
            if (Members.IsDefault)
            {
                return 0;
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
