/// <summary>
/// What get_pull_request_comments returns: the threads, and how much was left out of them, so a
/// short answer is not read as all there is.
/// </summary>
record PullRequestCommentsDto(
    // GitHub's conversation is one thread, with no file, then the threads on the change. Azure
    // DevOps starts a thread for each remark on the pull request as a whole.
    List<PullRequestThreadDto> Threads,
    // The threads already resolved, and the comments someone hid on the page. Zero when they were
    // asked for.
    int ResolvedLeftOut,
    // The comments older than those here, past what one answer holds or one request reads. A thread
    // that was not read counts as one.
    int OlderLeftOut);
