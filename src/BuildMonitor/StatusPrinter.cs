/// <summary>
/// The status verb's text.
/// </summary>
static class StatusPrinter
{
    /// <param name="pullRequests">Null from a tray older than the pull request verb, and then
    /// nothing is said of them.</param>
    public static string Render(SummaryDto summary, IReadOnlyList<BuildDto> builds, PullRequestListDto? pullRequests = null)
    {
        var builder = new StringBuilder();
        var deferred = summary.Deferred > 0 ? $", {summary.Deferred} deferred" : "";
        builder.AppendLine($"{summary.Pipelines} pipelines, {summary.Failing} failing{deferred}, {summary.Running} running. {summary.Status}");
        foreach (var connection in summary.ConnectionHealth)
        {
            var error = connection.Error is null ? "" : $" ({connection.Error})";
            builder.AppendLine($"  {connection.Name}: {connection.Provider}, {connection.Health}{error}");
        }

        AppendBuilds(builder, builds);
        if (pullRequests is {Watching: true})
        {
            AppendPullRequests(builder, pullRequests);
        }

        return builder.ToString();
    }

    static void AppendBuilds(StringBuilder builder, IReadOnlyList<BuildDto> builds)
    {
        if (builds.Count == 0)
        {
            return;
        }

        builder.AppendLine();
        // The repository leads, as it does in the window: a pipeline name such as a shared
        // workflow repeats across repositories and tells the lines apart by nothing.
        var repoWidth = Math.Min(30, builds.Max(_ => BuildExtensions.ShortRepoName(_.Repo).Length));
        var pipelineWidth = Math.Min(40, builds.Max(_ => _.Pipeline.Length));
        var branchWidth = Math.Min(30, builds.Max(_ => BuildExtensions.ShortBranchName(_.Branch).Length));
        foreach (var build in builds)
        {
            var run = build.Run.Length == 0 ? "" : $"#{build.Run}";
            var repo = Fit(BuildExtensions.ShortRepoName(build.Repo), repoWidth);
            var pipeline = Fit(build.Pipeline, pipelineWidth);
            var branch = Fit(BuildExtensions.ShortBranchName(build.Branch), branchWidth);
            builder.AppendLine($"  {repo}  {pipeline}  {branch}  {run,-8} {build.Status,-10} {build.Timing,-12} {build.BuildUrl}");
        }
    }

    /// <summary>
    /// A line a pull request, after a count of each kind, and a line for each connection that could
    /// not say what is waiting, so an empty list cannot read as nothing waiting when it is nothing
    /// polled.
    /// </summary>
    static void AppendPullRequests(StringBuilder builder, PullRequestListDto list)
    {
        var pullRequests = list.PullRequests;
        var review = pullRequests.Count(_ => _.Role == nameof(PullRequestRole.Review));
        builder.AppendLine();
        builder.AppendLine($"Pull requests: {review} to review, {pullRequests.Count - review} yours.");
        foreach (var problem in list.Problems ?? [])
        {
            builder.AppendLine($"  {problem}");
        }

        if (pullRequests.Count == 0)
        {
            return;
        }

        var names = pullRequests
            .Select(_ => $"{BuildExtensions.ShortRepoName(_.Repo)}#{_.Number}")
            .ToList();
        var nameWidth = Math.Min(40, names.Max(_ => _.Length));
        var titleWidth = Math.Min(50, pullRequests.Max(_ => _.Title.Length));
        for (var index = 0; index < pullRequests.Count; index++)
        {
            var pullRequest = pullRequests[index];
            var role = pullRequest.Role == nameof(PullRequestRole.Review) ? "review" : "yours";
            var title = Fit(pullRequest.Draft ? $"Draft: {pullRequest.Title}" : pullRequest.Title, titleWidth);
            var conflicts = pullRequest.Conflicts ? " Conflicts" : "";
            builder.AppendLine($"  {role,-6} {Fit(names[index], nameWidth)}  {title}  {pullRequest.Checks,-7} {pullRequest.Review + conflicts,-26} {pullRequest.Url}");
        }
    }

    static string Fit(string text, int width)
    {
        if (text.Length > width)
        {
            return $"{text[..(width - 1)]}>";
        }

        return text.PadRight(width);
    }
}
