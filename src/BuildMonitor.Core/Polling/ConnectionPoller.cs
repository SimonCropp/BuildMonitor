/// <summary>
/// The loop for one connection. Each cycle discovers pipelines when due, groups them by what one
/// fetch covers, asks <see cref="PollSchedule"/> which groups are due, fetches those, and applies
/// the result. It never throws out; every failure becomes a health on the connection or on the
/// group it happened to.
/// </summary>
sealed class ConnectionPoller
{
    string connectionId;
    SessionHost host;
    ISecretStore secrets;
    DurationHistory history;
    HttpMessageHandler handler;
    TokenRefresher? refresher;
    Func<DateTimeOffset> clock;
    PollWake wake = new();
    CancelSource stop = new();
    // The pipelines already asked for their recent passes, by pipeline key.
    HashSet<string> seeded = [];
    ETagCache etags = new();
    ProviderMemory providerMemory = new();
    IdentityNames identities;
    DateTimeOffset rotated = DateTimeOffset.MinValue;
    RateBudget budget;
    RequestBucket? bucket;
    long spentRequests;
    double spentCost;
    Task? loop;
    ImmutableArray<Pipeline> discoveredPipelines = [];
    DateTimeOffset discovered = DateTimeOffset.MinValue;
    // What the pipelines above were discovered under: the connection's server, scope and user, the
    // repository and org exclusions, and whether forks are shown. Changing any of them rediscovers
    // at once, or another server's or organization's pipelines would be polled, hidden repositories
    // linger, or shown ones stay missing, until the next rediscovery. See DiscoveryKey.
    string? discoveredUnder;
    // The credential the pipelines were discovered with. Another one, as after the user pastes a new
    // token, may see other pipelines and have other rights, so it is discovered with at once.
    string? discoveredWithSecret;
    // What the credential may do to builds, as asked before the last discovery.
    BuildAccess access;
    int discoveryFailures;
    // The tokens the last probe saw for keys no discovered pipeline is in, as a repository with no
    // workflows yet, and whether one of them has moved since, which brings discovery forward.
    ImmutableDictionary<string, string> outsideActivity = [];
    bool rediscoverSoon;
    ImmutableDictionary<string, GroupMemory> memory = [];
    // Nudges and refreshes arrive from other threads, and a cycle in flight must not lose them.
    ConcurrentDictionary<string, byte> nudges = new();
    int refreshRequested;
    // How many refreshes and nudges have been asked for, and the count the last cycle run at once
    // was run for. See WaitFor.
    int requests;
    int answered = -1;
    DateTimeOffset? pausedUntil;
    // When the rows were first held still, so a menu or a pointer left on one cannot stop the
    // polling for good. Null whenever nothing is holding them.
    DateTimeOffset? heldFrom;
    DateTimeOffset? wakeAt;
    int failures;
    int rateLimits;
    DateTimeOffset probed = DateTimeOffset.MinValue;
    int probeFailures;
    bool probeWorks = true;
    bool probedOnce;
    // The fetch cycles since the last summary line, and the requests sent before them.
    DateTimeOffset? summarized;
    int summaryCycles;
    int summaryGroups;
    long summarySent;
    // The failed branches this connection could not say anything about, and when it tried, so it
    // asks again only after BranchQuestions.UnknownFor. Its own rather than the session's: another
    // connection's credential may see what this one cannot.
    Dictionary<string, DateTimeOffset> unanswered = [];
    int branchFailures;
    DateTimeOffset branchesDue = DateTimeOffset.MinValue;
    // When the pull requests are next polled, and how many polls of them have failed in a row. Their
    // own rather than the connection's: a pull request search that fails leaves the builds right.
    DateTimeOffset pullRequestsDue = DateTimeOffset.MinValue;
    int pullRequestFailures;
    // The same for the code scanning alerts.
    DateTimeOffset codeAlertsDue = DateTimeOffset.MinValue;
    int codeAlertFailures;

    /// <summary>
    /// The time between two polls for code scanning alerts, whether or not anyone can see the
    /// window. A scan runs on a push and otherwise about once a week, taking minutes, so asked as
    /// often as the builds are, nearly every answer would be the last one again, and a user account
    /// costs a request a repository each time.
    /// </summary>
    public static readonly TimeSpan CodeAlertInterval = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The least time between two pull request polls, however short the poll interval. A review
    /// request is news on the scale of minutes, and every poll is a search of every repository.
    /// </summary>
    public static readonly TimeSpan PullRequestFloor = TimeSpan.FromMinutes(1);

    /// <summary>
    /// How often the pull requests are polled while nobody can see the window: hidden, minimized or
    /// locked.
    /// </summary>
    public static readonly TimeSpan PullRequestUnseenInterval = TimeSpan.FromMinutes(5);

    /// <summary>
    /// The most failed branches a cycle asks about, so a first poll of an account with many of them
    /// spreads its questions over a few cycles rather than spending a burst of the quota at once.
    /// </summary>
    public const int BranchesPerCycle = 20;

    /// <summary>
    /// How often the information log summarises a connection's fetch cycles.
    /// </summary>
    public static readonly TimeSpan SummaryEvery = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long the loop sleeps between looks while the rows are held still. Short, so the cycle
    /// the hold kept back runs as soon as it ends rather than after the next due group.
    /// </summary>
    public static readonly TimeSpan HoldPoll = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// The sleep between two cycles that are each due at once with nothing asked for in between,
    /// which is a cycle failing to take back whatever made it due rather than more work arriving.
    /// </summary>
    public static readonly TimeSpan SpinPause = TimeSpan.FromSeconds(1);

    /// <summary>
    /// The longest <see cref="SessionState.HoldsRows"/> holds polling off. A menu is closed by the
    /// click that chooses from it or by the next one anywhere else, and a pointer moves off a chip,
    /// but a window left with either sitting there would otherwise stop the rows, the tray icon and
    /// the failure notifications for as long as the user was away.
    /// </summary>
    public static readonly TimeSpan HoldLimit = TimeSpan.FromSeconds(30);

    /// <summary>
    /// How often the pipeline list is re-read. New pipelines are rare and discovery is the
    /// expensive half of a poll on the providers that need a call per repository.
    /// </summary>
    public static readonly TimeSpan RediscoverAfter = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How soon after the last discovery the pipeline list is re-read once a probe sees activity
    /// outside every discovered pipeline. Without it a repository's first workflow waited out
    /// <see cref="RediscoverAfter"/>, as the probe only nudged groups it already had. The floor
    /// stops a busy repository with no pipelines, or one a filter excludes, re-reading the list on
    /// every probe.
    /// </summary>
    public static readonly TimeSpan RediscoverOnActivityAfter = TimeSpan.FromMinutes(1);

    public const int PerPipeline = 5;

    public ConnectionPoller(string connectionId, SessionHost host, ISecretStore secrets, DurationHistory history, HttpMessageHandler handler, TokenRefresher? refresher, Func<DateTimeOffset>? clock = null, IdentityNames? identities = null)
    {
        this.connectionId = connectionId;
        this.host = host;
        this.secrets = secrets;
        this.history = history;
        this.handler = handler;
        this.refresher = refresher;
        this.clock = clock ?? (() => DateTimeOffset.UtcNow);
        this.identities = identities ?? new();
        budget = new(this.clock);
    }

    /// <summary>
    /// When the next cycle is due, as of the last one.
    /// </summary>
    public DateTimeOffset? WakeAt => wakeAt;

    public void Start(Cancel cancel)
    {
        var linked = CancelSource.CreateLinkedTokenSource(cancel, stop.Token);
        loop = Task.Run(() => Run(linked.Token), Cancel.None);
    }

    /// <summary>
    /// Every group is due on the next cycle. A rate limit pause still has to end first.
    /// </summary>
    public void Refresh() =>
        wake.Ask(
            () =>
            {
                Interlocked.Exchange(ref refreshRequested, 1);
                Interlocked.Increment(ref requests);
            });

    /// <summary>
    /// The pipeline's group is due on the next cycle, and stays on the poll interval for a while,
    /// as after a retry, a cancel, or a push.
    /// </summary>
    public void Nudge(string pipelineId) =>
        wake.Ask(
            () =>
            {
                nudges[pipelineId] = 0;
                Interlocked.Increment(ref requests);
            });

    /// <summary>
    /// Plans again without making anything due, as after a settings change.
    /// </summary>
    public void Wake() =>
        wake.Set();

    public void Stop() =>
        stop.Cancel();

    public Task WaitForExit() =>
        loop ?? Task.CompletedTask;

    /// <summary>
    /// Whether the loop was started and has ended, which short of a stop or the app closing means
    /// something escaped it.
    /// </summary>
    public bool Ended => loop is {IsCompleted: true};

    /// <summary>
    /// What ended the loop, when something did.
    /// </summary>
    public Exception? Fault => loop?.Exception?.GetBaseException();

    /// <summary>
    /// A refresh and one cycle, whatever the schedule or a rate limit pause says. A held row still
    /// holds it back: see <see cref="Held"/>.
    /// </summary>
    public Task<ConnectionHealth> PollOnce(Cancel cancel)
    {
        Interlocked.Exchange(ref refreshRequested, 1);
        return Cycle(true, cancel);
    }

    /// <summary>
    /// One scheduled cycle: only what is due, and nothing during a pause.
    /// </summary>
    public Task<ConnectionHealth> PollDue(Cancel cancel) =>
        Cycle(false, cancel);

    async Task Run(Cancel cancel)
    {
        while (!cancel.IsCancellationRequested)
        {
            try
            {
                await PollDue(cancel);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // Cycle turns what it knows of into a health, but anything else that escaped it ended
                // this loop, held unobserved in its task: the connection kept its last rows and health,
                // looking polled, with nothing polling it until the app was started again.
                var name = host.State.Connection(connectionId)?.Connection.Name ?? connectionId;
                Failed(name, exception);
            }

            if (cancel.IsCancellationRequested)
            {
                return;
            }

            try
            {
                await WaitFor(cancel);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>
    /// How long to sleep: out a pause, whatever arrived; a look at a time while a context menu
    /// holds the cycle back, ahead of the branches that would otherwise sleep out a refresh or
    /// spin on one; until a wake alone when sign in is required, because nothing changes about a
    /// dead token on its own; not at all when a refresh or nudge is waiting; otherwise until the
    /// schedule's next due group.
    /// </summary>
    TimeSpan? Delay()
    {
        var now = clock();
        if (Paused(now) is { } remaining)
        {
            return remaining;
        }

        if (Held(now))
        {
            return HoldPoll;
        }

        if (host.State.Connection(connectionId)?.Health == ConnectionHealth.NeedsAuth &&
            Volatile.Read(ref refreshRequested) == 0)
        {
            return null;
        }

        if (Volatile.Read(ref refreshRequested) == 1 ||
            !nudges.IsEmpty)
        {
            return TimeSpan.Zero;
        }

        if (wakeAt is { } at)
        {
            return Max(at - now, TimeSpan.Zero);
        }

        return RediscoverAfter;
    }

    /// <summary>
    /// Sleeps out <see cref="Delay"/>, or until woken. A wake that arrived during the cycle has
    /// already been planned for, so it is drained first, and the delay is read only after. Read
    /// before, a refresh landing between the two had its flag missed by the delay and its wake
    /// drained, and waited out the whole schedule instead of polling at once.
    /// </summary>
    async Task WaitFor(Cancel cancel)
    {
        wake.Drain();

        // Refresh and Nudge set their flag before they wake, so one arriving after the drain is
        // either seen here or left waiting to end the sleep.
        var delay = Delay();
        if (delay is null)
        {
            await wake.Wait(cancel);
            return;
        }

        if (delay.Value <= TimeSpan.Zero)
        {
            var asked = Volatile.Read(ref requests);
            if (asked != answered)
            {
                answered = asked;
                return;
            }

            // Nothing has been asked since the last cycle that ran at once, so that one left whatever
            // made this delay nothing as it found it, and the next would too. Every such way found
            // was a loop that never awaited, holding a pool thread and a core until the app ended: a
            // refresh of a connection with no credential left the flag up, and a rediscovery put off
            // by debt left the wake in the past. A pause here does not hold up a real request, which
            // counts itself in requests first and then wakes the sleep.
            delay = SpinPause;
        }

        using var timeout = CancelSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(delay.Value);
        try
        {
            await wake.Wait(timeout.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            // The delay elapsed.
        }
    }

    async Task<ConnectionHealth> Cycle(bool ignorePause, Cancel cancel)
    {
        var connection = host.State.Connection(connectionId)?.Connection;
        if (connection is null)
        {
            return ConnectionHealth.Error;
        }

        if (!ignorePause &&
            Paused(clock()) is not null)
        {
            return Health();
        }

        if (Held(clock()))
        {
            return Health();
        }

        // Taken before anything can return, or a refresh asked of a connection with no credential
        // stayed asked for, and every sleep after it was none.
        var everything = Interlocked.Exchange(ref refreshRequested, 0) == 1;
        try
        {
            // In here, so an unknown provider or a secret store that cannot be read, as a keychain
            // that is locked or a key the user profile no longer opens, fails the cycle rather than
            // the loop.
            var provider = Providers.Get(connection.ProviderId);
            var secret = secrets.Read(SecretKeys.Token(connection.Id));
            if (secret is null)
            {
                // Nothing can be fetched for them, and a sign in, which stores a credential,
                // refreshes every group.
                nudges.Clear();
                Set(ConnectionHealth.NeedsAuth, "No credential stored");
                return ConnectionHealth.NeedsAuth;
            }

            // Only a first poll or a refresh shows progress; a scheduled cycle every few seconds
            // would make the header flicker.
            var visible = everything || Health() == ConnectionHealth.Unpolled;
            if (visible)
            {
                host.Mutate(_ => MonitorSession.SetHealth(_, connectionId, ConnectionHealth.Polling));
            }

            AuthException refused;
            try
            {
                return await Fetch(provider, connection, secret, everything, visible, ignorePause, cancel);
            }
            catch (AuthException exception)
            {
                refused = exception;
            }

            // Out of the catch above, whose siblings never see what its own block throws: a refresh
            // that timed out, or a rate limit on the second fetch, escaped the cycle and ended the loop.
            if (refresher is not null &&
                await refresher.TryRefresh(connection, cancel) &&
                secrets.Read(SecretKeys.Token(connection.Id)) is { } refreshed)
            {
                try
                {
                    return await Fetch(provider, connection, refreshed, everything, visible, ignorePause, cancel);
                }
                catch (AuthException again)
                {
                    refused = again;
                }
            }

            wakeAt = null;
            Set(ConnectionHealth.NeedsAuth, refused.Message);
            return ConnectionHealth.NeedsAuth;
        }
        catch (RateLimitException exception)
        {
            Limited(exception);
            return ConnectionHealth.RateLimited;
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            return ConnectionHealth.Error;
        }
        catch (Exception exception)
        {
            return Failed(connection.Name, exception);
        }
    }

    /// <summary>
    /// A cycle that failed as a whole: an error on the connection, tried again after a backoff.
    /// </summary>
    ConnectionHealth Failed(string name, Exception exception)
    {
        failures++;
        Log.Warning(exception, "Polling {Connection} failed", name);
        wakeAt = clock() + Backoff.Next(Interval(host.State.Settings), failures);
        Set(ConnectionHealth.Error, exception.Message);
        return ConnectionHealth.Error;
    }

    async Task<ConnectionHealth> Fetch(IProvider provider, Connection connection, string secret, bool everything, bool visible, bool ignorePause, Cancel cancel)
    {
        var context = Providers.Context(connection, secret, handler, etags, budget) with
        {
            Progress = visible ? progress => host.Mutate(_ => MonitorSession.SetProgress(_, connectionId, progress)) : _ => { },
            ShowForksAndCollaborations = host.State.Settings.ShowForksAndCollaborations,
            Filters = host.State.Settings.Filters,
            Since = HistoryCutoff.Of(clock(), host.State.Settings.HistoryDays),
            Memory = providerMemory,
            Identities = identities
        };
        var descriptor = provider.Descriptor;
        var now = clock();
        Rotate(descriptor, now);

        var (rediscovered, accessChanged) = await Discover(provider, context, connection, secret, everything, now, cancel);
        context = context with
        {
            Access = access
        };
        // Every group, so no row keeps offering what the connection may no longer do, or keeps
        // hiding what it now may, until its group comes due.
        everything |= accessChanged;
        var state = host.State;
        var pipelines = discoveredPipelines.Where(_ => !Filters.ExcludesPipeline(state.Settings.Filters, _)).ToImmutableArray();
        var groups = PollGroup.Of(descriptor.FetchUnit, pipelines);
        Remember(descriptor, groups, now);
        // The probe and each group's own requests report no progress: the header counts groups.
        var quiet = context with
        {
            Progress = _ => { }
        };
        await Probe(provider, quiet, descriptor, groups, rediscovered, now, cancel);
        var plan = PollSchedule.Plan(Input(descriptor, groups, state, everything, ignorePause, now));
        bucket = plan.Bucket;
        var halted = 0;
        var results = await Concurrently.Settle(
            plan.Fetch,
            descriptor.FetchConcurrency,
            async (group, token) =>
            {
                // After a rate limit or a refused token the rest would only be refused too.
                if (Volatile.Read(ref halted) == 1)
                {
                    return null;
                }

                try
                {
                    return await provider.FetchBuilds(quiet, group.Pipelines, PerPipeline, token);
                }
                catch (Exception exception) when (exception is RateLimitException or AuthException { Status: HttpStatusCode.Unauthorized })
                {
                    Interlocked.Exchange(ref halted, 1);
                    throw;
                }
            },
            cancel,
            visible ? context.Progress : null);

        var fetched = ImmutableHashSet.CreateBuilder<string>();
        var firstFetch = ImmutableHashSet.CreateBuilder<string>();
        var builds = new List<Build>();
        RateLimitException? rateLimit = null;
        AuthException? unauthorized = null;
        var attempted = 0;
        var forbidden = 0;
        for (var index = 0; index < plan.Fetch.Length; index++)
        {
            var group = plan.Fetch[index];
            var (value, exception) = results[index];
            if (value is null &&
                exception is null)
            {
                continue;
            }

            attempted++;
            var previous = memory.GetValueOrDefault(group.Key) ?? GroupMemory.New;
            switch (exception)
            {
                case null:
                    foreach (var pipeline in group.Pipelines)
                    {
                        fetched.Add(pipeline.Id);
                        if (!previous.FetchedPipelines.Contains(pipeline.Id))
                        {
                            firstFetch.Add(pipeline.Id);
                        }
                    }

                    builds.AddRange(value!);
                    memory = memory.SetItem(group.Key, previous with
                    {
                        LastAttempt = now,
                        Failures = 0,
                        Error = null,
                        FetchedPipelines = previous.FetchedPipelines.Union(group.Pipelines.Select(_ => _.Id))
                    });
                    break;
                case RateLimitException limit:
                    rateLimit ??= limit;
                    break;
                case AuthException { Status: HttpStatusCode.Unauthorized } refused:
                    unauthorized ??= refused;
                    break;
                default:
                    if (exception is AuthException)
                    {
                        forbidden++;
                    }

                    // A connection-wide fetch (Octopus, GitLab) has an empty key, which read as "Fetching  of".
                    if (group.Key.Length == 0)
                    {
                        Log.Warning(exception, "Fetching {Connection} failed", connection.Name);
                    }
                    else
                    {
                        Log.Warning(exception, "Fetching {Group} of {Connection} failed", group.Key, connection.Name);
                    }
                    memory = memory.SetItem(group.Key, previous with
                    {
                        LastAttempt = now,
                        Failures = previous.Failures + 1,
                        Error = exception.Message
                    });
                    break;
            }
        }

        RecordDurations(builds);
        await SeedDurations(provider, quiet, builds, cancel);
        failures = 0;
        var (health, error, retryAfter, partial) = await Health(connection, groups, rateLimit, unauthorized, attempted, forbidden, fetched.Count, cancel);
        var outcome = new FetchOutcome(pipelines, fetched.ToImmutable(), firstFetch.ToImmutable(), [..builds], health, error, retryAfter, access, partial)
        {
            BlockedBy = provider.BlockedBy(context)
        };
        var current = host.State;
        // The same instance until a run is recorded, so a reference comparison finds a new median.
        var medians = history.Medians();
        if (visible ||
            !ReferenceEquals(medians, current.Medians) ||
            MonitorSession.FetchChanges(current, connectionId, outcome, clock()))
        {
            await MutateLifting((state, now) => MonitorSession.ApplyMedians(MonitorSession.ApplyFetch(state, connectionId, outcome, now), medians));
        }
        else if (fetched.Count > 0 &&
                 !current.Hidden)
        {
            // Only while the window shows the footer that counts from it. Hidden, even this built the
            // screen again for the tray, and the next cycle after showing it moves it anyway.
            host.Mutate(_ => MonitorSession.Polled(_, connectionId, clock()));
        }

        // Not while the credential is refused or the quota is spent, where every question would be too.
        if (health is ConnectionHealth.Ok or ConnectionHealth.Error)
        {
            await AskBranches(provider, quiet, connection, cancel);
            await PollPullRequests(provider, quiet, connection, everything, cancel);
            await PollCodeAlerts(provider, quiet, connection, everything, cancel);
        }

        Spend(descriptor);
        var after = clock();
        var next = PollSchedule.Plan(Input(descriptor, groups, host.State, false, false, after)).WakeAt;
        wakeAt = health switch
        {
            ConnectionHealth.NeedsAuth => null,
            ConnectionHealth.RateLimited => retryAfter,
            _ when unauthorized is not null => after,
            _ => Earliest(Earliest(Earliest(Earliest(RediscoverAt(), next), NextProbe(descriptor)), NextPullRequests(descriptor)), NextCodeAlerts(descriptor))
        };

        if (plan.Fetch.Length > 0)
        {
            LogCycle(connection, plan, attempted, groups.Length, after);
            // A line per group, and built before Log.Debug could check the level, so every cycle
            // formatted the whole table to throw it away.
            if (Log.IsEnabled(LogEventLevel.Debug))
            {
                // With the wake this cycle chose, not the plan's own: the plan was made before the
                // fetch, so every group it fetched was still due and its wake was a moment away.
                var chosen = plan with
                {
                    WakeAt = wakeAt
                };
                Log.Debug("{Connection} schedule\n{Plan}", connection.Name, PollSchedule.Describe(chosen, now));
            }
        }

        return health;
    }

    /// <summary>
    /// Each cycle goes to the debug log, and the information log gets a summary of them every
    /// <see cref="SummaryEvery"/>. A line a cycle was one every few seconds for a connection of many
    /// quiet groups, most fetching one or two, and buried the warnings in the log a user sends with
    /// an issue. The first cycle is summarised at once, and a cycle the quota deferred groups in is
    /// logged as it happens: a quota running short is worth seeing when it did.
    /// </summary>
    void LogCycle(Connection connection, SchedulePlan plan, int attempted, int groups, DateTimeOffset now)
    {
        var remaining = budget.State.Remaining;
        var sent = budget.SentCount;
        Log.Debug(
            "{Connection}: fetched {Attempted} of {Groups} groups, {Deferred} deferred, {Requests} requests sent, {Remaining} of the limit left",
            connection.Name,
            attempted,
            groups,
            plan.Deferred.Length,
            sent,
            remaining);
        if (plan.Deferred.Length > 0)
        {
            Log.Information(
                "{Connection}: the request quota deferred {Deferred} of {Groups} groups",
                connection.Name,
                plan.Deferred.Length,
                groups);
        }

        summaryCycles++;
        summaryGroups += attempted;
        if (summarized is { } since &&
            now - since < SummaryEvery)
        {
            return;
        }

        var cycles = summaryCycles == 1 ? "1 cycle" : $"{summaryCycles} cycles";
        var limit = remaining is { } left ? $", {left} of the limit left" : "";
        Log.Information(
            "{Connection}: fetched {Fetched} groups of {Groups} in {Cycles}, {Requests} requests{Limit}",
            connection.Name,
            summaryGroups,
            groups,
            cycles,
            sent - summarySent,
            limit);
        summarized = now;
        summaryCycles = 0;
        summaryGroups = 0;
        summarySent = sent;
    }

    /// <summary>
    /// Asks the provider what changed, and nudges the groups whose token moved. It runs at most
    /// every probe interval, and not in a cycle that just rediscovered, which read the same thing.
    /// The first probe only records. A probe that fails only puts off the next probe, because the
    /// schedule still fetches every group in time; a rate limit or a refused token is the
    /// connection's problem and goes up.
    /// </summary>
    async Task Probe(IProvider provider, ProviderContext context, ProviderDescriptor descriptor, ImmutableArray<PollGroup> groups, bool rediscovered, DateTimeOffset now, Cancel cancel)
    {
        if (NextProbe(descriptor) is not { } due ||
            due > now)
        {
            return;
        }

        probed = now;
        if (rediscovered)
        {
            // Discovery has just read the same listing, so this counts as the probe's turn. Left
            // unset, the first probe would be due in the year 1 and every wake time with it.
            return;
        }
        var previous = memory
            .Where(_ => _.Value.SeenActivity is not null)
            .ToImmutableDictionary(
                _ => _.Key,
                _ => _.Value.SeenActivity!);
        ImmutableDictionary<string, string>? activity;
        try
        {
            activity = await provider.RecentActivity(context, groups, previous, cancel);
            probeFailures = 0;
        }
        catch (Exception exception) when (exception is not (RateLimitException or AuthException { Status: HttpStatusCode.Unauthorized } or OperationCanceledException))
        {
            probeFailures++;
            Log.Warning(exception, "Probing {Connection} for activity failed", context.Connection.Name);
            return;
        }

        if (activity is null)
        {
            probeWorks = false;
            return;
        }

        foreach (var (key, token) in activity)
        {
            if (!memory.TryGetValue(key, out var group) ||
                group.SeenActivity == token)
            {
                continue;
            }

            var news = probedOnce && group.LastAttempt is not null;
            memory = memory.SetItem(key, group with
            {
                SeenActivity = token,
                NudgedAt = news ? now : group.NudgedAt
            });
        }

        var discoveredKeys = discoveredPipelines
            .Select(_ => PollGroup.KeyOf(descriptor.FetchUnit, _))
            .ToHashSet();
        var outside = activity
            .Where(_ => !discoveredKeys.Contains(_.Key))
            .ToImmutableDictionary();
        var moved = outside
            .Where(_ => outsideActivity.GetValueOrDefault(_.Key) != _.Value)
            .Select(_ => _.Key)
            .ToList();
        if (probedOnce &&
            moved.Count > 0)
        {
            rediscoverSoon = true;
            Log.Debug("{Connection}: activity in {Keys}, outside every pipeline, so discovering again", context.Connection.Name, moved);
        }

        outsideActivity = outside;
        probedOnce = true;
    }

    /// <summary>
    /// When the pipeline list is next re-read: <see cref="RediscoverAfter"/> after the last time, or
    /// <see cref="RediscoverOnActivityAfter"/> once a probe has seen activity outside every pipeline.
    /// </summary>
    DateTimeOffset RediscoverAt()
    {
        if (rediscoverSoon)
        {
            return discovered + RediscoverOnActivityAfter;
        }

        return discovered + RediscoverAfter;
    }

    /// <summary>
    /// Asks the service, where it holds repositories, what became of the failed branches it can
    /// answer for, whichever connection built them: an AppVeyor build of a GitHub repository is
    /// asked of the GitHub connection. Its own requests, on its own credential and quota, so the
    /// token is only ever sent where it is already sent. Nothing is asked while the quota is spent.
    /// <para>
    /// An answer it cannot give, a pull request it cannot see or a 403 from a token without the
    /// rights, is an answer that it cannot say rather than a failure, and is not asked again for a
    /// while. Anything else backs the questions off without touching the connection's health: the
    /// rows are still right, only a failure that could have folded stays up.
    /// </para>
    /// </summary>
    async Task AskBranches(IProvider provider, ProviderContext context, Connection connection, Cancel cancel)
    {
        var now = clock();
        if (!provider.Descriptor.HostsRepositories ||
            bucket is { Tokens: < 0 } ||
            now < branchesDue)
        {
            return;
        }

        foreach (var key in unanswered.Where(_ => now - _.Value >= BranchQuestions.UnknownFor).Select(_ => _.Key).ToList())
        {
            unanswered.Remove(key);
        }

        var state = host.State;
        var questions = BranchQuestions.Of(RowProjection.Pipelines(state), state.Verdicts, connection, unanswered, now)
            .Take(BranchesPerCycle)
            .ToList();
        if (questions.Count == 0)
        {
            return;
        }

        var answers = await Concurrently.Settle(questions, Concurrently.Limit, (question, token) => provider.FateOf(context, question, token), cancel);
        var verdicts = new List<KeyValuePair<string, BranchVerdict>>();
        Exception? failure = null;
        for (var index = 0; index < questions.Count; index++)
        {
            var (fate, exception) = answers[index];
            if (exception is AuthException { Status: HttpStatusCode.Forbidden })
            {
                fate = BranchFate.Unknown;
            }
            else if (exception is not null)
            {
                failure ??= exception;
                continue;
            }

            var key = questions[index].Key;
            if (fate == BranchFate.Unknown)
            {
                unanswered[key] = now;
            }

            verdicts.Add(new(key, new(fate, now)));
        }

        if (failure is null)
        {
            branchFailures = 0;
        }
        else
        {
            branchFailures++;
            branchesDue = now + Backoff.Next(TimeSpan.FromMinutes(1), branchFailures);
            Log.Warning(failure, "Asking {Connection} what became of failed branches failed", connection.Name);
        }

        if (verdicts.Count > 0)
        {
            host.Mutate(_ => MonitorSession.ApplyVerdicts(_, verdicts, clock()));
        }
    }

    /// <summary>
    /// Polls the pull requests waiting on the user, where the service lists them and the option is
    /// on: when due, or at once on a refresh. On its own cadence rather than a group's, every poll
    /// interval but no sooner than <see cref="PullRequestFloor"/>, and every
    /// <see cref="PullRequestUnseenInterval"/> while nobody can see the window.
    /// <para>
    /// A failure of any kind, a rate limit included, backs the pull requests off alone and keeps
    /// those the last poll found. Thrown up to the cycle, a search refused for its own limit would
    /// pause the builds of the whole connection, which were fine. While the request quota is in
    /// debt it waits rather than spending more, and a refused token is the builds' to report.
    /// </para>
    /// </summary>
    async Task PollPullRequests(IProvider provider, ProviderContext context, Connection connection, bool everything, Cancel cancel)
    {
        var now = clock();
        var state = host.State;
        if (!provider.Descriptor.ListsPullRequests ||
            !state.Settings.ShowPullRequests)
        {
            // So turning the option on polls them at once.
            pullRequestsDue = DateTimeOffset.MinValue;
            return;
        }

        if (!everything &&
            now < pullRequestsDue)
        {
            return;
        }

        var interval = PullRequestInterval(state);
        if (bucket is {Tokens: < 0})
        {
            // Put off rather than left due, or the wake time would sit in the past and the loop
            // would cycle without pause until the debt was paid.
            pullRequestsDue = now + PullRequestFloor;
            return;
        }

        // A refresh asks for others' too, which otherwise wait out their own slower interval.
        if (everything)
        {
            context.Memory.Remove(OtherPullRequests.MemoryKey);
        }

        IReadOnlyList<PullRequest> pullRequests;
        try
        {
            pullRequests = await provider.FetchPullRequests(
                context with
                {
                    WatchedRepos = PullRequestList.Watched(state, connection.Id)
                },
                cancel);
        }
        catch (Exception exception) when (!cancel.IsCancellationRequested)
        {
            pullRequestFailures++;
            var wait = Backoff.Next(interval, pullRequestFailures);
            if (exception is RateLimitException {RetryAfter: { } retryAfter})
            {
                wait = Max(wait, retryAfter);
            }

            pullRequestsDue = now + wait;
            Log.Warning(exception, "Polling {Connection} for pull requests failed", connection.Name);
            host.Mutate(_ => MonitorSession.PullRequestsFailed(_, connectionId, exception.Message));
            return;
        }

        pullRequestFailures = 0;
        pullRequestsDue = now + interval;
        await MutateLifting((state, _) => MonitorSession.ApplyPullRequests(state, connectionId, pullRequests));
    }

    /// <summary>
    /// Polls the open code scanning alerts, where the service lists them and the option is on: every
    /// <see cref="CodeAlertInterval"/>, or at once on a refresh. A failure backs them off alone and
    /// keeps those the last poll found, and a quota in debt is waited out, both for the reasons
    /// <see cref="PollPullRequests"/> does. A failure is tried again sooner than the interval, or one
    /// dropped request at the start would leave the list empty for half an hour.
    /// </summary>
    async Task PollCodeAlerts(IProvider provider, ProviderContext context, Connection connection, bool everything, Cancel cancel)
    {
        var now = clock();
        if (!provider.Descriptor.ListsCodeAlerts ||
            !host.State.Settings.ShowCodeAlerts)
        {
            // So turning the option on polls them at once.
            codeAlertsDue = DateTimeOffset.MinValue;
            return;
        }

        if (!everything &&
            now < codeAlertsDue)
        {
            return;
        }

        if (bucket is {Tokens: < 0})
        {
            // Put off rather than left due, as the pull requests are.
            codeAlertsDue = now + PullRequestFloor;
            return;
        }

        IReadOnlyList<CodeAlert> alerts;
        try
        {
            alerts = await provider.FetchCodeAlerts(context, cancel);
        }
        catch (Exception exception) when (!cancel.IsCancellationRequested)
        {
            codeAlertFailures++;
            var wait = Backoff.Next(PullRequestFloor, codeAlertFailures);
            if (exception is RateLimitException {RetryAfter: { } retryAfter})
            {
                wait = Max(wait, retryAfter);
            }

            codeAlertsDue = now + wait;
            Log.Warning(exception, "Polling {Connection} for code scanning alerts failed", connection.Name);
            host.Mutate(_ => MonitorSession.CodeAlertsFailed(_, connectionId, exception.Message));
            return;
        }

        codeAlertFailures = 0;
        codeAlertsDue = now + CodeAlertInterval;
        host.Mutate(_ => MonitorSession.ApplyCodeAlerts(_, connectionId, alerts));
    }

    /// <summary>
    /// Applies a poll and, where it ended deferrals, logs why and saves the settings without them.
    /// Nothing else would save them: the poll changed them, not the user, so a restart would bring
    /// back what had ended.
    /// </summary>
    Task MutateLifting(Func<SessionState, DateTimeOffset, SessionState> apply)
    {
        (ImmutableArray<Deferral> Before, SessionState After, DateTimeOffset At)? lifted = null;
        host.Mutate(_ =>
        {
            var now = clock();
            var next = apply(_, now);
            if (next.Settings.Deferrals != _.Settings.Deferrals)
            {
                lifted = (_.Settings.Deferrals, next, now);
                // Queued inside the mutation, which is what orders it among the saves the applier
                // asks for from inside its own: handed over once this had returned, these settings
                // could follow a save of newer ones, and put back what the options had just changed.
                SettingsHelper.Queue(next.Settings);
            }

            return next;
        });
        if (lifted is { } ended)
        {
            DeferralLog.Changed(ended.Before, ended.After.Settings.Deferrals, ended.After.Builds, ended.After.PullRequests, ended.At);
            return SaveLifted();
        }

        return Task.CompletedTask;
    }

    static TimeSpan PullRequestInterval(SessionState state)
    {
        var interval = Max(Interval(state.Settings), PullRequestFloor);
        if (state.Unseen)
        {
            return Max(interval, PullRequestUnseenInterval);
        }

        return interval;
    }

    /// <summary>
    /// When the pull requests are next polled, or null where they are not polled at all.
    /// </summary>
    DateTimeOffset? NextPullRequests(ProviderDescriptor descriptor)
    {
        if (!descriptor.ListsPullRequests ||
            !host.State.Settings.ShowPullRequests)
        {
            return null;
        }

        return pullRequestsDue;
    }

    /// <summary>
    /// When the code scanning alerts are next polled, or null where they are not polled at all.
    /// </summary>
    DateTimeOffset? NextCodeAlerts(ProviderDescriptor descriptor)
    {
        if (!descriptor.ListsCodeAlerts ||
            !host.State.Settings.ShowCodeAlerts)
        {
            return null;
        }

        return codeAlertsDue;
    }

    /// <summary>
    /// When the next probe is due. No sooner than <see cref="PollSchedule.LockedInterval"/> while the
    /// session is locked: a probe that sees activity nudges its group, which is fetched at once, so
    /// probing on the poll interval would fetch every busy group about as often as if nothing were
    /// locked.
    /// </summary>
    DateTimeOffset? NextProbe(ProviderDescriptor descriptor)
    {
        if (!probeWorks)
        {
            return null;
        }

        var state = host.State;
        var interval = Interval(state.Settings);
        var every = descriptor.ProbeInterval ?? interval;
        if (state.Locked is not null)
        {
            every = Max(every, Max(PollSchedule.DefaultIdleCap, interval));
        }

        return probed + Backoff.Next(every, probeFailures);
    }

    static DateTimeOffset Earliest(DateTimeOffset at, DateTimeOffset? other)
    {
        if (other is { } candidate &&
            candidate < at)
        {
            return candidate;
        }

        return at;
    }

    /// <summary>
    /// Re-reads the pipeline list when due, or at once with another credential, after asking what
    /// the credential may do, which a provider's discovery can narrow per pipeline. A failure keeps
    /// the list already known and tries again after a backoff; only with nothing known yet does it
    /// fail the cycle. Says whether it discovered, and whether the answer about the credential changed.
    /// <para>
    /// A refresh re-reads it too while an organization keeps the sign in out. Granting access is done
    /// on the service's own page, so nothing here hears of it, and a refresh straight after would leave
    /// the warning up, and the builds missing, for up to <see cref="RediscoverAfter"/>.
    /// </para>
    /// </summary>
    async Task<(bool Rediscovered, bool AccessChanged)> Discover(IProvider provider, ProviderContext context, Connection connection, string secret, bool everything, DateTimeOffset now, Cancel cancel)
    {
        // Never discovered, rather than none found: a connection whose account has no pipelines yet
        // found none every time, and so listed its repositories again on every cycle.
        var known = discovered != DateTimeOffset.MinValue;
        var under = DiscoveryKey(connection, context);
        var due = !known ||
                  now >= RediscoverAt() ||
                  (everything && provider.BlockedBy(context).Length > 0) ||
                  discoveredUnder != under ||
                  discoveredWithSecret != secret;
        if (!due)
        {
            return (false, false);
        }

        if (known &&
            bucket is { } spent &&
            PollSchedule.Effective(provider.Descriptor.Quota, budget.State) is { } quota &&
            spent.Refill(quota, now) is {Tokens: < 0} owing)
        {
            // Put off to the next token rather than left due, or the wake time would sit in the
            // past and the loop would cycle without pause until the debt was paid.
            discovered += owing.NextToken(quota) - RediscoverAt();
            return (false, false);
        }

        // Whether this discovery succeeds or not, or a failing one would skip its backoff.
        rediscoverSoon = false;

        var before = access;
        access = await Access(provider, context, connection, secret, cancel);
        var changed = access != before;
        if (changed)
        {
            Log.Information("{Connection} build access: {Access}", connection.Name, access);
        }

        // Set whether discovery succeeds or not, or a failing one would be retried every cycle
        // rather than after its backoff.
        discoveredWithSecret = secret;
        discoveredUnder = under;
        try
        {
            discoveredPipelines = [
                ..await provider.DiscoverPipelines(
                    context with
                    {
                        Access = access
                    },
                    cancel)];
            discovered = now;
            discoveryFailures = 0;
            return (true, changed);
        }
        catch (Exception exception) when (known &&
                                          exception is not (AuthException or RateLimitException or OperationCanceledException))
        {
            discoveryFailures++;
            discovered = now - RediscoverAfter + Backoff.Next(TimeSpan.FromMinutes(1), discoveryFailures);
            Log.Warning(exception, "Discovering {Connection} failed; keeping the pipelines already known", connection.Name);
            return (false, changed);
        }
    }

    /// <summary>
    /// What discovery depends on beyond the credential: the connection's service, server, scope and
    /// user, the repository and org exclusions, which a provider applies while it lists, and whether
    /// forks are shown. Editing a connection to another organization or server only woke the loop,
    /// which went on polling the pipelines it had until the next rediscovery, up to
    /// <see cref="RediscoverAfter"/> later, and a repository whose exclusion was removed stayed
    /// missing as long.
    /// </summary>
    static string DiscoveryKey(Connection connection, ProviderContext context)
    {
        string[] parts =
        [
            connection.ProviderId,
            connection.Server ?? "",
            connection.User ?? "",
            context.ShowForksAndCollaborations.ToString(),
            .. connection.Scope.OrderBy(_ => _.Key, StringComparer.Ordinal).Select(_ => $"{_.Key}={_.Value}"),
            .. context.Filters.Where(_ => _.Target is FilterTarget.Repo or FilterTarget.Org).Select(_ => $"{_.Kind} {_.Target} {_.Text}")
        ];
        return string.Join('\n', parts);
    }

    /// <summary>
    /// Asks the provider what the credential may do. A failure keeps the answer already known for
    /// the same credential, as a flicker to unknown would offer for a cycle what the connection may
    /// not do, and drops one about another credential. A rate limit or a refused token is the
    /// connection's problem and goes up.
    /// </summary>
    async Task<BuildAccess> Access(IProvider provider, ProviderContext context, Connection connection, string secret, Cancel cancel)
    {
        try
        {
            return await provider.Access(context, cancel);
        }
        catch (Exception exception) when (exception is not (RateLimitException or AuthException { Status: HttpStatusCode.Unauthorized }) &&
                                          !cancel.IsCancellationRequested)
        {
            Log.Warning(exception, "Asking what {Connection} may do to builds failed", connection.Name);
            if (discoveredWithSecret == secret)
            {
                return access;
            }

            return BuildAccess.Unknown;
        }
    }

    /// <summary>
    /// Keeps memory for the groups that exist now, and stamps the groups of nudged pipelines.
    /// </summary>
    void Remember(ProviderDescriptor descriptor, ImmutableArray<PollGroup> groups, DateTimeOffset now)
    {
        var next = ImmutableDictionary.CreateBuilder<string, GroupMemory>();
        foreach (var group in groups)
        {
            next[group.Key] = memory.GetValueOrDefault(group.Key) ?? GroupMemory.New;
        }

        foreach (var pipelineId in nudges.Keys)
        {
            nudges.TryRemove(pipelineId, out _);
            var pipeline = groups.SelectMany(_ => _.Pipelines).FirstOrDefault(_ => _.Id == pipelineId);
            if (pipeline is null)
            {
                continue;
            }

            var key = PollGroup.KeyOf(descriptor.FetchUnit, pipeline);
            next[key] = next[key] with
            {
                NudgedAt = now
            };
        }

        memory = next.ToImmutable();
    }

    ScheduleInput Input(ProviderDescriptor descriptor, ImmutableArray<PollGroup> groups, SessionState state, bool everything, bool ignorePause, DateTimeOffset now)
    {
        var settings = state.Settings;
        var interval = Interval(settings);
        return new(
            connectionId,
            descriptor.Quota,
            descriptor.IdleCap,
            groups,
            memory,
            Filters.Apply(settings.Filters, state.Builds.Where(_ => _.ConnectionId == connectionId)),
            history.Ranges(),
            interval,
            Min(TimeSpan.FromSeconds(Math.Max(5, settings.RunningPollIntervalSeconds)), interval),
            budget.State,
            ignorePause ? null : PausedUntil(),
            bucket,
            everything,
            now,
            state.Locked is not null);
    }

    /// <summary>
    /// Some groups failing, while the rest polled, is an Error marked partial: one lookup failing
    /// out of 184 otherwise raised Attention over a pipeline failing on main, and the icon said only
    /// that the network had blinked.
    /// </summary>
    async Task<(ConnectionHealth Health, string? Error, DateTimeOffset? RetryAfter, bool Partial)> Health(
        Connection connection,
        ImmutableArray<PollGroup> groups,
        RateLimitException? rateLimit,
        AuthException? unauthorized,
        int attempted,
        int forbidden,
        int fetched,
        Cancel cancel)
    {
        if (rateLimit is not null)
        {
            return (ConnectionHealth.RateLimited, rateLimit.Message, Limited(rateLimit, apply: false), false);
        }

        if (fetched > 0)
        {
            rateLimits = 0;
        }

        if (unauthorized is not null &&
            !(refresher is not null && await refresher.TryRefresh(connection, cancel)))
        {
            return (ConnectionHealth.NeedsAuth, unauthorized.Message, null, false);
        }

        var failing = groups
            .Select(_ => memory.GetValueOrDefault(_.Key))
            .Where(_ => _ is { Failures: > 0 })
            .Select(_ => _!.Error)
            .ToList();
        if (attempted > 0 &&
            forbidden == attempted &&
            fetched == 0 &&
            failing.Count == groups.Length)
        {
            return (ConnectionHealth.NeedsAuth, failing[0], null, false);
        }

        if (failing.Count == 0)
        {
            return (ConnectionHealth.Ok, null, null, false);
        }

        var error = groups.Length == 1 ? failing[0] : $"{failing.Count} of {groups.Length} failed: {failing[0]}";
        return (ConnectionHealth.Error, error, null, failing.Count < groups.Length);
    }

    /// <summary>
    /// A service that names no time gets a minute, doubling while it keeps refusing, as GitHub
    /// asks of a client that hits its secondary limits.
    /// </summary>
    DateTimeOffset Limited(RateLimitException exception, bool apply = true)
    {
        rateLimits++;
        var until = clock() + (exception.RetryAfter ?? Backoff.Next(TimeSpan.FromMinutes(1), rateLimits));
        pausedUntil = until;
        wakeAt = until;
        if (apply)
        {
            Set(ConnectionHealth.RateLimited, exception.Message, until);
        }

        return until;
    }

    /// <summary>
    /// Charges the request bucket what the cycle actually cost, discovery included.
    /// </summary>
    void Spend(ProviderDescriptor descriptor)
    {
        var sent = budget.SentCount;
        var cost = budget.CostTotal;
        if (descriptor.Quota is { } quota &&
            bucket is { } current)
        {
            bucket = current.Spend(quota.ChargeByCost ? cost - spentCost : sent - spentRequests);
        }

        spentRequests = sent;
        spentCost = cost;
    }

    /// <summary>
    /// ETag entries used to be dropped at each discovery unless requested since the one before.
    /// A group in backoff, under rate pressure or on a long idle cap can go longer than that, and
    /// losing its ETag turns a free 304 into a counted 200 exactly when the budget is short. So the
    /// cache rotates on the clock, slower than the longest interval a group can have.
    /// </summary>
    void Rotate(ProviderDescriptor descriptor, DateTimeOffset now)
    {
        if (rotated == DateTimeOffset.MinValue)
        {
            rotated = now;
            return;
        }

        var longest = Max(Backoff.Max, descriptor.IdleCap ?? PollSchedule.DefaultIdleCap);
        var retention = Max(TimeSpan.FromMinutes(30), longest * 3);
        if (now - rotated >= retention)
        {
            etags.Rotate();
            rotated = now;
        }
    }

    DateTimeOffset? PausedUntil()
    {
        var asked = budget.State.PausedUntil;
        if (pausedUntil is { } limited &&
            (asked is null || limited > asked))
        {
            return limited;
        }

        return asked;
    }

    /// <summary>
    /// Whether <see cref="SessionState.HoldsRows"/> holds this cycle back: an open context menu, or
    /// a pointer on a row's button. A poll re-sorts the rows, which would move the one the user is
    /// reading or aiming at, and a menu whose row moved closes rather than let the next click land
    /// on another build. Nothing is lost by waiting: every group stays due and the refresh flag is
    /// still set, so the cycle runs as soon as the hold ends. Held no longer than
    /// <see cref="HoldLimit"/>, after which a poll lands as it did before.
    /// </summary>
    bool Held(DateTimeOffset now)
    {
        if (!host.State.HoldsRows)
        {
            heldFrom = null;
            return false;
        }

        if (heldFrom is not { } from)
        {
            heldFrom = now;
            return true;
        }

        return now - from < HoldLimit;
    }

    TimeSpan? Paused(DateTimeOffset now)
    {
        if (PausedUntil() is { } until &&
            until > now)
        {
            return until - now;
        }

        return null;
    }

    ConnectionHealth Health() =>
        host.State.Connection(connectionId)?.Health ?? ConnectionHealth.Error;

    static TimeSpan Interval(Settings settings) =>
        TimeSpan.FromSeconds(Math.Max(5, settings.PollIntervalSeconds));

    /// <summary>
    /// Saves the deferrals a fetch ended. Only in memory, one ended by a fix came back with the next
    /// start and hid that pipeline's next break, which is news.
    /// </summary>
    static async Task SaveLifted()
    {
        try
        {
            await SettingsHelper.Flush();
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Saving the deferrals a poll ended failed");
        }
    }

    /// <summary>
    /// Every finished successful run is recorded once, which the history keeps track of across
    /// restarts. Its own timestamps say how long it took; no state about what was running last time
    /// is needed.
    /// </summary>
    void RecordDurations(IReadOnlyList<Build> builds)
    {
        foreach (var build in builds)
        {
            if (build.Status != BuildStatus.Succeeded ||
                build.Started is null ||
                build.Finished is null)
            {
                continue;
            }

            Record(build, build.Finished.Value - build.Started.Value);
        }
    }

    /// <summary>
    /// Asks the service for the recent passes of each running pipeline with no recorded duration,
    /// once a session per pipeline. The history only learns from passes the poller sees finish, so
    /// a new pipeline that had not yet passed while watched ran with no bar. Asked once whatever the
    /// answer: a pipeline that has never passed would otherwise cost a request every poll. Asked
    /// together, as the groups are fetched: one at a time, a first poll of an account with a few
    /// dozen pipelines running and none recorded waited out a request each before it showed any.
    /// </summary>
    async Task SeedDurations(IProvider provider, ProviderContext context, List<Build> builds, Cancel cancel)
    {
        var keys = builds
            .Where(_ => _.Status == BuildStatus.Running)
            .Select(_ => _.PipelineKey)
            .Distinct()
            .Where(_ => history.Median(_) is null && seeded.Add(_))
            .ToHashSet();
        if (keys.Count == 0)
        {
            return;
        }

        var pipelines = discoveredPipelines
            .Where(_ => keys.Contains($"{connectionId}/{_.Id}"))
            .ToList();
        var results = await Concurrently.Settle(pipelines, provider.Descriptor.FetchConcurrency, Successes, cancel);
        for (var index = 0; index < pipelines.Count; index++)
        {
            var (successes, exception) = results[index];
            if (exception is not null)
            {
                Log.Warning(exception, "Seeding the durations of {Pipeline} failed", $"{connectionId}/{pipelines[index].Id}");
                continue;
            }

            // Oldest first, as the history keeps the last it was given.
            RecordDurations(successes!.Reverse().ToList());
        }

        async Task<IReadOnlyList<Build>> Successes(Pipeline pipeline, Cancel token)
        {
            try
            {
                return await provider.RecentSuccesses(context, pipeline, token);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                Log.Warning(exception, "Seeding the durations of {Pipeline} failed", $"{connectionId}/{pipeline.Id}");
                return [];
            }
        }
    }

    /// <summary>
    /// Hands the run to the history with its keys written on the stack, which become strings only
    /// for a run the history has not recorded: most were recorded by an earlier poll.
    /// </summary>
    void Record(Build build, TimeSpan duration)
    {
        var keyLength = build.ConnectionId.Length + build.PipelineId.Length + 1;
        var pipelineKey = keyLength <= 256 ? stackalloc char[keyLength] : new char[keyLength];
        pipelineKey.TryWrite($"{build.ConnectionId}/{build.PipelineId}", out _);
        var runLength = build.RunNumber.Length + build.ProviderRef.Length + 1;
        var run = runLength <= 256 ? stackalloc char[runLength] : new char[runLength];
        run.TryWrite($"{build.RunNumber}/{build.ProviderRef}", out _);
        history.Record(pipelineKey, run, duration);
    }

    void Set(ConnectionHealth health, string? error, DateTimeOffset? retryAfter = null) =>
        host.Mutate(_ => MonitorSession.SetHealth(_, connectionId, health, error, retryAfter));

    static TimeSpan Max(TimeSpan left, TimeSpan right)
    {
        if (left > right)
        {
            return left;
        }

        return right;
    }

    static TimeSpan Min(TimeSpan left, TimeSpan right)
    {
        if (left < right)
        {
            return left;
        }

        return right;
    }
}
