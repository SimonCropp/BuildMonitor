/// <summary>
/// A broken build or a pull request the user has put off until <paramref name="Until"/>. A build's
/// row, its red on the tray icon and the notification of each run that fails again all wait until
/// then. Keyed by <see cref="Build.Key"/>, the pipeline on its branch, rather than by the run, so a
/// retry that fails the same way does not bring back what the user already said could wait. A pull
/// request's is keyed by its <see cref="PullRequest.Url"/>, which is what identifies it across
/// connections, and takes its row and its count on the tray with it until then, or until someone
/// pushes to it, comments on it or reviews it. Saved, as a deferral of days that a restart forgot
/// would be no deferral at all.
/// </summary>
/// <param name="Name">What the filters page and the status line call it, such as "CI failure on
/// main", kept because the build or pull request it was made from may no longer be among the rows
/// to ask.</param>
/// <param name="Activity">A pull request's <see cref="PullRequest.Modified"/> when it was deferred.
/// A poll that finds it later ends the deferral: the user put off what was there, and a push, a
/// comment or a review since is news they have not seen. Null for a build's, which is ended by its
/// pipeline passing instead.</param>
record Deferral(string Key, string Name, DateTimeOffset Until, DateTimeOffset? Activity = null);
