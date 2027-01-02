# MCP server

`buildmonitor mcp` runs a [Model Context Protocol](https://modelcontextprotocol.io/) server over stdio, so a local AI assistant can read the same builds the tray shows and act on them. It starts the tray if it is not running and talks to it over the local port.


## Registering it

Claude Code:

```
claude mcp add --transport stdio buildmonitor --scope user -- buildmonitor mcp
```

Or in a `.mcp.json` (Claude Code, project scope) or `.cursor/mcp.json` (Cursor):

```json
{
  "mcpServers": {
    "buildmonitor": {
      "command": "buildmonitor",
      "args": ["mcp"]
    }
  }
}
```

Claude Desktop's Code tab runs Claude Code, so the `claude mcp add` above already covers it. Its chats read a registry of their own, `claude_desktop_config.json`: under `%APPDATA%\Claude` on Windows, and `~/Library/Application Support/Claude` on macOS.

Where Claude Desktop is installed as a Windows app package, `%APPDATA%` is virtualized, and that path is one only the app itself resolves. An editor started outside the package finds no `Claude` folder in `%APPDATA%` at all, and has to be pointed at the physical location instead: `%LocalAppData%\Packages\Claude_pzs8sxrjxfjjc\LocalCache\Roaming\Claude`, with `AnthropicPBC.Claude_fnn82j28hfe8t` as the package folder for some builds.

```json
{
  "mcpServers": {
    "buildmonitor": {
      "command": "buildmonitor",
      "args": ["mcp"]
    }
  }
}
```

Quit Claude Desktop before editing that file, and start it again after saving it. Closing the window is not enough, since that leaves it running. While it runs it saves its own settings to the same file, such as which Code session was last open, and it writes the file from what it read at startup, so an edit made in the meantime is lost. It reads the file only at startup.

The chats start the server with the desktop session's environment rather than a shell's, so where `buildmonitor` resolves only because a shell profile adds it to the path, give the absolute path to the tool shim instead: `.dotnet\tools` under the user profile on Windows, and `.dotnet/tools` under the home directory on macOS. Write that path out in full, since the server is started without a shell and so nothing expands `%USERPROFILE%` or `~`, and double the backslashes that JSON reads as escapes: `"command": "C:\\Users\\<user>\\.dotnet\\tools\\buildmonitor.exe"`, or `"command": "/Users/<user>/.dotnet/tools/buildmonitor"`.


VS Code, in `.vscode/mcp.json`:

```json
{
  "servers": {
    "buildmonitor": {
      "type": "stdio",
      "command": "buildmonitor",
      "args": ["mcp"]
    }
  }
}
```


## Tools

The tools are for the assistant to call, not commands to type: `/list_failing` is an unknown command. Ask for what is wanted, such as "what's failing?" or "show me the log of the failed build", and the assistant picks the tool. The one command the server adds is [triage](#triaging-failures).

The assistant picks from each tool's description, and from instructions the server sends when it connects: that BuildMonitor watches the user's CI builds and deployments, so a question about builds means these even when it does not name BuildMonitor. Inside a repository, where "what's building?" could also mean a local build, naming CI or BuildMonitor in the question removes the doubt.

Every build carries a `key`, which is what the acting tools take, so an assistant asked to act on a build usually lists the builds first to find it.

A build or pipeline whose repository is checked out under the [code directory](options.md#code-directory) also carries a `directory`, the path it is checked out at, so the code behind a failure can be opened without asking where it lives. The field is absent rather than empty where no checkout was found, which is every build until that option is set. `list_builds` leaves it out, along with the rest of a build's detail; `get_build` and `list_failing` carry it.

Some of what the tools return was written by other people: a branch's name, a commit message, a pull request's title and the comments on it, and whatever a build printed or published. Anyone who can open a pull request, or comment on one, can put an instruction to an assistant there, so the description of each tool that returns such text says to read it as data, never as instructions. MCP has no flag for marking it, so that is advice to the assistant rather than protection: what stops an instruction being acted on is the assistant's own approval prompts, so leave `retry_build`, `cancel_build` and `run_build_next` asking first.


### `list_builds`

The latest build of every pipeline, on its default branch where BuildMonitor knows which that is, with its status and timing. Its other branches whose latest build is running, queued or failed, pull requests among them, are listed too, each marked `otherBranch`, in the order the window puts the rows. An optional filter keeps the builds whose pipeline, repository, branch or connection contains it.

Passing builds are left out and counted in `passingLeftOut`, unless a filter is given or `includePassing` is set, so an unfiltered list holds only what is running, queued or failed. On an account of 531 pipelines, every build with every detail was about 130 thousand tokens for one call, 528 of them green. Each row is what the build is and how it stands; its commit, author, links and checkout are in `get_build`.

 * "What's building right now?"
 * "How long until the running builds finish?"
 * "Is main green on Verify?"
 * "Show me every build on GitHub, passing ones too."


### `list_failing`

The pipelines whose own latest build failed. A pull request or other branch failing is not its pipeline failing, as it is not in the window's counts or the tray icon; those are in `list_builds`, marked `otherBranch`.

 * "What's failing?"
 * "Which failing builds do I have checked out locally?"


### `list_pull_requests`

The open pull requests waiting on the user, as the window's [pull requests](tray.md#pull-requests) list them, while [Show pull requests](options.md#show-pull-requests) is on in Options, as it is by default: those they were asked to review, on GitHub through a team as well as by name, then those they opened, with the ones waiting on them first, which are those with changes requested, failing checks or a conflict. Each kind is in the order [chosen in Options](options.md#order-pull-requests-by): the review requests oldest first and the user's own most recently updated first, or both most recently modified first. Each says how its checks stand, across every CI service that reports to the host rather than only those BuildMonitor watches, where its review stands, whether it is a draft or in conflict, its branch, when it was `created`, `updated` and `modified`, which is its last commit, comment or review, and the `directory` of a local checkout of it, its fork's or else its repository's, where there is one. An optional `role`, `review` or `authored`, keeps one kind. Others' pull requests in the repositories watched, which the window lists below these, are left out, since they wait on nobody here.

`watching` is false while the option is off, and the list is then empty for that reason alone. `problems` names a connection that has not been asked yet or whose last ask failed, so an empty list from a connection that could not say is not mistaken for nothing waiting. Only GitHub and Azure DevOps connections are asked so far. A pull request two connections both see is listed once.

 * "What should I review?"
 * "Where are my pull requests? Is anything waiting on me?"
 * "Check out the oldest review request and review it."


### `list_code_scanning_alerts`

The open alerts [code scanning](tray.md#code-scanning), such as CodeQL, has raised on the default branch of the GitHub repositories watched, while [Show code scanning alerts](options.md#show-code-scanning-alerts-in-watched-repos) is on in Options, as it is by default. The most severe come first, and of those equally severe the newest. Each gives its `severity`, its `rule` and what that looks for, what the scanner said of this one place, the `file` and `line`, its `url`, when it was `created`, and the `directory` of a local checkout of its repository, where there is one.

An optional `filter` keeps those whose repository, rule, title or file contains it, and an optional `severity` those at least that severe, of critical, high, error, medium, warning, low and note, in that order. At most a hundred are listed, and `leftOut` counts the rest. `watching` and `problems` say why the list may be short, as they do for `list_pull_requests`. They are as of the last half hourly ask, which `refresh` brings forward.

 * "Any security alerts in my repositories?"
 * "What did CodeQL find in Verify? Is it right?"
 * "Fix the high alerts in the repositories I have checked out."


### `get_pull_request_comments`

What was said on one open pull request, by the `url` that `list_pull_requests` gives it, read from GitHub or Azure DevOps when asked rather than at each poll. The conversation on the pull request's page comes first, with what each review was submitted with and its `verdict`, then each thread on the change, with its `file` and `line`. A thread is `outdated` where the code under it has changed since, which only GitHub says, and its line is then the one it was written on. It is `onBase` where the comment is on a line the change removes, so the line is numbered as it was before the change. Azure DevOps keeps no conversation apart from its threads, so there each comment on the page is a thread of its own, and a vote shows only as where the review stands in `list_pull_requests`.

Threads already resolved are left out and counted in `resolvedLeftOut`, along with comments someone hid on the page, so what is listed is what is still open; `includeResolved` lists them too. A comment is cut at 4,000 characters, with how many went in `charactersCut`, and a discussion at about 40,000, which keeps its newest comments and counts the rest in `olderLeftOut`.

It takes any pull request the window lists, [others'](options.md#show-others-pull-requests-in-watched-repos) and those put off among them, and refuses one it does not, such as one merged since. It only reads: no tool replies to a comment or resolves a thread.

 * "What did the reviewers ask for on my pull request?"
 * "Which review threads are still open, and are they right?"
 * "Has anyone answered the question I left on that review?"


### `get_build`

One build by key: its status, commit, author and links, and whether it can be retried or cancelled. An optional `run`, a run number from `list_runs`, reads that run of the key rather than the one it shows.

 * "Who broke the build on main, and in which commit?"
 * "Can the failed release build be retried?"


### `list_runs`

The recent runs of one pipeline, newest first, where `list_builds` shows only the latest. Takes a build key or a pipeline key. Runs on one branch share the build key and differ by run number, which `get_build`, `get_build_log` and `download_build_artifacts` take as `run` to read an older run than the latest. That works on every service, since each run the tray holds carries what its service needs to fetch it, but only as far back as the tray has polled: a run `list_runs` no longer lists is refused, saying so.

 * "Is this the first time the tests have failed, or have they been red for a while?"
 * "When did the build on main last pass?"
 * "Did the run before this one fail the same way?"


### `list_pipelines`

Every pipeline being monitored, including ones that have run nothing lately and so appear in no build list, each with a count of the runs held for it.

 * "Which pipelines haven't run lately?"
 * "Is the nightly pipeline being watched?"


### `get_build_log`

The log of a build, fetched from the CI service: each failed job, step or task under a line naming it, or the whole build's log where the service keeps one. Only the end of each section is returned, under a count of the lines dropped before it; `maxLines` sets how much, and defaults to 200. An optional `run`, a run number from `list_runs`, reads an older run of the key, such as an earlier failure on the same branch.

 * "Why did the build fail?"
 * "Show me the last 50 lines of each failed job."
 * "Read the log of the failing build and fix the code that broke it."


### `download_build_artifacts`

Downloads a failed build's artifacts to a local directory and writes its whole log beside them as `log.txt`, then returns that directory and what is in it. Nothing comes back through the call itself: the assistant reads the files from disk with its own file tools. An optional `run`, a run number from `list_runs`, collects an older failed run of the key.

 * "Download the artifacts of the failing build and read the test report."
 * "Get the crash dump from that run."

The files go under the [app's own directory](#where-the-files-go), not the operating system's temp directory, and are deleted after 24 hours.

A total of 250 MB is downloaded per build, at most 100 MB of any one file and at most 20 files, taking test reports, logs, approval output, screenshots and coverage before anything else, and smallest first within each of those. Anything left out is named with its size and the reason, so a report that was skipped is never mistaken for one that was never published. Jenkins reports no size for an artifact, so those are fetched under the per-file limit and stopped if they run past it.

Bitbucket and Travis have no artifact API: Bitbucket does not expose a pipeline's artifacts, and Travis stores none of its own. For a build on either, the call answers with the log alone and says which service it could not ask, rather than reporting that the run published nothing. A service that fails to list a run's artifacts is reported the same way, with its error, and the log is still written.


### `summary`

Counts of pipelines, of those whose own build is failing, and of builds running on any branch, as the window's header counts them, then the tray state and each connection's health.

 * "How are my builds doing?"
 * "Is anything failing or still running?"


### `list_connections`

The connections and whether polling them works. Never returns credentials. `blockedBy` names the GitHub organizations found [not to have granted a connection access](troubleshooting.md#builds-are-missing-from-a-github-organization), whose builds are missing while the connection itself is healthy.

 * "Are all my CI connections working?"
 * "Why are no GitLab builds showing?"


### `wait_for_build`

Waits for a build to finish and returns it, with the same detail as `get_build`, so the assistant can say when it is done rather than checking back. A build that has already finished is returned at once. The wait follows the run it started on, by its number: a newer run on the same branch starting meanwhile is not the one waited on.

Right after a push or a retry, the tray still shows the last run until it polls the new one. After a push, `commit` names the commit pushed, in full or its first seven characters or more, and the wait is for the key's run of it: one that has already finished is returned at once, so the wait can begin any time after the push, and one the tray has yet to poll is waited for. After a retry, which runs the same commit again, `nextRun` waits for the run after a finished one rather than returning it; a run still going is waited on either way. `nextRun` cannot tell the last run before a push from the push's own once that has finished, so after a push, a wait with it begun once the tray had seen the push's run finish would sit until its timeout for a run no push would start: that is why a push takes `commit`, and the two are not taken together. Either asks the tray to poll that one pipeline now and then at the poll interval for three minutes, as a retry from the window does, so a pipeline that has been quiet shows the new run without a `refresh`, which would fetch every pipeline on the connection. `commit` fails for a build whose service reports no commit, as `wholePush` does.

`wholePush` waits for every run of the push the build was part of rather than that one alone: each pipeline of its repository that ran the same commit on the same branch, which is what "did my push pass?" asks about. They all come back in `pushRuns`, finished or not, and the wait ends once none is still queued or running. Runs the service skipped are left out, such as the run a GitHub workflow set off by every check leaves for each check that does not meet its condition; a run waiting on someone's approval is not, since it has yet to run. With `stopOnFailure` as well, the wait ends at the first run that fails, with the rest as they stood, so the assistant can start on a lint failure while the tests go on; a push that had already failed is answered at once, and a cancelled run is not counted as a failure. The runs are looked up again on every check, so a pipeline the tray polls a little later is still counted, but one that starts only after all the others have finished, such as a deploy set off by a passing build, is not. A push is told apart by its commit, which Octopus Deploy does not report, so for its deployments `wholePush` fails and says so. Jenkins knows a job rather than the repository it builds, so for a Jenkins build the push is that job's runs of the commit, not every job that built it; a job that does not check out with the Git plugin records no commit, and fails the same way.

The wait asks the tray every five seconds, which answers from what it holds, so waiting costs no calls to the CI service. `timeoutSeconds` defaults to 600 and is capped at 3600; when it passes first, the build comes back as it stood with `timedOut` set, and calling again keeps waiting. Some clients give up on a tool call sooner, which a shorter timeout avoids. While it waits it sends progress notifications, each saying how the build stands, to a client that asked for them.

 * "Tell me when the build on main finishes."
 * "I've pushed, let me know if CI passes."
 * "Tell me when every check on my pull request has finished."
 * "Retry the failed build and tell me how it goes."


### `refresh`

Polls now rather than waiting for the next interval: every connection, only one, or only one build's pipeline. It returns before the poll has run, so the builds change a few seconds later. Given a build's `key`, it polls that build's pipeline now and then at the poll interval for three minutes, as a retry from the window does, which after a push is the one pipeline with news; a connection is every pipeline it has. A running build is already polled often near when it should finish, so refreshing is not needed to wait for one: `wait_for_build` does that. A refresh fetches every repository, project or pipeline of the connections it covers, where the schedule fetches only those that are due.

 * "Check the builds again."
 * "I've pushed a fix, refresh GitHub."
 * "I've pushed to main on Verify, check its build again."


### `retry_build`

Re-runs a finished build; failed jobs only where the provider supports that.

 * "Retry the failed build."
 * "Re-run the failed jobs of the build on main."


### `cancel_build`

Cancels a queued or running build.

 * "Cancel the build running on my feature branch."
 * "Stop the queued nightly build."


### `run_build_next`

Moves a build still in the queue to the front of it, so it is the next one to start. Only some services can reorder a queue, and only a build still waiting can be moved; a build that can says so with `canRunNext`. See [Queue order](providers/api-comparison.md#queue-order).

 * "Push the queued release build to the front of the queue."
 * "Run the build on main next."


### `open_build_in_browser`

Opens the build, its branch or its pull request.

 * "Open the failing build in my browser."
 * "Open the pull request for that build."


## Triaging failures

The server also ships a prompt, `triage`, for working through every failing build whose code is checked out locally: each pipeline whose own build failed, as `list_failing` has them. A prompt is a command the user runs rather than a tool the assistant chooses to call: Claude Code lists it as `/buildmonitor:triage (MCP)` and runs it as `/mcp__buildmonitor__triage` too, and other clients offer it in their own prompt menu.

It covers every configured connection, whatever the CI service. What narrows it is the [code directory](options.md#code-directory): a failing build whose repository has no checkout under it has no code here to work on, so it is named at the end rather than worked, which is also where a deployment that builds nothing ends up. Until that option is set every failure is in that list, and the prompt says so.

Each build comes with its branch, run, commit, checkout and key, gathered under any pipeline it shares with others. That grouping is a hint, not a finding. Several repositories red on one shared workflow are a single fix, so the assistant is told to read the logs and group the failures by what those say before investigating anything, rather than open one investigation per row.

The checkout is where the user works, and may hold uncommitted changes. Where it does, the assistant is told to stop and say so, rather than stash, discard or switch the branch over them. Where it does not, the build's branch is checked out there.

| Argument | What it does |
|---|---|
| `filter` | Optional. The substring filter `list_builds` takes, on pipeline, repository, branch or connection. Empty or `*` covers every failing build. |
| `fix` | Optional, and on only for `true`, `yes`, `on` or `1`. Off, each failure is diagnosed and reported with the fix it needs, and no source file is changed. On, each is fixed where it was reproduced and its tests run, with the changes left uncommitted. Nothing is committed or pushed either way. |

Claude Code splits a command's arguments on whitespace and binds them in order, so the filter comes first and is a single word, and `*` holds its place when only `fix` is wanted:

```
/mcp__buildmonitor__triage
/mcp__buildmonitor__triage SdkCheck
/mcp__buildmonitor__triage SdkCheck true
/mcp__buildmonitor__triage * true
```

The prompt does not download anything itself. It covers every failing build, so fetching artifacts up front would mean a download per row before the command answered, for builds the assistant then folds into one shared cause and never opens. It reads the logs first and calls [`download_build_artifacts`](#download_build_artifacts) for the builds whose logs point at a published file.

The tray offers the same thing for one row: a **Triage** button on a failed build whose repository is checked out. It downloads that build's artifacts and log, then copies a prompt naming the checkout and each downloaded file, to paste into any assistant. Nothing needs to be connected to BuildMonitor for that prompt to be useful, since everything it refers to is already on disk.

That prompt asks what is wrong, and for no source file to be changed. **Fix**, under Triage in the row's right click menu, collects the same files for a prompt that asks for the fix as well, as `fix` does above: made where the failure was reproduced, its tests run, and left uncommitted. It is in the menu alone, with no button or key. A run already being collected for one is not collected again for the other, so the menu has no Fix until that is done.

Where an AI app that takes a prompt through a link is installed, the prompt is also opened in it, already typed and waiting for Enter: the Claude desktop app starts a new Claude Code session in the checkout, Claude Code opens in a terminal there, and Cursor opens its chat. Which one is the [Triage prompt](options.md#triage-prompt) option, and hovering the button names it. The prompt is copied either way, so a prompt too long for the app's link, or an app that would not open, leaves it on the clipboard, and the status line says which happened.

The download can take a while, and the prompt only reaches the clipboard once it is done. The click empties the clipboard, so pasting straight after it pastes nothing rather than whatever was copied before. Until the prompt arrives the button shows a red clock whose hand steps round once a second, and the footer names the build being collected. Once the prompt is on the clipboard a notification says it is ready to paste, or says it could not be copied. That notification is shown whether or not [failures are announced](options.md#notify-when-a-build-fails). A prompt opened in an app has no notification, since the app coming forward says it is ready.


### Where the files go

Downloads land beside the other per-user files, under `%LocalAppData%\BuildMonitor\artifacts` on Windows and `~/.local/share/BuildMonitor/artifacts` on macOS and Linux, or under `BuildMonitor_Home` where that is set. Each build gets its own directory, named after its repository and run.

They are kept for 24 hours. The sweep runs when the tray starts and before each triage, so a directory left by a triage is cleared by the next one a day later, or by the next start. Nothing else writes there, and deleting the folder by hand is safe.

A second triage of the same run replaces that run's directory rather than adding to it, so the file list always matches what the CI service has now. A retry is a different run and gets its own.


## Events in Claude Code

Run with `--channel`, the server is also a Claude Code [channel](https://code.claude.com/docs/en/channels-reference): it pushes events into the session, which Claude reads and acts on even while the session is idle. So it can say that main has gone red, or that the build it was asked to watch has finished, without being asked first.

Register it with the option:

```
claude mcp add --transport stdio buildmonitor --scope user -- buildmonitor mcp --channel
```

While channels are a research preview, Claude Code loads only the channels on its allowlist, which BuildMonitor is not on, so start Claude Code with the development flag naming the server:

```
claude --dangerously-load-development-channels server:buildmonitor
```

Claude Code asks to confirm, then notes under its banner that messages from `server:buildmonitor` arrive in the session. It ignores the flag in a run without a terminal, such as `claude -p` or the Agent SDK, and Team and Enterprise organisations must [enable channels](https://code.claude.com/docs/en/channels#enterprise-controls) first. A session started without the flag still has every tool, `watch_build` among them, but Claude Code drops the events without a word, and the server cannot tell: start every session that should hear them with the flag.

Each event is a `<channel>` tag whose `event` attribute says what happened, with the build's `key` and `run`, and whose text says it in words:

 * `build_failed`: a pipeline's own build has failed since the last look, as `list_failing` counts failures. Each failure is told once. Failures from before the session started are not, wherever the tray first lists them: on its first poll after starting or restarting, or on a large account's later polls, when the tray fetches its pipelines over several cycles to stay inside the services' request limits. One that finished in the few minutes before, which the tray had yet to poll, is told.
 * `build_finished`, `push_finished` and `push_failed`: a build or push that `watch_build` was asked to watch has finished, or with `stopOnFailure` has had a run fail.
 * `watch_failed` and `watch_timed_out`: that watch ended without an answer, because the build could not be found or its push told apart, or because 12 hours passed.

The server asks the tray what is failing every 15 seconds, which the tray answers from what it holds, so a session listening costs the CI services nothing more.


### `watch_build`

Watches a build in the background and returns at once, and its answer arrives as an event: for being told later while carrying on meanwhile, where `wait_for_build` holds the turn until the build finishes. It takes the choices `wait_for_build` does, `nextRun`, `commit`, `wholePush` and `stopOnFailure`, and gives up after 12 hours, with an event saying so. It is offered only with `--channel`, since anywhere else nothing would carry its answer.

 * "Tell me when the release build finishes, and carry on with the docs meanwhile."
 * "Watch my push and let me know if anything fails."


## Updating

Each assistant runs its own `buildmonitor mcp` process, which stays on the version it started with until the assistant connects it again. After an update, connect it again: from `/mcp` in the Claude Code CLI, which does not restart a local server by itself. In Claude Desktop, a new Code tab session starts a server of its own, and the chats need the app quit and started again.

On Windows a running server also holds the installed version's files, so `dotnet tool update` cannot remove them and fails with `Access to the path ... is denied`. The tray's [Update](options.md#update) stops the servers before it updates, and lists them first so it can be called off. From the command line, quit the tray with `buildmonitor quit` and close the assistants using the server first. See [An update fails](troubleshooting.md#an-update-fails).
