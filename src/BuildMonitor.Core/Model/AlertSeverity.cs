/// <summary>
/// How bad a code scanning rule says what it found is, the worst last so alerts order by it. GitHub
/// has two scales: a security rule is rated low to critical, and any other is a note, a warning or
/// an error. They are one list on its page, so they are one here, each of the second beside the
/// rating it reads as.
/// </summary>
enum AlertSeverity
{
    // The rule gives none, or one a newer version of the host has added.
    Unrated,
    Note,
    Low,
    Warning,
    Medium,
    Error,
    High,
    Critical
}
