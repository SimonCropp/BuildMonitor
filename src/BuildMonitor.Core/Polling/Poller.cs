/// <summary>
/// One <see cref="ConnectionPoller"/> per connection, kept in step with the settings. Every
/// result lands in the <see cref="SessionHost"/>; nothing here holds state of its own beyond
/// which loops are running.
/// </summary>
sealed class Poller(
    SessionHost host,
    ISecretStore secrets,
    DurationHistory history,
    HttpMessageHandler handler,
    TokenRefresher? refresher = null,
    Func<DateTimeOffset>? clock = null)
    : IAsyncDisposable
{
    ConcurrentDictionary<string, ConnectionPoller> pollers = new();
    CancelSource cancel = new();
    // One for every connection: a name learnt from one service names the rows of another that was
    // handed only the id. See IdentityNames.
    IdentityNames identities = new();

    public void Start() =>
        Sync(host.State.Settings);

    /// <summary>
    /// Starts a loop for every connection that has none and stops the ones that are gone.
    /// Called after every save, so the options page is the only thing that decides what runs.
    /// </summary>
    public void Sync(Settings settings)
    {
        var wanted = settings.Connections.Select(_ => _.Id).ToHashSet();
        foreach (var (id, poller) in pollers)
        {
            if (!wanted.Contains(id))
            {
                pollers.TryRemove(id, out _);
                poller.Stop();
            }
        }

        foreach (var connection in settings.Connections)
        {
            if (pollers.TryGetValue(connection.Id, out var existing))
            {
                if (!existing.Ended ||
                    cancel.IsCancellationRequested)
                {
                    // A changed interval or filter applies from the next plan, not after the current
                    // sleep, and a change to what discovery depends on, such as the server or the
                    // scope, rediscovers in that cycle.
                    existing.Wake();
                    continue;
                }

                // Its loop ended without being stopped, which only something it could not handle
                // does. Woken, it heard nothing, and the connection kept its last rows unpolled
                // until the app was started again.
                Log.Warning(existing.Fault, "Polling {Connection} had stopped; starting it again", connection.Name);
                pollers.TryRemove(new(connection.Id, existing));
            }

            var poller = new ConnectionPoller(connection.Id, host, secrets, history, handler, refresher, clock, identities);
            if (pollers.TryAdd(connection.Id, poller))
            {
                poller.Start(cancel.Token);
            }
        }
    }

    public void Refresh(string? connectionId)
    {
        if (connectionId is null)
        {
            foreach (var poller in pollers.Values)
            {
                poller.Refresh();
            }

            return;
        }

        if (pollers.TryGetValue(connectionId, out var one))
        {
            one.Refresh();
        }
    }

    /// <summary>
    /// After a retry, a cancel or a push only that build's group needs fetching, soon and for a
    /// few minutes after; a refresh would fetch every group for one change. A poller that never
    /// started, as in some tests, has nothing to nudge.
    /// </summary>
    public void Nudge(Build build)
    {
        if (pollers.TryGetValue(build.ConnectionId, out var poller))
        {
            poller.Nudge(build.PipelineId);
        }
    }

    public ProviderContext Context(Connection connection, string? token = null) =>
        Providers.Context(connection, token ?? secrets.Read(SecretKeys.Token(connection.Id)), handler);

    public async Task Retry(Build build, Cancel token)
    {
        await SignedIn(build.ConnectionId, token, (provider, context) => provider.Retry(context, build, token));
        Nudge(build);
    }

    public async Task Cancel(Build build, Cancel token)
    {
        await SignedIn(build.ConnectionId, token, (provider, context) => provider.Cancel(context, build, token));
        Nudge(build);
    }

    public async Task RunNext(Build build, Cancel token)
    {
        await SignedIn(build.ConnectionId, token, (provider, context) => provider.RunNext(context, build, token));
        Nudge(build);
    }

    public Task<string> FetchLog(Build build, Cancel token) =>
        SignedIn(build.ConnectionId, token, (provider, context) => provider.FetchLog(context, build, token));

    public Task<PullRequestComments> FetchComments(PullRequest pullRequest, Cancel token) =>
        SignedIn(pullRequest.ConnectionId, token, (provider, context) => provider.FetchComments(context, pullRequest, token));

    /// <summary>
    /// Runs <paramref name="work"/> against the provider and a context for the build's connection.
    /// Collecting artifacts is a listing and then a download each, and one context for all of them
    /// costs one client rather than one per file.
    /// </summary>
    public Task<T> WithProvider<T>(Build build, Func<IProvider, ProviderContext, Task<T>> work) =>
        SignedIn(build.ConnectionId, CancellationToken.None, work);

    /// <summary>
    /// <see cref="WithProvider{T}"/> for work that answers nothing, so a caller that only writes
    /// files does not have to invent a return value for it.
    /// </summary>
    public Task WithProvider(Build build, Func<IProvider, ProviderContext, Task> work) =>
        SignedIn(build.ConnectionId, CancellationToken.None, work);

    /// <summary>
    /// Runs <paramref name="work"/> for a connection, and once more after refreshing its
    /// sign in when the service refuses the credential, as a poll cycle does. A retry, a cancel or a
    /// log read never refreshed: an OAuth token that had expired since the last cycle failed each
    /// of them, worded as a missing permission, until the next poll happened to refresh it.
    /// </summary>
    async Task<T> SignedIn<T>(string connectionId, Cancel cancel, Func<IProvider, ProviderContext, Task<T>> work)
    {
        var connection = Connection(connectionId);
        var provider = Providers.Get(connection.ProviderId);
        try
        {
            return await work(provider, Context(connection));
        }
        catch (AuthException exception) when (exception.Status == HttpStatusCode.Unauthorized &&
                                              refresher is { } signIn)
        {
            if (!await TryRefresh(signIn, connection, cancel))
            {
                throw;
            }
        }

        return await work(provider, Context(connection));
    }

    Task SignedIn(string connectionId, Cancel cancel, Func<IProvider, ProviderContext, Task> work) =>
        SignedIn(
            connectionId,
            cancel,
            async (provider, context) =>
            {
                await work(provider, context);
                return true;
            });

    /// <summary>
    /// A refresh that cannot be made, as one timing out, leaves the refusal it was for to be
    /// reported, which says to sign in again, rather than an error about the token endpoint.
    /// </summary>
    static async Task<bool> TryRefresh(TokenRefresher refresher, Connection connection, Cancel cancel)
    {
        try
        {
            return await refresher.TryRefresh(connection, cancel);
        }
        catch (Exception exception) when (!cancel.IsCancellationRequested)
        {
            Log.Warning(exception, "Refreshing the sign in of {Connection} failed", connection.Name);
            return false;
        }
    }

    /// <summary>
    /// What the build's service is called, for a message that has to say which of them could not
    /// be asked for something.
    /// </summary>
    public ProviderDescriptor Descriptor(Build build) =>
        ProviderDescriptors.Get(Connection(build.ConnectionId).ProviderId);

    public Task<ConnectionTest> Test(Connection connection, string? token, Cancel cancelToken) =>
        Providers.Get(connection.ProviderId).Test(Context(connection, token), cancelToken);

    Connection Connection(string id) =>
        host.State.Connection(id)?.Connection ??
        throw new InvalidOperationException($"No connection {id}");

    public async ValueTask DisposeAsync()
    {
        await cancel.CancelAsync();
        foreach (var poller in pollers.Values)
        {
            await poller.WaitForExit();
        }

        cancel.Dispose();
    }
}
