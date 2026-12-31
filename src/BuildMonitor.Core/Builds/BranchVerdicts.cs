/// <summary>
/// The answers the services holding repositories gave about failed branches, keyed by what was
/// asked: the repository, the branch as its row names it, and the pull request its run was for. By
/// repository rather than by pipeline, since every workflow of a repository that failed on one pull
/// request is answered by the one question about it. A branch that passed is among them only where
/// it may be a tag newer than one that failed; see <see cref="NewerTags"/>.
/// </summary>
static class BranchVerdicts
{
    /// <summary>
    /// The key of what <paramref name="build"/> would be asked about, or null for a build that no
    /// service could be asked about: one with no repository address or no branch.
    /// </summary>
    public static string? KeyOf(Build build)
    {
        if (build.RepoUrl is not { } repository ||
            build.Branch is not { } branch)
        {
            return null;
        }

        return KeyOf(repository, branch, build.PullRequestNumber);
    }

    public static string KeyOf([Uri] string repository, string branch, string? pullRequest) =>
        $"{repository}|{branch}|{pullRequest}";

    /// <summary>
    /// The answer that speaks for <paramref name="run"/>, or null where none was given, or where it
    /// was given before the run started. See <see cref="BranchVerdict.Covers"/>.
    /// </summary>
    public static BranchVerdict? For(ImmutableDictionary<string, BranchVerdict> verdicts, Build run)
    {
        if (verdicts.IsEmpty ||
            KeyOf(run) is not { } key ||
            !verdicts.TryGetValue(key, out var verdict) ||
            !verdict.Covers(run))
        {
            return null;
        }

        return verdict;
    }

    /// <summary>
    /// What was last said of the branch <paramref name="run"/> built, whether or not the run started
    /// since, or null where nothing was. Only for telling a tag from a branch, which a new run does
    /// not change: by <see cref="For"/>, every pass of a release branch had it asked about again.
    /// </summary>
    public static BranchFate? FateOf(ImmutableDictionary<string, BranchVerdict> verdicts, Build run)
    {
        if (KeyOf(run) is { } key &&
            verdicts.TryGetValue(key, out var verdict))
        {
            return verdict.Fate;
        }

        return null;
    }

    /// <summary>
    /// The runs a service is asked about, and so whose answers are kept: every failed one, and for
    /// one that failed on a tag, the passes since that may be of a newer tag.
    /// </summary>
    public static IEnumerable<Build> Asked(IEnumerable<PipelineBuilds> pipelines, ImmutableDictionary<string, BranchVerdict> verdicts)
    {
        foreach (var pipeline in pipelines)
        {
            foreach (var failed in Failed(pipeline))
            {
                yield return failed;

                if (For(verdicts, failed) is not {Fate: BranchFate.Tag})
                {
                    continue;
                }

                foreach (var newer in NewerTags.Of(Settled(pipeline), failed, verdicts))
                {
                    yield return newer;
                }
            }
        }
    }

    /// <summary>
    /// The other branches whose newest run failed, whether they have a row or were folded: the ones
    /// a service could be asked about.
    /// </summary>
    public static IEnumerable<Build> Failed(IEnumerable<PipelineBuilds> pipelines) =>
        pipelines.SelectMany(Failed);

    static IEnumerable<Build> Failed(PipelineBuilds pipeline)
    {
        foreach (var lane in pipeline.Lanes)
        {
            if (lane.Status == BuildStatus.Failed)
            {
                yield return lane;
            }
        }

        foreach (var folded in pipeline.Folded)
        {
            if (folded.Build.Status == BuildStatus.Failed)
            {
                yield return folded.Build;
            }
        }
    }

    /// <summary>
    /// The pipeline's runs that may have passed. The head as well, which is the newest tag for a
    /// workflow that only tags run. No lane has: a branch that passed is folded.
    /// </summary>
    static IEnumerable<Build> Settled(PipelineBuilds pipeline)
    {
        if (pipeline.Head is { } head)
        {
            yield return head;
        }

        foreach (var folded in pipeline.Folded)
        {
            yield return folded.Build;
        }
    }
}
