/// <summary>
/// One open pull request, with what the host says of its checks and its review.
/// </summary>
record PullRequestDto(
    // Review: the user was asked to review it. Authored: they opened it.
    string Role,
    string Connection,
    string Repo,
    string Number,
    string Title,
    string Url,
    string? Author,
    bool Draft,
    // Every check and status on the head commit together: Passing, Failing, Pending, or None where
    // nothing has reported.
    string Checks,
    // Approved, ChangesRequested, Required where a required review is missing, or None where the
    // repository requires none.
    string Review,
    // Whether the host found it cannot merge cleanly.
    bool Conflicts,
    string Branch,
    string BaseBranch,
    DateTimeOffset Created,
    // When the host last saw anything change on it, a label or a review request included.
    DateTimeOffset Updated,
    // When its branch last got a commit, or anyone last commented on it or reviewed it.
    DateTimeOffset Modified,
    // The fork the branch is in, as owner/name. Absent for a branch of Repo itself: to check the
    // branch out, fetch it from here.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? HeadRepository = null,
    // Where HeadRepository, or else Repo, is checked out under the code directory, or absent, as on
    // a build.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Directory = null);
