/// <summary>
/// Which passing runs of a pipeline may be of a tag newer than one that failed. A tag is never
/// deleted once its release is out, nor fixed by a push, so a failed one sat red for as long as its
/// run stayed in the history, under the release that replaced it.
/// <para>
/// No service says of a build whether it ran for a tag or a branch, so a run here is one to ask
/// about: a release branch named 2.0 passing says nothing of a 1.7.5 that failed to release.
/// </para>
/// </summary>
static class NewerTags
{
    /// <summary>
    /// The passes to ask about, in the order given, past each one known to be no tag and ending on
    /// the first that is not: one newer tag is enough, and a repository's whole history of releases
    /// would otherwise be asked about for one failure. Those passed over are listed too, so that
    /// their answers are kept rather than asked for again.
    /// </summary>
    public static IEnumerable<Build> Of(IEnumerable<Build> runs, Build failed, ImmutableDictionary<string, BranchVerdict> verdicts)
    {
        foreach (var run in runs)
        {
            if (!MayReplace(run, failed))
            {
                continue;
            }

            yield return run;

            if (BranchVerdicts.FateOf(verdicts, run) is null or BranchFate.Tag or BranchFate.Unknown)
            {
                yield break;
            }
        }
    }

    static bool MayReplace(Build run, Build failed) =>
        run is {Status: BuildStatus.Succeeded, PullRequestNumber: null, Branch: { } name} &&
        name != run.DefaultBranch &&
        run.Ordering > failed.Ordering &&
        failed.Branch is { } failedName &&
        Series(name).SequenceEqual(Series(failedName));

    /// <summary>
    /// What a tag's name starts with, before its version. A repository releasing several packages
    /// tags each by its name, and one of them passing says nothing of another that failed. It also
    /// spares most branches the question, few being named as the releases are.
    /// </summary>
    static CharSpan Series(string name)
    {
        var version = name.AsSpan().IndexOfAnyInRange('0', '9');
        if (version < 0)
        {
            return name;
        }

        return name.AsSpan(0, version);
    }
}
