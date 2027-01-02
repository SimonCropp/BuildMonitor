/// <summary>
/// Every side effect the applier can ask for, as delegates, so the transitions stay pure and a
/// test can record what would have happened. Anything asynchronous re-enters through
/// <see cref="SessionHost.Mutate"/> when it completes; the applier never waits.
/// </summary>
record MonitorActions(
    Action<string> OpenUrl,
    Action<Settings> SaveSettings,
    // A connection id, or null for every connection.
    Action<string?> Refresh,
    Action<Build> Retry,
    Action<Build> Cancel,
    // Moves a queued build to the front of its service's queue.
    Action<Build> RunNext,
    // Fetches a failed build's log, which arrives on the clipboard through the state.
    Action<Build> CopyLog,
    // Downloads a failed build's artifacts and writes its log beside them, then puts a prompt
    // naming the checkout and those files on the clipboard, through the state as CopyLog does, and
    // opens it in the AI app the options pick, where one is found and the prompt fits its link. The
    // flag is whether the prompt asks for the fix, rather than only for what is wrong.
    Action<Build, bool> Triage,
    // Looks again for the AI apps a triage can open, off the loop's thread, and puts what it found
    // in the state, so the options list an app installed since the tray started.
    Action FindAssistants,
    // Looks again for what opens GitHub Desktop's links, off the loop's thread, and puts whether it
    // was found in the state, so the rows offer a clone once it is installed.
    Action FindGitHubDesktop,
    // Opens a prompt's link in its AI app, false where the desktop would not. On the loop's thread,
    // as OpenUrl is: a pull request's prompt has nothing to collect first, so the click opens it.
    Func<string, bool> OpenAssistant,
    Action<Connection, AuthMethod, Guid> SignIn,
    Action<Guid> CancelSignIn,
    // The draft connection, the token typed for it, or null to use the stored one, and the id the
    // editor waits for the answer under, which MonitorSession.TestCompleted is given back.
    Action<Connection, string?, Guid> Test,
    // Why the secret store would not take or let go of it, or null when it did. The store is the
    // desktop's keyring or Keychain, which can be locked, refuse, or have no daemon running, and its
    // exception let out of the applier ended the tray with the connection unsaved.
    Func<string, string, string?> StoreSecret,
    Func<string, string?> DeleteSecret,
    // Asks the loop for a folder chooser opening at the folder given, or where the desktop likes.
    // The loop shows it once the mutation that asked has returned, and puts what was picked in
    // through InputApplier.Picked. The chooser is modal, and shown from inside the applier it held
    // the host's gate for as long as it was up, so every poll's result and every socket verb that
    // changes the state waited behind it, and the launcher's Show gave up.
    Action<string?> BrowseDirectory,
    Action OpenLogs,
    // Opens a local checkout in the desktop's file manager.
    Action<string> OpenDirectory,
    Action RaiseIssue,
    // What is running that an update would take down, for the page that asks before it does.
    Func<McpServers> RunningServers,
    // Looks for the newest version published, off the loop's thread, and puts what it found on the
    // update page, which offers the update only once it knows there is one to take.
    Action CheckForUpdate,
    // Starts the update. Exiting is the applier's to return, not this one's to do: the tray has to
    // be gone before the update can replace its files, and a quit swapped in from in here is undone
    // by the applier returning the state it had already computed.
    Action Update,
    // Why it could not be changed, or null when it was.
    Func<bool, string?> SetRunAtLogin)
{
    /// <summary>
    /// For tests of transitions that never reach an action. Anything that does throws, which is
    /// a test finding out it needed a recording double.
    /// </summary>
    public static readonly MonitorActions None = new(
        _ => throw new InvalidOperationException("OpenUrl"),
        _ => throw new InvalidOperationException("SaveSettings"),
        _ => throw new InvalidOperationException("Refresh"),
        _ => throw new InvalidOperationException("Retry"),
        _ => throw new InvalidOperationException("Cancel"),
        _ => throw new InvalidOperationException("RunNext"),
        _ => throw new InvalidOperationException("CopyLog"),
        (_, _) => throw new InvalidOperationException("Triage"),
        () => throw new InvalidOperationException("FindAssistants"),
        () => throw new InvalidOperationException("FindGitHubDesktop"),
        _ => throw new InvalidOperationException("OpenAssistant"),
        (_, _, _) => throw new InvalidOperationException("SignIn"),
        _ => throw new InvalidOperationException("CancelSignIn"),
        (_, _, _) => throw new InvalidOperationException("Test"),
        (_, _) => throw new InvalidOperationException("StoreSecret"),
        _ => throw new InvalidOperationException("DeleteSecret"),
        _ => throw new InvalidOperationException("BrowseDirectory"),
        () => throw new InvalidOperationException("OpenLogs"),
        _ => throw new InvalidOperationException("OpenDirectory"),
        () => throw new InvalidOperationException("RaiseIssue"),
        () => throw new InvalidOperationException("RunningServers"),
        () => throw new InvalidOperationException("CheckForUpdate"),
        () => throw new InvalidOperationException("Update"),
        _ => throw new InvalidOperationException("SetRunAtLogin"));
}
