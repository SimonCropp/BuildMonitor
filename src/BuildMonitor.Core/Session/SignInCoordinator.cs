/// <summary>
/// Runs a browser or device sign in off the render loop and reports back into the state.
/// One flow at a time: starting another cancels the first, and a result that arrives for a flow
/// the user left is dropped by the transition's flow id check. A flow the user left is cancelled by
/// the applier, and checked once more before its token is stored, since the token is written
/// outside the state, where no flow id check reaches, and taken back out if the editor has gone
/// by the time it is told.
/// </summary>
sealed class SignInCoordinator(SessionHost host, ISecretStore secrets, HttpMessageHandler handler)
{
    CancelSource? current;
    Guid currentFlow;

    public void Start(Connection connection, AuthMethod method, Guid flowId)
    {
        Abandon(currentFlow);
        var cancel = new CancelSource();
        current = cancel;
        currentFlow = flowId;
        _ = Task.Run(() => Run(connection, method, flowId, cancel.Token), Cancel.None);
    }

    public void Abandon(Guid flowId)
    {
        if (flowId == currentFlow &&
            current is { } running)
        {
            running.Cancel();
            current = null;
        }
    }

    async Task Run(Connection connection, AuthMethod method, Guid flowId, Cancel cancel)
    {
        var descriptor = ProviderDescriptors.Get(connection.ProviderId);
        var client = OAuthClients.For(connection);
        if (client is null)
        {
            Fail(flowId, $"No OAuth application is registered for {descriptor.Name}. Enter an application id, or use a {descriptor.TokenLabel.ToLowerInvariant()}.");
            return;
        }

        if (method == AuthMethod.Browser &&
            client is {ProviderId: "github", ClientSecret: null} &&
            connection.ClientId is null)
        {
            Fail(flowId, "GitHub's browser sign in needs a client secret. Use the device flow instead.");
            return;
        }

        try
        {
            var result = method == AuthMethod.Device
                ? await OAuthFlows.Device(
                    client,
                    (code, url) => host.Mutate(_ => MonitorSession.SignInProgress(_, flowId, code, url)),
                    handler,
                    cancel)
                : await OAuthFlows.Browser(client, LinkLauncher.OpenUrl, handler, connection.CallbackPort ?? 0, cancel);
            if (cancel.IsCancellationRequested)
            {
                return;
            }

            if (!result.Ok)
            {
                // The provider's own words go to the log, since the page gets the explained version
                // and Entra's AADSTS text carries the correlation id a support request needs.
                Log.Warning("Sign in to {Provider} failed: {Error}", descriptor.Name, result.Error);
                Fail(flowId, SignInHelp.Explain(descriptor, result));
                return;
            }

            // The browser or the device code can take minutes, in which the user can back out, or
            // open another page over this one from the tray's menu. Written regardless, the token
            // replaced the credential of a connection the user had stopped signing in again.
            if (!LiveSignIn.Is(host.State, flowId))
            {
                return;
            }

            // Asked as the flow that got the token, so the token goes on the wire as a sign in's.
            // Before the token is stored, not after: the server takes as long as it likes to say,
            // and a Cancel in that time left the token stored by a sign in the page called
            // cancelled, over the connection's own credential or under a draft's id for good.
            var who = await WhoAmI(connection with
            {
                Auth = method
            }, result.AccessToken!, cancel);
            if (!LiveSignIn.Is(host.State, flowId))
            {
                return;
            }

            var token = SecretKeys.Token(connection.Id);
            var refresh = SecretKeys.Refresh(connection.Id);
            var held = (Token: secrets.Read(token), Refresh: secrets.Read(refresh));
            secrets.Write(token, result.AccessToken!);
            Put(refresh, result.RefreshToken);
            // Left between that check and the store, which no check outside the state can rule
            // out: the editor never said signed in, so what was stored goes back as it was.
            if (!Complete(flowId, who))
            {
                Put(token, held.Token);
                Put(refresh, held.Refresh);
            }
        }
        // Only the cancel this flow was given is the user leaving: a request's own deadline is a
        // failure, and swallowed with the rest it left the page waiting on a flow that had ended.
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Sign in failed");
            Fail(flowId, exception.Message);
        }
    }

    async Task<string?> WhoAmI(Connection connection, string token, Cancel cancel)
    {
        try
        {
            var test = await Providers.Get(connection.ProviderId).Test(Providers.Context(connection, token, handler), cancel);
            const string prefix = "Signed in as ";
            if (test.Ok &&
                test.Message.StartsWith(prefix, StringComparison.Ordinal))
            {
                return test.Message[prefix.Length..];
            }

            return null;
        }
        // The token is good whether or not the server says whose it is, so one slow or unwilling to
        // say leaves the sign in done with no name, rather than failed with a token in hand.
        catch (Exception exception) when (exception is HttpRequestException or AuthException or RateLimitException or TimeoutException ||
                                          (exception is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            return null;
        }
    }

    /// <summary>
    /// Whether the editor took the sign in, which it does only while it is still the one waiting
    /// on this flow.
    /// </summary>
    bool Complete(Guid flowId, string? who)
    {
        var taken = false;
        host.Mutate(_ =>
        {
            var next = MonitorSession.SignInCompleted(_, flowId, who);
            taken = !ReferenceEquals(next, _);
            return next;
        });
        return taken;
    }

    void Put(string key, string? value)
    {
        if (value is null)
        {
            secrets.Delete(key);
            return;
        }

        secrets.Write(key, value);
    }

    void Fail(Guid flowId, string error) =>
        host.Mutate(_ => MonitorSession.SignInFailed(_, flowId, error));
}
