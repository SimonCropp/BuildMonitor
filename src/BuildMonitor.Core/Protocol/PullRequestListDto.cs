/// <summary>
/// What list_pull_requests returns: the pull requests, and what may be missing from them.
/// <para>
/// Watching is said rather than left to an empty list, which reads as nothing waiting on the user:
/// the option is off by default, and an assistant told so can tell the user where to turn it on.
/// </para>
/// </summary>
record PullRequestListDto(
    // Whether the tray polls pull requests at all, which the user turns on in its options under
    // Pull requests. False, the list is empty for that reason alone.
    bool Watching,
    // Those waiting on the user's review first, then their own, those waiting on them first. Within
    // each, in the order the user chose in the tray's options: by Created, the review requests
    // longest waiting first and their own most recently updated first; by Modified, the most
    // recently modified first in both. Those the user deferred are left out, as the window does.
    List<PullRequestDto> PullRequests,
    // A connection that has not answered yet, or whose last poll failed, and why. What it found
    // before a failure is still listed. Absent when every connection answered.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    List<string>? Problems = null);
