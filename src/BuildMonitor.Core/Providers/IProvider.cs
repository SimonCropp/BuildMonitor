/// <summary>
/// One CI service. Everything a provider knows about its API lives behind these calls; nothing
/// else in the app composes a URL for it.
/// </summary>
interface IProvider
{
    ProviderDescriptor Descriptor { get; }

    /// <summary>
    /// The base every relative path is resolved against, for this connection.
    /// </summary>
    Uri BaseAddress(Connection connection);

    /// <summary>
    /// Headers every request carries beyond the credential: API versions, accept types.
    /// </summary>
    IEnumerable<KeyValuePair<string, string>> Headers { get; }

    Task<IReadOnlyList<Pipeline>> DiscoverPipelines(ProviderContext context, Cancel cancel);

    /// <summary>
    /// Recent builds of the given pipelines, newest first per pipeline, at most
    /// <paramref name="perPipeline"/> each, plus the newest run on a pipeline's default branch
    /// where those leave it out, after the rest and possibly older than all of them: a burst of pull
    /// requests fills the window, and the pipeline would have no run of its own to show.
    /// </summary>
    Task<IReadOnlyList<Build>> FetchBuilds(ProviderContext context, IReadOnlyList<Pipeline> pipelines, int perPipeline, Cancel cancel);

    /// <summary>
    /// The pipeline's recent successful runs on any branch, newest first, to seed the duration
    /// history of a pipeline running with none recorded. Without them a new pipeline that mostly
    /// fails drew no bar until the poller happened to see one of its runs pass. Empty for a service
    /// with no call that filters runs by result.
    /// </summary>
    Task<IReadOnlyList<Build>> RecentSuccesses(ProviderContext context, Pipeline pipeline, Cancel cancel);

    Task Retry(ProviderContext context, Build build, Cancel cancel);

    Task Cancel(ProviderContext context, Build build, Cancel cancel);

    /// <summary>
    /// Moves a build still in the queue to the front of it, so it is the next one an agent picks
    /// up. Only for a service whose <see cref="ProviderDescriptor.HasQueuePriority"/> says it can:
    /// nothing asks the rest, and their rows offer no such button.
    /// </summary>
    Task RunNext(ProviderContext context, Build build, Cancel cancel);

    /// <summary>
    /// The log of a failed build, as text: the logs of the jobs, steps or tasks that failed, each
    /// under its name, or the whole build's where the service keeps one log a build. Empty when
    /// nothing that failed has a log, such as a run that failed before it started a job.
    /// </summary>
    Task<string> FetchLog(ProviderContext context, Build build, Cancel cancel);

    /// <summary>
    /// The files a build produced, as the service lists them. Nothing is downloaded: the names and
    /// the sizes are what lets a budget be spent on the files most likely to say why the build
    /// failed. Empty for a build that produced none, and for a service with no artifact API, which
    /// <see cref="ProviderDescriptor.HasArtifacts"/> says before anything asks.
    /// </summary>
    Task<IReadOnlyList<BuildArtifact>> ListArtifacts(ProviderContext context, Build build, Cancel cancel);

    /// <summary>
    /// One artifact, copied to <paramref name="destination"/> as it arrives rather than read into
    /// memory: an artifact runs to hundreds of megabytes, and a tray holding one would be paged out
    /// before it finished. Returns the bytes written, and throws
    /// <see cref="ArtifactTooLargeException"/> past <paramref name="maxBytes"/>.
    /// <para>
    /// The provider composes the URL and nothing else. Where the file goes, and what it is safely
    /// called, is the caller's: several services report a path here rather than a name, and
    /// sanitising it once is the difference between one careful function and ten chances to write
    /// outside the directory.
    /// </para>
    /// </summary>
    Task<long> DownloadArtifact(ProviderContext context, Build build, BuildArtifact artifact, Stream destination, long maxBytes, Cancel cancel);

    /// <summary>
    /// Proves the credential works, and says who it belongs to and what it may do when the API tells.
    /// </summary>
    Task<ConnectionTest> Test(ProviderContext context, Cancel cancel);

    /// <summary>
    /// What the credential may do to builds, from its scopes or its user's rights, read without
    /// trying a change. Asked before each discovery, so a connection that can only watch offers no
    /// retry or cancel that would be refused after the click. <see cref="BuildAccess.Unknown"/> where
    /// the service does not say, or says in a way the answer cannot be trusted.
    /// </summary>
    Task<BuildAccess> Access(ProviderContext context, Cancel cancel);

    /// <summary>
    /// The organizations found keeping the sign in out by the last discovery, whose builds are
    /// missing with nothing failing to say so. Read from what the provider remembers, so it costs no
    /// request. Empty for a service that has no such rule, or that cannot tell.
    /// </summary>
    ImmutableArray<string> BlockedBy(ProviderContext context);

    /// <summary>
    /// The address the repositories this connection can see sit under on the web, as the rows link
    /// them: https://github.com/ for api.github.com. Null for a service that holds none. See
    /// <see cref="BranchHosts"/>.
    /// </summary>
    Uri? RepositoryRoot(Connection connection);

    /// <summary>
    /// What became of a failed branch of a repository this service holds, whichever service built
    /// it: its pull request merged or closed, or the branch deleted, or that it is a tag, which is
    /// also asked of what passed since a failed one. Only for a service whose
    /// <see cref="ProviderDescriptor.HostsRepositories"/> says it holds repositories, and only for a
    /// repository under this connection's <see cref="RepositoryRoot"/>: nothing asks the rest.
    /// <see cref="BranchFate.Unknown"/> where the credential cannot see enough to say.
    /// </summary>
    Task<BranchFate> FateOf(ProviderContext context, BranchQuestion question, Cancel cancel);

    /// <summary>
    /// The open pull requests the user was asked to review, then those they opened, across every
    /// repository the credential sees. Only for a service whose
    /// <see cref="ProviderDescriptor.ListsPullRequests"/> says it can: nothing asks the rest.
    /// </summary>
    Task<IReadOnlyList<PullRequest>> FetchPullRequests(ProviderContext context, Cancel cancel);

    /// <summary>
    /// What was said on a pull request <see cref="FetchPullRequests"/> listed, resolved or not: the
    /// text people wrote, without the entries a service writes itself for a push or a vote. Asked
    /// only when someone wants to read them, since a poll reading every comment of every pull
    /// request would cost far more than the list does.
    /// </summary>
    Task<PullRequestComments> FetchComments(ProviderContext context, PullRequest pullRequest, Cancel cancel);

    /// <summary>
    /// The open code scanning alerts on the default branch of each repository the last
    /// <see cref="DiscoverPipelines"/> watched, so it is only asked after one. A repository with no
    /// scanning set up, or that the credential may not read the alerts of, adds none. Only for a
    /// service whose <see cref="ProviderDescriptor.ListsCodeAlerts"/> says it can: nothing asks the
    /// rest.
    /// </summary>
    Task<IReadOnlyList<CodeAlert>> FetchCodeAlerts(ProviderContext context, Cancel cancel);

    /// <summary>
    /// A cheap signal of recent activity: group key to a token that changes when the group has
    /// news, from one call or a few. A quiet group waits minutes between fetches; without a signal a
    /// push to it would too. Null when the provider has no such call. <paramref name="previous"/>
    /// holds the tokens seen last time, for a provider that asks only for what came after them.
    /// </summary>
    Task<ImmutableDictionary<string, string>?> RecentActivity(ProviderContext context, ImmutableArray<PollGroup> groups, ImmutableDictionary<string, string> previous, Cancel cancel);
}
