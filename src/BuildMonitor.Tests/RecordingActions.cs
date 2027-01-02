/// <summary>
/// A <see cref="MonitorActions"/> that writes down what it was asked, for asserting on.
/// </summary>
class RecordingActions
{
    public List<string> Calls { get; } = [];
    public Settings? SavedSettings { get; private set; }

    /// <summary>
    /// The id the last test was asked under, which its answer is handed back with.
    /// </summary>
    public Guid TestId { get; private set; }

    /// <summary>
    /// What the update page is told is running. Nothing by default: listing the machine's real
    /// processes would make a test depend on whatever else happens to be up.
    /// </summary>
    public McpServers Servers { get; init; } = McpServers.None;

    /// <summary>
    /// Why run at login could not be set, or null for the usual case where it could.
    /// </summary>
    public string? RunAtLoginError { get; init; }

    /// <summary>
    /// Why the secret store would not take or let go of a credential, or null for the usual case
    /// where it does.
    /// </summary>
    public string? SecretError { get; init; }

    /// <summary>
    /// Whether the desktop opens a prompt's link. True by default, the usual case where an app found
    /// for its scheme answers it.
    /// </summary>
    public bool AssistantOpens { get; init; } = true;

    public MonitorActions Actions =>
        new(
            _ => Calls.Add($"OpenUrl {_}"),
            _ =>
            {
                SavedSettings = _;
                Calls.Add("SaveSettings");
            },
            _ => Calls.Add($"Refresh {_ ?? "all"}"),
            _ => Calls.Add($"Retry {_.Key}"),
            _ => Calls.Add($"Cancel {_.Key}"),
            _ => Calls.Add($"RunNext {_.Key}"),
            _ => Calls.Add($"CopyLog {_.Key}"),
            (build, fix) => Calls.Add($"{(fix ? "Fix" : "Triage")} {build.Key}"),
            () => Calls.Add("FindAssistants"),
            () => Calls.Add("FindGitHubDesktop"),
            _ =>
            {
                Calls.Add($"OpenAssistant {_}");
                return AssistantOpens;
            },
            (connection, method, _) => Calls.Add($"SignIn {connection.ProviderId} {method}"),
            _ => Calls.Add($"CancelSignIn {_}"),
            (connection, token, testId) =>
            {
                TestId = testId;
                Calls.Add($"Test {connection.ProviderId} token={token is not null}");
            },
            (key, _) =>
            {
                Calls.Add($"StoreSecret {key}");
                return SecretError;
            },
            _ =>
            {
                Calls.Add($"DeleteSecret {_}");
                return SecretError;
            },
            _ => Calls.Add($"BrowseDirectory {_}"),
            () => Calls.Add("OpenLogs"),
            _ => Calls.Add($"OpenDirectory {_}"),
            () => Calls.Add("RaiseIssue"),
            () =>
            {
                Calls.Add("RunningServers");
                return Servers;
            },
            () => Calls.Add("CheckForUpdate"),
            () => Calls.Add("Update"),
            _ =>
            {
                Calls.Add($"SetRunAtLogin {_}");
                return RunAtLoginError;
            });
}
