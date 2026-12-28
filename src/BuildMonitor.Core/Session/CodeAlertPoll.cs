/// <summary>
/// How a connection's last poll for code scanning alerts went, as <see cref="PullRequestPoll"/> says
/// of its pull requests. There is one once it has been polled, so an assistant asking for the alerts
/// can be told that a connection has not answered yet rather than that it has none.
/// </summary>
/// <param name="Error">Why the last poll failed, or null where it worked. A failure keeps the alerts
/// the poll before found.</param>
record CodeAlertPoll(string? Error);
