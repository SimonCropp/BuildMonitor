/// <summary>
/// How the checks on a pull request's head commit stand, every one of them together, as the host
/// sums them up: its own CI and the statuses other services post to it, such as an AppVeyor build.
/// </summary>
enum PullRequestChecks
{
    // No check has reported on the head commit, or the host does not say.
    None,
    Pending,
    Passing,
    Failing
}
