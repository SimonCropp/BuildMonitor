/// <summary>
/// What was said on a pull request, as its host had it when it was asked.
/// </summary>
/// <param name="NotRead">How many comments the host has beyond the ones one request reads, the
/// oldest. A thread not read counts as one, whatever it holds. Never dropped without being counted:
/// a thread still open among them would otherwise read as one that is not there.</param>
record PullRequestComments(IReadOnlyList<PullRequestThread> Threads, int NotRead = 0);
