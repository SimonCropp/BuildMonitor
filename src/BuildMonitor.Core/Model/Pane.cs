/// <summary>
/// One of the two lists the builds page can hold: the builds, and the pull requests waiting on the
/// user. Which one is shown as a tab, or focused beside the other, is
/// <see cref="SessionState.Pane"/>; a page holds the two because a form replaces the page whole,
/// and Options still has to cover both lists.
/// </summary>
enum Pane
{
    Builds,
    PullRequests
}
