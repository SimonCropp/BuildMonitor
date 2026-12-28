/// <summary>
/// An open code scanning alert on a repository's default branch: something a scanner such as CodeQL
/// found in the code. The scan's own run passes whatever it finds, so no build row ever says there
/// is one. Immutable: a poll replaces a connection's alerts wholesale, as it does its builds.
/// </summary>
/// <param name="RepoName">The repository the code is in, as owner/name.</param>
/// <param name="Number">The host's number for it within the repository, as text, as
/// <see cref="PullRequest.Number"/> is.</param>
/// <param name="Rule">The id of the rule that found it, such as cs/sql-injection.</param>
/// <param name="Title">What the rule looks for, in a line, as the host's own list names the
/// alert.</param>
/// <param name="Tool">The scanner, such as CodeQL. A repository can upload another's results.</param>
/// <param name="Message">What the scanner said of this one place, or null where it said
/// nothing.</param>
/// <param name="Path">The file it is in, from the root of the repository, or null for a result about
/// no one file.</param>
/// <param name="Line">The line it starts on, or null without a <paramref name="Path"/>.</param>
/// <param name="Url">The alert's page, which also identifies it: two connections to one host list
/// the same alert, and it is shown once.</param>
/// <param name="Created">When a scan first found it.</param>
record CodeAlert(
    string ConnectionId,
    string RepoName,
    string RepoUrl,
    string Number,
    string Rule,
    string Title,
    AlertSeverity Severity,
    string Tool,
    string? Message,
    string? Path,
    int? Line,
    string Url,
    DateTimeOffset Created);
