class GitHubGraphThread
{
    public bool IsResolved { get; init; }
    public bool IsOutdated { get; init; }
    public string? Path { get; init; }

    // Null once the thread is outdated, and on one about a whole file.
    public int? Line { get; init; }

    // The line as it was when the comment was made, which an outdated thread still has.
    public int? OriginalLine { get; init; }

    // LEFT for a line of the base, as one the change removes, and RIGHT for a line of the head.
    public string? DiffSide { get; init; }
    public GitHubGraphPage<GitHubGraphRemark> Comments { get; init; } = new();
}
