/// <summary>
/// What a pull request's threads said, remembered from one poll to the next with what the list
/// showed of it then. The list carries no date but the one it was opened on, so the threads were
/// read for every pull request on every poll, once a minute while the window was open, only to learn
/// the same dates again: half of what each pull request cost.
/// </summary>
/// <param name="Change">The head of its branch and its reviewers' votes, as the list showed them
/// when the threads were read.</param>
/// <param name="Asked">When the threads were read.</param>
record AzureDevOpsActivity(string Change, DateTimeOffset Asked, DateTimeOffset Updated, DateTimeOffset Modified)
{
    /// <summary>
    /// How long the threads are trusted while the list shows no push and no vote. A comment shows
    /// nowhere in the list, so one that comes with neither waits this long at worst to move its
    /// row, or to end a deferral of it.
    /// </summary>
    public static TimeSpan Reused { get; } = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Whether the threads still stand for a pull request the list now shows as
    /// <paramref name="change"/>: nothing pushed or voted since, and read lately enough that a
    /// comment would not have waited long.
    /// </summary>
    public bool Holds(string change, DateTimeOffset now) =>
        string.Equals(Change, change, StringComparison.Ordinal) &&
        now - Asked < Reused;
}
