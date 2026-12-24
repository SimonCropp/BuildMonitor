/// <summary>
/// Which of a space's deployments, offered newest first, become builds: each project's newest
/// few, and past those the newest to each environment. Counted to the few alone, a project deployed
/// often to its first environments spent them all on those environments' current and previous
/// deployments, and a failed deployment to production, older than every one of them, had no row to
/// say so. An environment is a branch to the rows, and its newest deployment is what its row shows.
/// </summary>
sealed class DeploymentWindow(int perProject)
{
    Dictionary<string, int> taken = [];
    HashSet<(string Project, string Environment)> environments = [];

    /// <summary>
    /// Whether the next deployment offered is kept, which counts it.
    /// </summary>
    public bool Take(string projectId, string environmentId)
    {
        var newestToEnvironment = environments.Add((projectId, environmentId));
        var soFar = taken.GetValueOrDefault(projectId);
        if (soFar >= perProject &&
            !newestToEnvironment)
        {
            return false;
        }

        taken[projectId] = soFar + 1;
        return true;
    }

    /// <summary>
    /// Whether a project has its few, so a listing read a page at a time can stop.
    /// </summary>
    public bool Full(string projectId) =>
        taken.GetValueOrDefault(projectId) >= perProject;
}
