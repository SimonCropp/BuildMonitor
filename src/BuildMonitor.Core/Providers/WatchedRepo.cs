/// <summary>
/// A repository the builds list shows a build of, as <see cref="ProviderContext.WatchedRepos"/>
/// hands it to a provider listing the other pull requests in it.
/// </summary>
/// <param name="Name">The builds' <see cref="Build.RepoName"/>: owner/name on GitHub, the bare
/// repository name on Azure DevOps.</param>
/// <param name="Url">The repository's page, as its builds and its pull requests both name it, so
/// a provider keeps only the pull requests of a repository watched.</param>
/// <param name="Project">The builds' <see cref="Build.Project"/>, where the service files a
/// repository under one, as Azure DevOps does.</param>
record WatchedRepo(string Name, string Url, string? Project);
