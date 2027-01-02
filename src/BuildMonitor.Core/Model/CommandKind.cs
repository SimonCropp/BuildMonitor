/// <summary>
/// Everything the user can ask for, whichever surface asked: a key, a footer button, a context
/// menu item or a tray menu item. Keys reported by a head are the subset in BmKey in bm.h.
/// </summary>
public enum CommandKind
{
    None,
    ScrollUp,
    ScrollDown,
    PageUp,
    PageDown,
    ScrollHome,
    ScrollEnd,
    NextRow,
    PreviousRow,
    OpenBuild,
    OpenBranch,
    OpenPullRequest,
    // The pipeline's page on the CI service, and the source repository: two pages, because one
    // command for both had the provider icon open whichever page its provider happened to know.
    OpenPipeline,
    OpenRepo,
    CopyBuildUrl,
    CopyLog,
    // Gathers a failed build's log and artifacts, then copies a prompt naming them.
    Triage,
    Retry,
    Cancel,
    // Moves a queued build to the front of its service's queue.
    RunNext,
    OpenRepoDirectory,
    // Hands a GitHub repository with no checkout to GitHub Desktop, which offers to clone it.
    CloneRepo,
    OpenCodeDirectory,
    BrowseCodeDirectory,
    Refresh,
    ToggleGroup,
    // The selected row's context menu, from the keyboard: Shift+F10 or the Menu key.
    OpenMenu,
    // Adds the menu item's prefix to the ones passing builds are grouped by, or takes it back off.
    GroupByPrefix,
    RemoveGroupPrefix,
    // Turns grouping passing builds by their repository's owner on, or off again.
    ToggleGroupByOrg,
    ExcludePipeline,
    ExcludeBranch,
    ExcludeRepo,
    ExcludeOrg,
    // Takes back the exclude the status line reports, and is only offered while it does.
    UndoExclude,
    OpenBuilds,
    OpenConnections,
    OpenOptions,
    // The about page, from the options' footer, which it goes back to.
    OpenAbout,
    OpenFilters,
    AddConnection,
    EditConnection,
    // Opens the editor of the first connection that needs the user, from the footer's button.
    EditUnhealthyConnection,
    // Opens the service's page for letting the sign in into an organization, from the footer's button.
    GrantAccess,
    // Opens the page that says what removing the edited connection takes with it.
    RemoveConnection,
    // That page's own button: the one that actually forgets the connection and its credential.
    ConfirmRemoveConnection,
    AddFilter,
    RemoveFilter,
    SignIn,
    CancelSignIn,
    TestConnection,
    Save,
    CancelForm,
    OpenLogs,
    RaiseIssue,
    // Opens the update page, which says what the update is about to take down.
    Update,
    // The update page's own button: the one that actually takes the tray away.
    ConfirmUpdate,
    Hide,
    Quit,
    // A click on the footer's line: copies it, or opens the page it is about where it has one.
    CopyStatus,
    // The device flow's code, which the sign in page cannot let the user select.
    CopyUserCode,
    // Hides a failed build for the number of days its menu item carries as its target.
    Defer,
    // Ends a deferral early from the filters page, by its index as the target.
    RemoveDeferral,
    // The older run still running that the selected queued run waits on: its page, and cancelling
    // it, which is what frees a queue a run stuck in progress holds.
    OpenBlocker,
    CancelBlocker,
    // Shows a list, or focuses it beside the other: a click on its tab, Ctrl+1 and Ctrl+2. At the
    // end, as every kind added since the keys were numbered is, so a head's numbers still mean
    // what they meant.
    ShowBuildsPane,
    ShowPullRequestsPane,
    // The other list: Ctrl+Tab.
    NextPane,
    // Picks out every row of the list with the keyboard together: Ctrl+A, and Cmd+A on macOS.
    SelectAll,
    // Moves the selection a row and picks out every row from the anchor to it: Shift and an arrow.
    ExtendUp,
    ExtendDown,
    // The prompt that asks for the change rather than for what is wrong: a failed build's, or one of
    // the user's own pull requests that is held up. From the menu alone, with no key or chip.
    Fix
}
