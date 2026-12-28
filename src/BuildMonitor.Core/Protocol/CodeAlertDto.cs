/// <summary>
/// One open code scanning alert, on its repository's default branch.
/// </summary>
record CodeAlertDto(
    // Critical, High, Medium or Low for a security rule, Error, Warning or Note for any other, or
    // Unrated where the scanner gives none.
    string Severity,
    string Connection,
    string Repo,
    string Number,
    // The rule's id, such as cs/sql-injection, and what it looks for.
    string Rule,
    string Title,
    // The scanner, such as CodeQL.
    string Tool,
    string Url,
    // When a scan first found it.
    DateTimeOffset Created,
    // What the scanner said of this one place. Absent where it said nothing more than the title.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Message = null,
    // From the root of the repository. Absent for an alert about no one file.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? File = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? Line = null,
    // Where Repo is checked out under the code directory, or absent, as on a build. It may be on
    // another branch than the one scanned.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Directory = null);
