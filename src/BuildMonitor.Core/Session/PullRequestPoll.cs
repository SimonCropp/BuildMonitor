/// <summary>
/// How a connection's last pull request poll went. There is one once it has been polled, so a
/// connection with no entry has not answered yet, which an empty list could not say apart from one
/// with nothing waiting.
/// </summary>
/// <param name="Error">Why the last poll failed, or null where it worked. A failure keeps the pull
/// requests the poll before found, so this is what says they may be stale.</param>
record PullRequestPoll(string? Error);
