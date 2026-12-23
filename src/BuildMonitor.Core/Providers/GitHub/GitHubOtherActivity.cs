/// <summary>
/// The last comment and review of one of others' pull requests, as of the updatedAt they were asked
/// at. A comment or a review moves updatedAt, so while it has not moved these still hold, and the
/// next listing need not ask them again.
/// </summary>
record GitHubOtherActivity(DateTimeOffset Updated, GitHubGraphComments? Comments, GitHubGraphReviews? Reviews);
