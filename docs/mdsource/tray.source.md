# The tray and the window

BuildMonitor runs in the system tray. The icon shows the overall state:

 * grey: nothing is being watched, or everything is idle
 * blue: a build is queued or running, on any branch
 * green: every pipeline's own latest build succeeded
 * red: a pipeline's own latest build failed. A pull request failing leaves the icon as its pipeline's own build has it
 * amber: a connection needs attention, because its credential was refused or polling failed

Left click the icon to open the window. Right click it for the menu: Open, Refresh, Connections, Options, Filters, Open logs, Raise issue, Update and Exit. Pull requests sits below Open while the window has [pull requests](#pull-requests) to show, and opens it on them. On a Mac without a right button, Control-click for the menu. Open code directory sits above Open logs once a [code directory](options.md#code-directory) is set, and opens that folder; it is left out entirely while the option is empty.

On Windows 11 the icon first shows behind the arrow with the hidden icons. Drag it onto the taskbar, or turn it on under Settings, Personalization, Taskbar, Other system tray icons, and it stays there after updates. Windows remembers where an icon goes for each program path, so BuildMonitor runs its tray from a copy in `%LOCALAPPDATA%\BuildMonitor\head` that every version shares, rather than from the versioned directory it is installed in. The logs are in `logs` under that copy.


## The window

<img src="../src/BuildMonitor.Windows.Tests/MonitorFormTests.Builds.verified.png">

One list of pipelines across every connection. A pipeline's row is its own latest build: the one on its default branch where BuildMonitor knows which that is, which each [provider's page](readme.md#providers) says, and its latest on any branch where it does not. A pull request's build never takes that row, so a green one cannot hide a red main, nor a red one paint main red.

Each of the pipeline's other branches, a pull request's among them, gets a row of its own while its latest build is running, queued or failed, naming the repository, the pipeline and the branch as any row does. A branch whose latest build passed, or was cancelled, has no row; hover the pipeline's row to see those. Turn the rows for other branches off in [Options](options.md#show-other-branches-that-are-running-or-failing).

A failed branch keeps its row only while it can still be fixed. Once its pull request is merged or closed, or the branch is deleted, it has no row either, and the pipeline's hover says which. The CI services keep a build after its branch is gone and do not say it went, so this is asked of the service holding the repository, through a connection to it: a [GitHub](providers/github.md#rows) connection answers for every build of a repository on GitHub, whichever service ran it, so an AppVeyor or Travis CI project's pull requests are asked of it too, and a [GitLab](providers/gitlab.md#rows), [Bitbucket](providers/bitbucket.md#rows) or [Azure DevOps](providers/azure-devops.md#rows) connection for its own repositories. A question goes only to a connection whose own address the repository is under, on that connection's credential. A tag is never deleted once its release is out, so a failed tag goes once a newer one of the same pipeline has passed, one whose name starts the same way before its version: `1.7.6` takes `1.7.5` away, and `other-1.7.6` does not. The default branch passing does not take it away, since the release has yet to go out. Where no connection can ask, or its credential may not see the repository, a failed branch goes once the pipeline's default branch has built since it failed instead.

<img src="../src/BuildMonitor.Windows.Tests/MonitorFormTests.Lanes.verified.png">

Rows sort what is happening now to the top: running, then queued, then failed, then everything else by age. Each row sorts by its own build, another branch's too, so a failed pull request sits with the failures and its pipeline's green main with the green rows at the bottom.

The header counts pipelines, how many of them are failing, and how many builds are running on any branch. A pipeline is failing when its own build failed: a pull request failing is red on its own row, and is announced, but counts for nothing in the header or the tray icon, where a contributor's broken fork would otherwise keep main looking red.

The window opens where it was last left, at the size it had, and on Windows and Linux maximized if it was. If no screen reaches that any more, such as after a monitor is unplugged, it opens centred. On a Wayland desktop the compositor may place the window itself and keep only its size.

Type in the Filter box at the top right to show only the builds whose repository, pipeline or branch, as the row names them, contain the text, ignoring case. A cross at the right of the box empties it, and shows only while there is something to empty; Escape does the same from anywhere in the window. A group keeps only the builds that match, so a filter reaches a build inside a closed group. The counts in the header and the tray icon still describe every build. The filter is not saved; to hide a pipeline for good, use [Filters](filters.md).

Two or more passing builds of one project share a group, closed, where the latest of them would have been: a repository with a handful of green workflows otherwise buries the rows that need reading. The group's row names the project and says how many builds it holds and how long since the latest. Click a group, press Enter on it or right click it to open or close it, which is kept across restarts; open, each build is on a row beneath, indented under the group, with its project column left blank and its pipeline named, and right clicking one closes the group again. Projects are matched by repository name, so the same repository on two CI services is one group. Two things group ahead of that name: a prefix named in [Options](options.md), which groups a whole family of repositories, and the group the service itself files the pipeline under, which today is an Octopus project group. A member of either names its own repository rather than leaving the column blank, and opens it where the service reports one. So does a member of a group that holds two repositories of its name from different owners, such as a project and a fork of it, which names its repository in full. A repository's pipelines follow each other there, and only the first names it. Nothing else is grouped: a failed build keeps a row of its own that says which pipeline broke, and so does one running or queued, on any branch, unless it shares the row of its push.

The runs of one push share a row too, where the first of them would have been: a pull request with a workflow per check otherwise took a row for each, every one naming the same repository and branch. While the push runs, its row counts what is running, queued, passed and failed, with the bar and countdown of the run expected to finish last, and a run leaves it as it finishes, a failure for a row of its own. Once every run of the push has passed, the row is green, says how many passed and how long since the last of them, and takes one of the [recent passes](options.md#recent-passes-kept-out-of-groups) for all of them rather than one each; once newer passes take its place, its runs join their repository's group. The count and the pull request button open the pull request, the branch opens the branch, and the row opens and closes as a group does. A push with a run that failed or was cancelled is not kept together, even where that run is deferred: its passes go where any pass goes.

Each row carries:

 * a status square; the squares of neighbouring rows touch, so a run of failures reads as one block
 * two marks: the logo of the service that ran the build, badged in its corner, and the bare logo of the service hosting its source. The badge says what that mark opens: a play for the run, a red cross where it broke, and a grey clock where the mark opens the pipeline's own page, which is a list of past runs and no run at all. The badge is also what tells the two marks apart where they are the same company, GitHub Actions being the octocat badged and the repository beside it the octocat alone. A host nothing here has a mark for, most self hosted Git, gets none, and nor does a provider that reports no repository
 * the repository, then the pipeline and branch, the branch behind a branch mark so the two read apart even where either name has spaces in it; the pipeline is left out when it is named after the repository, as an AppVeyor project is. A Dependabot branch is the same 🤖 and the package it updates, so `dependabot/nuget/src/Foo-1.0` reads `🤖 Foo-1.0`
 * a progress bar and a countdown while the build runs, from the provider's own estimate where it gives one and otherwise from the median of the pipeline's last ten successful runs. A build that runs past its estimate shows how far over it is. Without any estimate the elapsed time is shown, as it is where the provider gives how far through the run is but not how long is left, which fills the bar
 * who broke it, on a failed run only: their first name, or their whole name where two people on screen share one. An app is a 🤖 rather than a login, since which app it was says nothing the mark does not; two apps at once keep their names behind it
 * a pull request button, the number beside its mark, which opens the pull request
 * a retry button, for a failed or cancelled run; a cancel button, for a queued or running one. Neither shows where the provider reports that the credential or its user may not do it
 * a log button, for a failed run, which fetches the log of what failed and puts it on the clipboard. The status line says when it has arrived

A row for another branch carries what any row does, its pull request's button among them.

A row that broke, or is still running or queued, leads with its run: it is the reason the row is being read, so the first cell and the mark before it open the run, and the mark of the source's host moves to the second cell. A settled row leads with its project instead, since its run is of no interest.

Either way the row shows both marks, and each part of it opens one thing, and only that thing:

 * the status square opens the run. It is on every build row, including one whose pipeline is left out and one inside a group, so the run is always a click away
 * the first cell, and the mark before it, open the run on a row that wants reading, and the repository on a settled one, on GitHub, GitLab, Bitbucket or wherever the source is. Jenkins, TeamCity and Octopus report no repository, so a settled row of theirs has a name in plain text rather than a link somewhere else
 * the mark leading the second cell opens whichever of the two the first cell did not
 * the pipeline opens the run on a settled row and its own page on the service — the AppVeyor project, the Jenkins job, the Actions workflow — on a row that leads with its run
 * the branch, and the mark before it, open the branch
 * a group's row names the repository its builds share and opens it. Its members name their pipeline, since their own repository column is blank. A group its members do not share a repository with names none, so it opens nothing and each member names and opens its own instead

Hover any of them and it says where it goes, after about a second, written as what it opens and then which one: `Open branch: main`. Hover the rest of a row and it says what the row could not fit: the whole repository name and branch, the commit and who wrote it, and how long ago it started. A pipeline's row also lists its other branches that have no row of their own, each with its pull request, how its latest build ended and when, and for a failed one what became of it since, the first five and then how many more. The timing says where its estimate came from, and each button says what it does.

The buttons are marks rather than words, so a row carries all of them in the width one label used to take. The drop down names each of them in full, and so does the hover.

When the window is too narrow for a row's buttons, the repository, pipeline and branch keep their width and the buttons that do not fit go behind a … button at the end of the row, which lists them in a drop down. A pipeline and branch longer than about forty characters are cut short before that happens.

Right click a row for the same actions plus copying the build URL, a [Fix](mcp.md#triaging-failures) for a failed build that has a Triage button, and excluding the pipeline, which adds an exact match to the [filters](filters.md). A group's row offers the excludes that all of its builds share, such as their repository.

The same menu offers to group by prefix, which is the inverse of excluding: the prefixes the row's project shares with another, longest first, each of which is added to the [group prefixes](options.md#group-passing-builds-by-prefix) and kept. `Utilities.Logging.Client` beside `Utilities.Logging.Server` and `Utilities.Storage` offers `Utilities.Logging` and then `Utilities`; a name with no separator is broken at its capitals, so `TheProjectApi` beside `TheProjectUi` offers `TheProject`. Only prefixes another project on screen shares are offered, and only where the shorter one reaches further than the last: neither a group of one nor the same group under a worse name is worth an item. A group's own row offers them as well, since a repository's group of green workflows is still a member of whatever family that repository belongs to, and the group a prefix made offers to stop grouping by it, which is where the grouping is seen rather than on the options page.

### Several builds at once

Ctrl+click rows (Cmd+click on macOS) to pick out several builds, Shift+click to pick out every row from the one last clicked to this one, or hold Shift with Up and Down to do it from the keyboard. Ctrl+A picks out every build's row. A group's own row is never picked, since it stands for builds that are acted on one at a time. With Ctrl or Shift held, a click on a row's button or link picks out the row rather than pressing it. The bottom right of the window says how many are picked.

Right click any of them for a menu of what applies to them together, each item saying how many builds it acts on: open them all, copy all of their URLs one a line, retry the failed ones, cancel those still running, open their folder where they share one checkout, defer the failed ones, and the excludes they all share, such as their org. An item is offered where at least one of them can take it, and acts on those that can, so Retry among running builds retries only the failed ones. What only makes sense of one build is left out: its log, its triage and fix, its branch, its pull request and its place in a queue. Deferring several is one Undo, which brings them all back. Enter, Ctrl+R, Ctrl+. and Ctrl+C act on all of them as the menu does, and Ctrl+L and Ctrl+T say to select one build. Retries and cancels finish in no order, and one the service refused stays on the status line, with a count of any others refused, until the next click or key, rather than giving way to one that worked a moment later. The log has each.

A click without Ctrl or Shift, an arrow key, or a right click on a row not picked lets them go, and so does Escape, which hides the window only once nothing is picked.

The buttons along the bottom are Refresh, [Connections](connections.md), [Options](options.md), [Filters](filters.md) and Hide. Until there is a connection, Add connection stands where Refresh and Connections would.

A connection that needs signing in again, is rate limited or failing to poll says so at the bottom right of the window, and the tray icon turns amber. One that needs signing in, or is failing, also gets a Sign in or Check connection button beside the others, which opens its editor.

A GitHub organization that has not approved BuildMonitor is named there too, with a Grant access button that opens the page to approve it on, as clicking the text does. The rest of the connection works, so the tray icon is left alone, and how long ago the last poll was, or how far a refresh has got, follows on the same line. See [builds missing from an organization](troubleshooting.md#builds-are-missing-from-a-github-organization).

Closing the window hides it; the tray keeps running. Exit is in the tray menu.


## Pull requests

<img src="../src/BuildMonitor.Windows.Tests/MonitorFormTests.PullRequests.verified.png">

The open pull requests waiting on the signed in account, from every GitHub and Azure DevOps connection: those it was asked to review and those it opened, and below them others' in the repositories the builds list watches. GitHub counts a review asked of a team it is on as well as one asked by name; Azure DevOps only the one asked by name, and only until the account votes or declines (see [Azure DevOps](providers/azure-devops.md#pull-requests)). They are on by default and turned off in [Options](options.md#pull-requests-and-code-scanning). Without a connection that lists them, or an alert from [code scanning](#code-scanning), the window is the builds alone, as above, with no tab.

A narrow window shows one list at a time behind two tabs, `Builds` and `Waiting on you`, each counting what its list holds. A dot on a tab says its list has something waiting on the user: a failed build, or a pull request to review or of their own that needs them, or a severe alert. Click a tab, or press Ctrl+1 or Ctrl+2, to show its list, and Ctrl+Tab to swap. Each list keeps its own selection and scroll.

<img src="../src/BuildMonitor.Windows.Tests/MonitorFormTests.Split.verified.png">

A wide window shows the two side by side, the builds on the left. The line between them comes at a width counted in characters of the window's font, which is about 1500 pixels on Windows at 100% scaling and about 1950 on Linux. Clicking in a list gives it the keyboard, which its tab shows; the wheel scrolls the list under the pointer without moving the keyboard.

The pull requests come in three sections, each opened and closed as a group of builds is, and each counted on the tab:

 * To review: those waiting on the user's review, the longest waiting first
 * Yours: the user's own where the next move is theirs: changes asked for, failing checks or a conflict, which come first, or a draft, an approval, or no review needed. Of each, the most recently updated first
 * Waiting on review: the user's own that wait only on a review still to come, with nothing for them to do until it does, the most recently updated first. It starts closed, as a group of passing builds does, and a filter opens it

Ordered by Modified in [Options](options.md#order-pull-requests-by), each section comes the most recently modified first instead: the last commit, comment or review.

After those come others' open pull requests in the repositories the builds list watches, those nobody asked the user to review, under a header for each repository, such as `Others · Verify`, in order of its name. A GitHub repository in the builds list only because the user has a pull request of their own open there gets no header. Each header starts closed, counts its pull requests, and opens on a click as a section does; its rows name who opened each and come the newest first, whatever the order chosen. The tab counts them last, as `3 others`, and they never light its dot, since a failing one is its author's to move. Turn them off in [Options](options.md#show-others-pull-requests-in-watched-repos), or drop one repository's with Exclude repo.

Right click a header, a section's or a repository's, for the menu of every pull request under it, open or closed, as if each were picked out: open them all or their repository, copy their URLs, open their folder where they share one checkout, defer them all, or exclude the repository or organization they share. Its Collapse or Expand opens or closes it.

Each pull request's row carries:

 * a status square for its checks, across every CI service that reports to GitHub rather than only those BuildMonitor watches: green passing, red failing, blue running and grey none. On Azure DevOps, which reports only the build validations and status policies of the branch it targets, the builds BuildMonitor watches of the commit its branch is at count too, the newest run of each pipeline: a pull request whose branch builds on every push, with no policy, is red while that build is. It opens the pull request, whose page lists what its host reports
 * the mark of its host and its repository, which open the repository
 * a mark for whichever of these matters most: changes asked for, a conflict, an approval, a review still to give, or a draft
 * its number and title, which open the pull request
 * how long a review has been waiting, or how long since one of the user's own was last updated, or ordered by Modified, how long since its last commit, comment or review
 * who opened it, on a review
 * an AI button and an open folder button where it is checked out under the [code directory](options.md#code-directory), as the fork its branch is in or as its repository, and a clone button where it is not and GitHub Desktop is installed, which clones the fork for a pull request from one

The AI button is the build's [Triage](mcp.md#triaging-failures) button, for a pull request. On one the user was asked to review it is Review: a prompt to fetch the pull request's head into the checkout without switching its branch, and review the change. On one of the user's own with its checks failing, changes asked for or a conflict it is Triage: a prompt to check out its branch, where the checkout has no uncommitted work, and work out what each of those needs. Any other of the user's own is reviewed as a reviewer would. Either way the prompt asks for findings only, with no changes to the code and nothing posted on the pull request. It is copied, and opened in the AI app the [Triage prompt](options.md#triage-prompt) option picks, at the click: there is nothing to download first.

One whose button is Triage has Fix under it in its right click menu: a prompt to fix what holds the pull request up rather than report it. It merges the branch it conflicts with, fixes the cause of each failing check, and makes the changes its reviewers asked for, saying why where it leaves one out. All of it is left uncommitted in the checkout, a merge included, and nothing is posted on the pull request.

Hover the row for its whole title, the branch it merges and where to, its checks, its review, when it was opened and last updated, and when it last got a commit, a comment or a review. Right click it to open the pull request or the repository, copy its URL, review, triage or fix it, open its folder or clone it, close its section, or exclude its repository or organization, which adds to the [filters](filters.md) as excluding a pipeline does.

Pull requests are picked out as [builds are](#several-builds-at-once), with Ctrl or Shift on a click, Shift with Up and Down, or Ctrl+A, and a section's header is never picked. Each list keeps its own: picking pull requests leaves the builds picked, and Escape lets go of those in the list with the keyboard. Right click any of them to open them all or their repositories, copy their URLs one a line, open their folder where they share one checkout, defer them all, which is one Undo, or exclude the repository or organization they share. Their review, triage or fix and their clone are for one pull request at a time, and Ctrl+T says so.

The Filter box filters both lists, a pull request by its repository, number, title, author or branch. The tray icon is not changed by a pull request, and its tooltip counts the reviews waiting on the user.


## Code scanning

<img src="../src/BuildMonitor.Windows.Tests/MonitorFormTests.CodeAlerts.verified.png">

The open alerts [code scanning](https://docs.github.com/en/code-security/code-scanning/introduction-to-code-scanning/about-code-scanning), such as CodeQL, has raised on the default branch of the GitHub repositories the builds list watches, in a section at the foot of the pull requests. A scan's own run passes whatever it finds, so nothing in the builds says there is one. The section is there only while it has something in it, is opened and closed as the others are, and is counted last on the tab, as `4 alerts`. It is turned off in [Options](options.md#show-code-scanning-alerts-in-watched-repos). Only GitHub connections have them, and only those of repositories the user can write to, which is all GitHub shows them of.

The most severe come first, and of those equally severe the newest. Each row carries:

 * a square, red for an alert that is an error or worse and grey for the rest. It opens the alert. Only a red one lights the tab's dot, so a first scan that finds dozens of warnings does not leave it lit
 * the repository, which opens it
 * the severity and what the rule looks for, which open the alert. The severity is the security one, Critical to Low, where the rule has one, and otherwise Error, Warning or Note
 * how long ago a scan first found it
 * an AI button and an open folder button where the repository is checked out under the [code directory](options.md#code-directory), and a clone button where it is not and GitHub Desktop is installed

The AI button is Fix: a prompt to check out the repository's default branch, where the checkout has no uncommitted work, work out whether the alert is right, and fix what it found. Unlike the other AI buttons' prompts, and like the Fix in the menus of a failed build and a pull request, it asks for the change itself, since the alert already says what is wrong and where, but it leaves that uncommitted, and asks for nothing to be changed for a false positive and for the alert not to be dismissed. It is copied, and opened in the AI app the [Triage prompt](options.md#triage-prompt) option picks, at the click.

Hover the row for the file and line it is on and the rule's name. Right click it to open the alert or the repository, copy its URL, fix it, open its folder or clone it, close the section, or exclude its repository or organization. The Filter box finds an alert by its repository, number, severity, title, rule or file.

An alert goes once a scan finds it fixed, or it is dismissed on GitHub. It cannot be picked out with others or deferred here. No notification, tray icon or tooltip speaks of one.


## Keyboard

On macOS, Cmd stands in for Ctrl, except for Retry and Ctrl+Tab. The keys act on the list that has the keyboard: a build's keys do nothing on a pull request or an alert, other than Ctrl+T.

| Key | Does |
|---|---|
| Ctrl+1, Ctrl+2 | Show the builds, or what is [waiting on the user](#pull-requests) |
| Ctrl+Tab | Swap between the two lists |
| Up, Down | Move the selection |
| Shift+Up, Shift+Down | Pick out [several builds](#several-builds-at-once) or pull requests, from where the picking started |
| Ctrl+A | Pick out every row of the list with the keyboard |
| PageUp, PageDown, Home, End | Scroll |
| Enter | Open the selected build, or every one picked, or open or close the selected group |
| Ctrl+R (Shift+Cmd+R on macOS) | Retry the selected build, or the failed ones picked |
| Ctrl+. | Cancel the selected build, or the running ones picked |
| Ctrl+L | Copy the selected failed build's log |
| Ctrl+T | Triage the selected failed build, review or triage the selected pull request, or fix the selected code scanning alert |
| Ctrl+C | Copy the selected build's URL, or those of every one picked |
| Shift+F10, or the Menu key | Open the selected row's menu |
| Ctrl+F | Move to the Filter box. Up, Down, PageUp, PageDown and Enter still work from there, and Escape empties the box before it hides the window |
| F5 (or Cmd+R on macOS) | Refresh |
| Escape | Let go of the rows picked, hide the window, or cancel a form |
| Ctrl+Q | Exit |

Retry and Cancel change what runs on a CI service, so both take a modifier: a key alone, typed into the rows by someone who took the Filter box to have the keyboard, would act on the selected build.


## Command line

The `buildmonitor` command starts the tray, or shows the window of the one already running. It also takes `show`, `hide`, `quit`, `refresh`, `status` (prints the connections and builds, and the [pull requests](options.md#pull-requests-and-code-scanning) waiting on the user where they are watched) and `mcp` (see [MCP](mcp.md)).
