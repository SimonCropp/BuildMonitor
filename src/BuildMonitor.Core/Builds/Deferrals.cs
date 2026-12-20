/// <summary>
/// The one rule about what a <see cref="Deferral"/> hides and when it ends. Of the builds, only a
/// failed one is hidden: a deferred pipeline that is running again is worth watching, and one that
/// passed has nothing left to put off. A pull request is hidden until someone pushes to it, comments
/// on it or reviews it, which is news rather than what was put off.
/// </summary>
static class Deferrals
{
    public static readonly ImmutableArray<int> Days = [1, 3, 7];

    public static bool Hides(ImmutableArray<Deferral> deferrals, Build build)
    {
        if (build.Status != BuildStatus.Failed)
        {
            return false;
        }

        foreach (var deferral in deferrals)
        {
            if (build.HasKey(deferral.Key))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a deferral of <paramref name="pullRequest"/> stands with nothing new on it. Checked
    /// here as well as by <see cref="Quiet"/> lifting the deferral, so the row is back with the poll
    /// that brought the news, whichever way the state got there.
    /// </summary>
    public static bool HidesPullRequest(ImmutableArray<Deferral> deferrals, PullRequest pullRequest)
    {
        foreach (var deferral in deferrals)
        {
            if (Of(deferral, pullRequest) &&
                !Moved(deferral, pullRequest))
            {
                return true;
            }
        }

        return false;
    }

    static bool Of(Deferral deferral, PullRequest pullRequest) =>
        string.Equals(deferral.Key, pullRequest.Url, StringComparison.OrdinalIgnoreCase);

    static bool Moved(Deferral deferral, PullRequest pullRequest) =>
        deferral.Activity is { } activity &&
        pullRequest.Modified > activity;

    /// <summary>
    /// The pull request whose activity since ends <paramref name="deferral"/>: pushed to, commented
    /// on or reviewed after it was deferred. Null while nothing new is on it, and for a build's.
    /// </summary>
    public static PullRequest? Active(Deferral deferral, ImmutableArray<PullRequest> pullRequests)
    {
        foreach (var pullRequest in pullRequests)
        {
            if (Of(deferral, pullRequest) &&
                Moved(deferral, pullRequest))
            {
                return pullRequest;
            }
        }

        return null;
    }

    /// <summary>
    /// The deferrals left once those of a pull request with activity since are ended: what a poll
    /// of the pull requests can end, which has no time to tell a due one by. The same array when
    /// nothing ended, as <see cref="Standing"/> returns.
    /// </summary>
    public static ImmutableArray<Deferral> Quiet(ImmutableArray<Deferral> deferrals, ImmutableArray<PullRequest> pullRequests)
    {
        if (deferrals.Length == 0)
        {
            return deferrals;
        }

        var kept = deferrals.RemoveAll(_ => Active(_, pullRequests) is not null);
        if (kept.Length == deferrals.Length)
        {
            return deferrals;
        }

        return kept;
    }

    /// <summary>
    /// The deferrals still standing: not yet due, not of a pipeline whose latest run on the branch
    /// has since passed, and not of a pull request with activity since. A fix ends one early, as a
    /// deferral kept past it would hide the next break of that pipeline, which is news rather than
    /// the failure that was put off. The same array when nothing ended, so the settings, and every
    /// projection cached against them, stay the same instance.
    /// </summary>
    public static ImmutableArray<Deferral> Standing(ImmutableArray<Deferral> deferrals, ImmutableArray<Build> builds, ImmutableArray<PullRequest> pullRequests, DateTimeOffset now)
    {
        if (deferrals.Length == 0)
        {
            return deferrals;
        }

        var kept = deferrals.RemoveAll(_ => _.Until <= now || Passed(_, builds) is not null || Active(_, pullRequests) is not null);
        if (kept.Length == deferrals.Length)
        {
            return deferrals;
        }

        return kept;
    }

    /// <summary>
    /// The run that ends <paramref name="deferral"/> early: the latest of its pipeline on its
    /// branch, where that one passed. Null while the latest still fails, or is running again.
    /// </summary>
    public static Build? Passed(Deferral deferral, ImmutableArray<Build> builds)
    {
        Build? latest = null;
        foreach (var build in builds)
        {
            if (!build.HasKey(deferral.Key))
            {
                continue;
            }

            if (latest is null ||
                (build.Ordering ?? DateTimeOffset.MinValue) > (latest.Ordering ?? DateTimeOffset.MinValue))
            {
                latest = build;
            }
        }

        if (latest?.Status == BuildStatus.Succeeded)
        {
            return latest;
        }

        return null;
    }

    /// <summary>
    /// What the menu item for <paramref name="days"/> says.
    /// </summary>
    public static string Label(int days) =>
        $"Defer {Span(days)}";

    public static string Span(int days)
    {
        if (days == 1)
        {
            return "1 day";
        }

        return $"{days} days";
    }

    /// <summary>
    /// How long is left, rounded up, as the filters page says it: a deferral due in an hour is not
    /// "0 days left".
    /// </summary>
    public static string Remaining(Deferral deferral, DateTimeOffset now)
    {
        var left = deferral.Until - now;
        if (left <= TimeSpan.Zero)
        {
            return "due";
        }

        if (left < TimeSpan.FromDays(1))
        {
            var hours = (int) Math.Ceiling(left.TotalHours);
            if (hours == 1)
            {
                return "1 hour left";
            }

            return $"{hours} hours left";
        }

        var days = (int) Math.Ceiling(left.TotalDays);
        if (days == 1)
        {
            return "1 day left";
        }

        return $"{days} days left";
    }
}
