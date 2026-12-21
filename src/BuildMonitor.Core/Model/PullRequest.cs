/// <summary>
/// An open pull request that needs the user: one they were asked to review, or one they opened.
/// Immutable: a poll replaces a connection's pull requests wholesale, as it does its builds.
/// </summary>
/// <param name="Url">The pull request's page, which also identifies it: two connections to one host
/// list the same pull request, and it is shown once.</param>
/// <param name="RepoName">The repository it would merge into, as owner/name.</param>
/// <param name="Number">The host's number for it, as text, as <see cref="Build.PullRequestNumber"/>
/// is.</param>
/// <param name="Author">Who opened it, or null where the host does not say, as for a deleted
/// account.</param>
/// <param name="HeadRepository">The repository the head branch is in, as owner/name, where that is
/// another repository than <paramref name="RepoName"/>: a fork. Null for a branch of the repository
/// itself, and where the fork has been deleted.</param>
/// <param name="Conflicts">Whether the host found it cannot merge cleanly. False while the host is
/// still working that out, which it does lazily after a push.</param>
/// <param name="Updated">When the host last saw anything change on it, which a label, an assignee
/// or a review request moves as surely as a push.</param>
/// <param name="Modified">When its branch last got a commit or anyone last commented on it or
/// reviewed it, and never before <paramref name="Created"/>: what
/// <see cref="PullRequestOrder.Modified"/> orders by.</param>
/// <param name="HeadCommit">The commit its branch is at, where the provider says, so
/// <see cref="BranchChecks"/> can fold in the tray's own builds of it. Null where the host's checks
/// already count every build of that commit, as GitHub's do.</param>
record PullRequest(
    string ConnectionId,
    PullRequestRole Role,
    string RepoName,
    string RepoUrl,
    string Number,
    string Title,
    string Url,
    string? Author,
    bool Draft,
    PullRequestChecks Checks,
    PullRequestReview Review,
    bool Conflicts,
    string HeadBranch,
    string? HeadRepository,
    string BaseBranch,
    DateTimeOffset Created,
    DateTimeOffset Updated,
    DateTimeOffset Modified,
    string? HeadCommit = null);
