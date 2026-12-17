class GitHubGraphCommit
{
    // When it was committed, which a rebase moves to the time of the rebase. Null only on an answer
    // that does not name it.
    public DateTimeOffset? CommittedDate { get; init; }

    // Null where no check or status has reported on the commit.
    public GitHubGraphRollup? StatusCheckRollup { get; init; }
}
