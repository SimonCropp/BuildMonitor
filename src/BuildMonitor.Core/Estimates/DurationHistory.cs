/// <summary>
/// The durations of the last few successful runs per pipeline, which is what the estimate for a
/// provider with no estimate of its own is derived from. Kept small on purpose: ten runs is
/// enough for a median and old runs describe a pipeline that has since changed.
/// </summary>
sealed class DurationHistory
{
    const int keep = 10;

    /// <summary>
    /// How many recorded runs each pipeline remembers. More than <see cref="keep"/>, so a run whose
    /// duration has been trimmed away, but which a page still shows, is not recorded over again.
    /// </summary>
    const int remember = keep * 2;

    Lock gate = new();
    Dictionary<string, List<double>> seconds;
    // The runs recorded, per pipeline, oldest first, and saved with the durations. The poller sees
    // a passed run on every poll until it leaves the page, and remembered only for as long as the
    // process ran which runs it had recorded, so each start recorded the runs still on every page
    // again: a pipeline watched across a few restarts held the same run several times over, and
    // its estimate was that one run.
    Dictionary<string, List<string>> runs;
    // What Medians and Ranges last made, until a run is recorded. A connection's loop reads the
    // ranges twice a cycle and the medians with every fetch it applies, and made each again from
    // every pipeline's runs, though a run is only recorded when a build is first seen to pass.
    ImmutableDictionary<string, TimeSpan>? medians;
    ImmutableDictionary<string, DurationRange>? ranges;

    public DurationHistory() :
        this(new(), new())
    {
    }

    DurationHistory(Dictionary<string, List<double>> seconds, Dictionary<string, List<string>> runs)
    {
        this.seconds = seconds;
        this.runs = runs;
    }

    public void Record(string pipelineKey, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return;
        }

        lock (gate)
        {
            Add(pipelineKey, duration);
        }
    }

    /// <summary>
    /// Records the run's duration unless the run has been recorded before, and says whether it was.
    /// Taken as spans, which become strings only for a run that is new: most runs a poll sees were
    /// recorded by an earlier one, and building the keys to find that out cost every finished run
    /// two strings a poll.
    /// </summary>
    public bool Record(CharSpan pipelineKey, CharSpan run, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return false;
        }

        lock (gate)
        {
            if (runs.GetAlternateLookup<CharSpan>().TryGetValue(pipelineKey, out var key, out var seen))
            {
                foreach (var each in seen)
                {
                    if (run.SequenceEqual(each))
                    {
                        return false;
                    }
                }
            }
            else
            {
                key = pipelineKey.ToString();
                seen = [];
                runs[key] = seen;
            }

            seen.Add(run.ToString());
            if (seen.Count > remember)
            {
                seen.RemoveRange(0, seen.Count - remember);
            }

            Add(key, duration);
            return true;
        }
    }

    void Add(string pipelineKey, TimeSpan duration)
    {
        if (!seconds.TryGetValue(pipelineKey, out var list))
        {
            list = [];
            seconds[pipelineKey] = list;
        }

        list.Add(duration.TotalSeconds);
        if (list.Count > keep)
        {
            list.RemoveRange(0, list.Count - keep);
        }

        medians = null;
        ranges = null;
    }

    public TimeSpan? Median(string pipelineKey)
    {
        lock (gate)
        {
            if (seconds.TryGetValue(pipelineKey, out var list))
            {
                return MedianOf(list);
            }

            return null;
        }
    }

    public ImmutableDictionary<string, TimeSpan> Medians()
    {
        lock (gate)
        {
            if (medians is not null)
            {
                return medians;
            }

            var builder = ImmutableDictionary.CreateBuilder<string, TimeSpan>();
            foreach (var (key, list) in seconds)
            {
                if (MedianOf(list) is { } median)
                {
                    builder[key] = median;
                }
            }

            medians = builder.ToImmutable();
            return medians;
        }
    }

    /// <summary>
    /// The fastest and slowest recent run of each pipeline, which the poller aims its running
    /// interval between.
    /// </summary>
    public ImmutableDictionary<string, DurationRange> Ranges()
    {
        lock (gate)
        {
            if (ranges is not null)
            {
                return ranges;
            }

            var builder = ImmutableDictionary.CreateBuilder<string, DurationRange>();
            foreach (var (key, list) in seconds)
            {
                if (list.Count > 0)
                {
                    var min = TimeSpan.FromSeconds(list.Min());
                    var max = TimeSpan.FromSeconds(list.Max());
                    builder[key] = new(min, max);
                }
            }

            ranges = builder.ToImmutable();
            return ranges;
        }
    }

    static TimeSpan? MedianOf(List<double> list)
    {
        if (list.Count == 0)
        {
            return null;
        }

        // Sorted on the stack: a poll takes every pipeline's median while the window is open, and a
        // sorted copy of each list was several allocations a pipeline. A loaded history is only
        // trimmed to keep once its pipeline runs again, so a list can be longer.
        var sorted = list.Count <= 64 ? stackalloc double[list.Count] : new double[list.Count];
        list.CopyTo(sorted);
        sorted.Sort();
        var middle = sorted.Length / 2;
        var median = sorted.Length % 2 == 0
            ? (sorted[middle - 1] + sorted[middle]) / 2
            : sorted[middle];
        return TimeSpan.FromSeconds(median);
    }

    public static DurationHistory Load(string path)
    {
        if (!File.Exists(path))
        {
            return new();
        }

        try
        {
            var json = File.ReadAllBytes(path);
            var file = JsonSerializer.Deserialize(json, HistoryContext.Default.HistoryFile);
            if (file?.Durations is { } durations)
            {
                return new(durations, file.Runs ?? new());
            }

            // Written before the runs were kept, as the durations alone, which every run on a page
            // then records once more.
            var read = JsonSerializer.Deserialize(json, HistoryContext.Default.DictionaryStringListDouble);
            return new(read ?? new(), new());
        }
        catch (JsonException)
        {
            // A corrupt history only costs estimates until the pipelines have run again.
            return new();
        }
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] json;
        lock (gate)
        {
            json = JsonSerializer.SerializeToUtf8Bytes(new(seconds, runs), HistoryContext.Default.HistoryFile);
        }

        var temp = $"{path}.tmp";
        File.WriteAllBytes(temp, json);
        File.Move(temp, path, true);
    }
}
