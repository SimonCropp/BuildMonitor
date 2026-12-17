/// <summary>
/// One line of the pull request list before it is composed for display: a section's header, or a
/// pull request under its open section. What <see cref="SessionState.PullRequestPosition"/>
/// indexes, as <see cref="Row"/> is what the builds' selection indexes.
/// </summary>
/// <param name="Kind"><see cref="RowKind.Group"/> for a section's header, which opens and closes as
/// a group of builds does, and <see cref="RowKind.Member"/> for a pull request, drawn under it.</param>
/// <param name="Section">The section the row is in.</param>
/// <param name="PullRequest">Null for a header, so nothing that acts on one pull request can act on
/// a row that stands for several.</param>
/// <param name="Count">How many pull requests a header's section holds, open or closed. Zero on a
/// pull request's row.</param>
/// <param name="Expanded">Whether a header's pull requests follow it.</param>
record PullRequestRow(RowKind Kind, PullRequestSection Section, PullRequest? PullRequest, int Count = 0, bool Expanded = false);
