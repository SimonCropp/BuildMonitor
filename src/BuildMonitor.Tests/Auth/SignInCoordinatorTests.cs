public class SignInCoordinatorTests
{
    [Test]
    public async Task ADeviceSignInToGitLabAsksWhoItIsWithABearerToken()
    {
        // In PRIVATE-TOKEN, GitLab looks the token up only as an access token and refuses it.
        var connection = new Connection
        {
            Id = "gl",
            ProviderId = "gitlab",
            Name = "GitLab",
            Auth = AuthMethod.Device
        };
        var flowId = Guid.NewGuid();
        var editing = MonitorSession.OpenAddConnection(Fixtures.Connected(), connection.Id);
        var host = new SessionHost(MonitorSession.BeginSignIn(editing, connection, AuthMethod.Device, flowId));
        var secrets = new MemorySecretStore();
        var handler = new FakeHttpHandler()
            .Map("POST", "https://gitlab.com/oauth/authorize_device", """{"device_code":"device","user_code":"ABCD-1234","verification_uri":"https://gitlab.com/oauth/device","expires_in":900,"interval":1}""")
            .Map("POST", "https://gitlab.com/oauth/token", """{"access_token":"signed-in","refresh_token":"refresh","token_type":"Bearer"}""")
            .Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""")
            .Get("https://gitlab.com/api/v4/projects?membership=true&min_access_level=20&simple=true&archived=false&order_by=last_activity_at&per_page=100", "[]");

        new SignInCoordinator(host, secrets, handler).Start(connection, AuthMethod.Device, flowId);
        await WaitFor(() => host.State.SignIn is null);

        await Assert.That(Fixtures.ConnectionForm(host.State).Message).IsEqualTo("Signed in as simon.");
        await Assert.That(secrets.Read(SecretKeys.Token(connection.Id))).IsEqualTo("signed-in");
        var asked = handler.RequestHeaders[handler.Requests.IndexOf("GET https://gitlab.com/api/v4/user")];
        await Assert.That(asked.Authorization?.ToString()).IsEqualTo("Bearer signed-in");
        await Assert.That(asked.Contains("PRIVATE-TOKEN")).IsFalse();
    }

    /// <summary>
    /// The user went to the options while the device code was being entered. The token the flow
    /// gets after that is not stored: it would replace the credential of a connection the user
    /// stopped signing in again, where no flow id check in the state reaches.
    /// </summary>
    [Test]
    public async Task AFlowTheUserLeftStoresNoToken()
    {
        var connection = new Connection
        {
            Id = "gl",
            ProviderId = "gitlab",
            Name = "GitLab",
            Auth = AuthMethod.Device
        };
        var flowId = Guid.NewGuid();
        var editing = MonitorSession.OpenEditConnection(
            MonitorSession.AddConnection(Fixtures.Connected(), connection),
            connection.Id);
        var left = MonitorSession.OpenOptions(MonitorSession.BeginSignIn(editing, connection, AuthMethod.Device, flowId));
        var host = new SessionHost(left);
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(connection.Id), "the user's own");
        var handler = new FakeHttpHandler()
            .Map("POST", "https://gitlab.com/oauth/authorize_device", """{"device_code":"device","user_code":"ABCD-1234","verification_uri":"https://gitlab.com/oauth/device","expires_in":900,"interval":1}""")
            .Map("POST", "https://gitlab.com/oauth/token", """{"access_token":"signed-in","refresh_token":"refresh","token_type":"Bearer"}""")
            .Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""");

        new SignInCoordinator(host, secrets, handler).Start(connection, AuthMethod.Device, flowId);
        await WaitFor(() => Asked(handler, "POST https://gitlab.com/oauth/token"));
        await Task.Delay(500);

        await Assert.That(secrets.Read(SecretKeys.Token(connection.Id))).IsEqualTo("the user's own");
        await Assert.That(secrets.Read(SecretKeys.Refresh(connection.Id))).IsNull();
        await Assert.That(Asked(handler, "GET https://gitlab.com/api/v4/user")).IsFalse();
        await Assert.That(host.State).IsSameReferenceAs(left);
    }

    /// <summary>
    /// Cancel clicked while the server was being asked who the token is for, which can take as
    /// long as the server likes. The token was stored before the question, so the page said the
    /// sign in was cancelled over a credential it had already replaced.
    /// </summary>
    [Test]
    public async Task LeavingWhileTheServerSaysWhoStoresNoToken()
    {
        var (connection, flowId, host) = SigningInAgain();
        var secrets = new MemorySecretStore();
        secrets.Write(SecretKeys.Token(connection.Id), "the user's own");
        var handler = GitLab();
        handler.Arrived = _ =>
        {
            if (_ == "GET https://gitlab.com/api/v4/user")
            {
                host.Mutate(MonitorSession.CancelSignIn);
            }
        };

        new SignInCoordinator(host, secrets, handler).Start(connection, AuthMethod.Device, flowId);
        await WaitFor(() => Asked(handler, "GET https://gitlab.com/api/v4/user"));
        await Task.Delay(500);

        await Assert.That(secrets.Read(SecretKeys.Token(connection.Id))).IsEqualTo("the user's own");
        await Assert.That(secrets.Read(SecretKeys.Refresh(connection.Id))).IsNull();
        await Assert.That(Fixtures.ConnectionForm(host.State).Message).IsNull();
    }

    /// <summary>
    /// Left in the moment between the last check and the store, which nothing outside the state
    /// can rule out: the editor is never told, so the store goes back to what it held.
    /// </summary>
    [Test]
    public async Task LeavingAsTheTokenIsStoredPutsBackWhatWasThere()
    {
        var (connection, flowId, host) = SigningInAgain();
        var held = new MemorySecretStore();
        held.Write(SecretKeys.Token(connection.Id), "the user's own");
        held.Write(SecretKeys.Refresh(connection.Id), "the user's refresh");
        var secrets = new LeavingStore(held, () => host.Mutate(MonitorSession.CancelSignIn));

        new SignInCoordinator(host, secrets, GitLab()).Start(connection, AuthMethod.Device, flowId);
        await WaitFor(() => secrets.Left &&
                            held.Read(SecretKeys.Token(connection.Id)) == "the user's own" &&
                            held.Read(SecretKeys.Refresh(connection.Id)) == "the user's refresh");

        await Assert.That(Fixtures.ConnectionForm(host.State).Message).IsNull();
    }

    /// <summary>
    /// A GitLab connection already saved, signing in again by device code.
    /// </summary>
    static (Connection Connection, Guid FlowId, SessionHost Host) SigningInAgain()
    {
        var connection = new Connection
        {
            Id = "gl",
            ProviderId = "gitlab",
            Name = "GitLab",
            Auth = AuthMethod.Device
        };
        var flowId = Guid.NewGuid();
        var editing = MonitorSession.OpenEditConnection(
            MonitorSession.AddConnection(Fixtures.Connected(), connection),
            connection.Id);
        return (connection, flowId, new(MonitorSession.BeginSignIn(editing, connection, AuthMethod.Device, flowId)));
    }

    static FakeHttpHandler GitLab() =>
        new FakeHttpHandler()
            .Map("POST", "https://gitlab.com/oauth/authorize_device", """{"device_code":"device","user_code":"ABCD-1234","verification_uri":"https://gitlab.com/oauth/device","expires_in":900,"interval":1}""")
            .Map("POST", "https://gitlab.com/oauth/token", """{"access_token":"signed-in","refresh_token":"refresh","token_type":"Bearer"}""")
            .Get("https://gitlab.com/api/v4/user", """{"username":"simon"}""")
            .Get("https://gitlab.com/api/v4/projects?membership=true&min_access_level=20&simple=true&archived=false&order_by=last_activity_at&per_page=100", "[]");

    /// <summary>
    /// A store that runs something the first time it is written to, once the write is in.
    /// </summary>
    sealed class LeavingStore(MemorySecretStore inner, Action leave) :
        ISecretStore
    {
        public bool Left { get; private set; }

        public string? Read(string key) =>
            inner.Read(key);

        public void Write(string key, string value)
        {
            inner.Write(key, value);
            if (Left)
            {
                return;
            }

            Left = true;
            leave();
        }

        public void Delete(string key) =>
            inner.Delete(key);
    }

    static bool Asked(FakeHttpHandler handler, string request)
    {
        lock (handler.Requests)
        {
            return handler.Requests.Any(_ => _.StartsWith(request, StringComparison.Ordinal));
        }
    }

    static async Task WaitFor(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException();
            }

            await Task.Delay(20);
        }
    }
}
