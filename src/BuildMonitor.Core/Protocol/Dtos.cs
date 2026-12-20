/// <summary>
/// What the listing verbs return. Composed from the same rows and timings the screen shows, so
/// an AI assistant reading the list sees what the user sees.
/// <para>
/// The MCP tools write nulls, as their output schema requires every member without a default. A
/// member with one is optional there, and its JsonIgnore keeps it out rather than null on every
/// build.
/// </para>
/// </summary>
record BuildDto(
    string Key,
    string Connection,
    string Pipeline,
    string Repo,
    string? Branch,
    string Run,
    string Status,
    string? StatusText,
    DateTimeOffset? Started,
    DateTimeOffset? Finished,
    double Progress,
    string Timing,
    string BuildUrl,
    string? BranchUrl,
    string? PullRequest,
    string? PullRequestUrl,
    string? Commit,
    string? CommitMessage,
    string? Author,
    bool CanRetry,
    bool CanCancel,
    // Whether this run is still in a queue its service can be asked to reorder, so it could be made
    // the next one to start.
    bool CanRunNext = false,
    // Where this repository is checked out under the code directory, or absent when it is not one
    // the tray found. An assistant reading a failure can open the code it broke without being told
    // where it lives.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Directory = null,
    // True on a run on another branch than its pipeline's own, a pull request's or a pushed
    // branch's, listed after the pipeline's own run while it is running, queued or failed. Absent
    // on the pipeline's own run. Its failure is not its pipeline failing: an assistant told the
    // pipeline was red would go looking for a break on main that is not there.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? OtherBranch = null,
    // When the user's deferral of this failure ends. Present only on a failed build put off with
    // Defer: it is left out of list_builds and the failing counts until then, so an assistant told
    // nothing would take the pipeline for green, or this run for one that never existed.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? DeferredUntil = null);

/// <summary>
/// What list_builds returns: the builds worth a look, and how many passing ones were left out.
/// <para>
/// Every build with every member was 447 thousand characters on an account of 531 pipelines,
/// about 130 thousand tokens for one call, and 528 of the builds had passed. An assistant asking
/// what is building or what broke read through all of them to find three. So a passing build is
/// listed only where a filter names it or includePassing asks for it, and the count says that
/// nothing is missing, only green.
/// </para>
/// </summary>
record BuildListDto(
    // How many passing builds were not listed: none when a filter or includePassing listed them.
    int PassingLeftOut,
    List<BuildRowDto> Builds);

/// <summary>
/// A build as list_builds gives it: what it is and how it stands. Its links, commit, author,
/// checkout and what can be done to it are in get_build, which takes <see cref="Key"/>. They made
/// up two thirds of each row, read for one build in hundreds.
/// </summary>
record BuildRowDto(
    string Key,
    string Connection,
    string Pipeline,
    string Repo,
    string? Branch,
    string Run,
    string Status,
    DateTimeOffset? Finished,
    string Timing,
    // As on BuildDto: true on a run on another branch than its pipeline's own, absent otherwise.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? OtherBranch = null,
    // As on BuildDto: when the user's deferral of this failure ends, on a deferred failure only.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    DateTimeOffset? DeferredUntil = null);

/// <summary>
/// What wait_for_build returns: the run, and whether the wait ended before it finished.
/// <para>
/// A flag rather than leaving it to the status. Waiting for the next run, a timeout returns the
/// last one, which finished before the wait began, and its status would read as the answer.
/// </para>
/// </summary>
record BuildWaitDto(
    // True when the timeout passed first. Build is then the run as it stood, still queued or
    // running, or, waiting for the next run, the last one, which had finished before the wait.
    // Waiting for a whole push, Build may have finished while others of PushRuns had not.
    bool TimedOut,
    BuildDto Build,
    // With wholePush, every run of the push Build was part of, Build among them, finished or not,
    // each as list_builds gives it, less the runs the service skipped. Absent otherwise, and when
    // the timeout passed while still waiting for the next run, before there was a push to list.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    List<BuildRowDto>? PushRuns = null);

/// <summary>
/// One monitored pipeline, including one that has produced no build inside the history window
/// and so has no row. <see cref="Runs"/> is how many of its runs the tray holds, and a zero is
/// the thing a list of builds cannot say: watched, but quiet.
/// </summary>
record PipelineDto(
    string Key,
    string Connection,
    string Name,
    string Repo,
    string? Group,
    string Url,
    int Runs,
    // As on a build: where this pipeline's repository is checked out, or absent.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Directory = null);

record ConnectionDto(
    string Id,
    string Name,
    string Provider,
    string Health,
    string? Error,
    DateTimeOffset? LastPolled,
    int Pipelines);

record SummaryDto(
    int Connections,
    int Pipelines,
    int Failing,
    int Running,
    string TrayIcon,
    string Status,
    IReadOnlyList<ConnectionDto> ConnectionHealth,
    // Failures the user put off, which Failing leaves out as the tray does.
    int Deferred = 0);

/// <summary>
/// What a triage collected for one build: where the files are, and what did not make it.
/// <para>
/// Paths rather than bytes. The protocol base64s a whole message into one line and buffers it on
/// both sides, so an archive through it would sit in memory twice and expanded; whoever asked reads
/// the files from disk instead.
/// </para>
/// </summary>
record TriageFilesDto(
    // The directory holding them all, absolute and in the platform's own form. Empty when the build
    // had neither a log nor an artifact, so nothing was written.
    string Directory,
    // File names inside Directory, log.txt first where the build had a log.
    IReadOnlyList<string> Files,
    IReadOnlyList<SkippedArtifactDto> Skipped,
    // Why there are no artifacts, where the reason is not that the build published none: absent
    // when the service was asked and answered. An assistant must not read "none" off a service
    // nobody could ask.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Unsupported = null);

record SkippedArtifactDto(string Name, long? Bytes, string Reason);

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

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(TriageFilesDto))]
[JsonSerializable(typeof(BuildDto))]
[JsonSerializable(typeof(List<BuildDto>))]
[JsonSerializable(typeof(List<ConnectionDto>))]
[JsonSerializable(typeof(List<PipelineDto>))]
[JsonSerializable(typeof(SummaryDto))]
[JsonSerializable(typeof(PullRequestListDto))]
partial class DtoContext : JsonSerializerContext;
