/// <summary>
/// How long a build is expected to take. The provider's own number wins when it has one;
/// otherwise the median of the pipeline's recent successful runs.
/// </summary>
static class Estimator
{
    public static TimeSpan? Estimate(Build build, ImmutableDictionary<string, TimeSpan> medians)
    {
        if (build.Estimate?.Duration is { } duration)
        {
            return duration;
        }

        if (medians.TryGetValue(build.PipelineKey, out var median))
        {
            return median;
        }

        return null;
    }

    /// <summary>
    /// What the number beside a running build's bar was worked out from, for a row that wants to
    /// say so. Takes the cases in the order <see cref="Progress"/> does, and the estimate from
    /// <see cref="Estimate"/>, so the answer cannot drift from the number it describes: taken as
    /// any provider number at all, a percent with no time left beside it, which the row counts up
    /// from the start, was described as a countdown from the service's estimate.
    /// </summary>
    public static EstimateSource Source(Build build, ImmutableDictionary<string, TimeSpan> medians)
    {
        if (build.Estimate?.Remaining is not null)
        {
            return EstimateSource.Provider;
        }

        if (build.Estimate?.Percent is not null)
        {
            return EstimateSource.Percent;
        }

        if (Estimate(build, medians) is not { } estimate ||
            estimate <= TimeSpan.Zero)
        {
            return EstimateSource.None;
        }

        if (build.Estimate?.Duration is not null)
        {
            return EstimateSource.Provider;
        }

        return EstimateSource.History;
    }

    /// <summary>
    /// The stretch of its run in which a build is expected to finish. The provider's own duration
    /// wins, as it does for <see cref="Estimate"/>, from three quarters of it to all of it, since one
    /// number says nothing of how runs vary; otherwise the fastest to the slowest of the pipeline's
    /// recent successful runs.
    /// </summary>
    public static DurationRange? Window(Build build, ImmutableDictionary<string, DurationRange> ranges)
    {
        if (build.Estimate?.Duration is { } duration)
        {
            return new(duration * 0.75, duration);
        }

        if (ranges.TryGetValue(build.PipelineKey, out var range))
        {
            return range;
        }

        return null;
    }
}
