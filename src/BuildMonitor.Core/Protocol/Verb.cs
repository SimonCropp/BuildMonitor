/// <summary>
/// What the launcher and the MCP server can ask the running tray.
/// </summary>
enum Verb
{
    Ping,
    Show,
    Hide,
    Quit,
    // Every row, as JSON.
    List,
    // The pipelines whose own build failed, as list_failing and the tray icon count them.
    Failing,
    // One build by key.
    Get,
    // Every run of one pipeline, which the rows collapse: a build or a pipeline key.
    Runs,
    // Every run of the push one run was part of, across the repository's pipelines: a build key
    // plus the run number.
    PushRuns,
    // Poll now: a connection id, or everything.
    Refresh,
    // Poll one build's pipeline now and often for a few minutes, as after a retry: a build key.
    Nudge,
    Retry,
    Cancel,
    // Move a queued build to the front of its service's queue.
    RunNext,
    Connections,
    // Every pipeline being monitored, whether or not it has a recent build.
    Pipelines,
    Summary,
    // Open a build's link in the browser: key plus which of build, branch, pr.
    Open,
    // The log of a build: key plus how many lines to keep of each section.
    Log,
    // Download a build's artifacts and its log to a local directory: key. Answers with the paths,
    // never with the bytes.
    Triage,
    // The failed builds the user deferred, which List leaves out.
    Deferred,
    // The open pull requests waiting on the user's review, and their own.
    PullRequests,
    // What was said on one pull request, asked of its host: its address, plus
    // CommentLimit.WithResolved for the threads already resolved as well.
    PullRequestComments,
    // What list_builds shows unasked: the builds that are not passing, as rows, and how many
    // passing ones were left out. List answers the same question with every build in full.
    Rows,
    // What code scanning found on the default branch of the repositories watched.
    CodeAlerts
}
