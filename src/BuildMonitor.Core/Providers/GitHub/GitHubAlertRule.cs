class GitHubAlertRule
{
    public string? Id { get; set; }
    public string? Description { get; set; }
    // none, note, warning or error, and null where the scanner gives none.
    public string? Severity { get; set; }
    // low, medium, high or critical, on a security rule alone. What GitHub shows where there is one.
    public string? SecuritySeverityLevel { get; set; }
}
