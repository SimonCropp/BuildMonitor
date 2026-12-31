# GitHub Actions

Watches the workflows of every repository the token can see, or of one organization or user when the connection names one. A user named there is watched by their public repositories, unless it is the signed in user, whose private ones are watched too. Repositories with no push in ninety days, archived ones and disabled ones are skipped.


## Credential

A fine grained [personal access token](https://github.com/settings/personal-access-tokens/new) with Actions read and write and Metadata read on the repositories to watch, or a classic token with the `repo` scope. Or sign in: the device flow, or the browser flow once an OAuth App is registered. See [Authentication](../auth.md).

A fine grained token also needs Pull requests read and Contents read to say what became of a failed branch, under [Rows](#rows); without them a failed branch goes only once the default branch has built since. [Watching pull requests](../options.md#pull-requests-and-code-scanning) needs Pull requests read too, and finds only those in repositories the token can see. Listing [what code scanning finds](../tray.md#code-scanning) needs Code scanning alerts read; without it none are listed, and nothing says so, since GitHub answers the same of a repository the user cannot write to.

A sign in reaches an organization only once the organization has approved BuildMonitor. The window says when one it can detect has not; see [builds missing from an organization](../troubleshooting.md#builds-are-missing-from-a-github-organization).

For GitHub Enterprise Server enter the server URL; the API is reached under `/api/v3`.


## Rows

One per workflow, showing its latest run on the repository's default branch, which the repository listing names. A run on another branch that is running, queued or failed gets a row of its own. Pull request runs link to the pull request. A run from a fork is shown on the fork's branch behind its owner, `someone:main`, so a fork's main is never taken for the repository's, and its branch opens in the fork. GitHub leaves the pull request off a run from a fork, so that row has no pull request button.

A failed branch whose pull request has been merged or closed, or which has been deleted, loses its row (see [the window](../tray.md#the-window)). The connection asks GitHub, for every failed branch of a repository on its host, whichever service built it: an AppVeyor, Travis CI or Azure Pipelines build of a GitHub repository is asked about here too. A pull request is asked for its state; a fork's branch, whose run names no pull request, for the newest pull request from it; any other branch whether it, or a tag of its name, is still there, since a release workflow's run is named for its tag. What passed on the same workflow since a failed tag is asked the same way whether it is a tag, and a newer one takes the row away. A pull request found open or a branch found there is asked about again after ten minutes, and one the token may not see after an hour. Merged, closed or deleted is not asked again, unless the branch builds again.


## Actions

 * Retry re-runs only the failed jobs of a failed run, and the whole run otherwise
 * Cancel cancels a queued or running run
 * Log copies the logs of the jobs that failed or timed out in the latest attempt

A classic token or a sign in lists its scopes, and without `repo` its rows offer neither Retry nor Cancel; the connection shows as watch only in [Connections](../connections.md). With `repo`, a repository the user can only read offers neither. A fine grained token lists nothing, so its rows offer both, and a refusal says what the token needs.


## Estimates

GitHub gives none. The countdown comes from the median of the workflow's last ten successful runs.


## Polling

Runs are fetched a repository at a time, each on its own schedule (see [Poll intervals](../options.md#poll-intervals)), with a conditional request: GitHub answers an unchanged repository with a 304 that does not count against the five thousand requests an hour. GitHub also limits requests a minute and counts those 304s, so no more than 450 requests a minute are sent, the most urgent repositories first. The hourly limit is shared with every other tool signed in as the same account.

Each poll interval, page 1 of the repository list is read again, most recently pushed first, with the same conditional request discovery uses, so it costs nothing while nothing is pushed. A repository whose last push moved is fetched at once rather than when its schedule comes round. Runs that start without a push, such as scheduled runs, manual dispatches, re-runs started on the web and pull requests from forks, wait for the schedule: up to five minutes on a quiet repository.

A repository's page of runs holds five a workflow, and a batch of pull requests can fill a workflow's five. Its latest run on the default branch is kept past the five where the page holds it, and where it does not, that workflow's runs on the default branch are asked for, with the same conditional request. A workflow with none since the [history cutoff](../options.md#show-builds-from-the-last-days), such as one only pull requests trigger, is not asked again for an hour.

Discovery lists a repository's workflows again only once it has been pushed to since they were last listed, and every repository's once an hour, so a workflow enabled or disabled without a push can take up to an hour to show or go.

After each cycle the connection asks about the failed branches due an answer, one question a branch however many workflows failed on it, up to twenty a cycle and eight at a time. They are conditional requests too, count towards the same 450 a minute, and wait while that is spent. A question that fails is asked again after a minute, doubling, and leaves the connection's health alone.

Every half hour, and on a refresh, the open [code scanning alerts](../tray.md#code-scanning) of the repositories watched are listed. An organization with two or more of them is asked once for all, which GitHub allows only its owners and security managers; anyone else, and a user's own repositories, are asked a repository at a time. These are conditional requests too, so once listed they cost nothing until something changes. A repository with no code scanning, or whose alerts the user may not read, adds none. One that fails keeps the alerts it last had, and only every one failing is reported.

```mermaid
---
config:
  flowchart:
    wrappingWidth: 400
---
flowchart TD
    wake(["Wake: something is due,<br/>or Refresh, Retry or Cancel"]) --> listed{"Listed repositories in<br/>the last 10 minutes,<br/>with this token?"}
    listed -- "no" --> discover["GET user for the token's<br/>scopes, then user/repos?sort=pushed<br/>or the owner's, up to 5 pages,<br/>then the workflows of each<br/>repository pushed since they<br/>were listed, or of every one<br/>pushed in 90 days each hour"]
    listed -- "yes" --> probed{"Probed in the<br/>last 30 seconds?"}
    probed -- "no" --> probe["GET page 1 of the same list,<br/>a free 304 while<br/>nothing was pushed"]
    probe --> moved{"A repository's<br/>pushed_at moved?"}
    moved -- "yes" --> nudge["Fetch that repository<br/>now, then every 30 s<br/>for 3 minutes"]
    discover --> interval["Each repository is polled<br/>as its busiest workflow needs"]
    probed -- "yes" --> interval
    moved -- "no" --> interval
    nudge --> interval
    interval --> finishing["Running, from its fastest<br/>recent run to 90 s past<br/>its slowest, or with no<br/>history: every 10 s"]
    interval --> running["Running for less than its<br/>fastest recent run, or<br/>queued: every 30 s, and<br/>again when it reaches that"]
    interval --> overrun["Running over 90 s past<br/>its slowest recent run:<br/>the time beyond that ÷ 10,<br/>30 s to 5 minutes"]
    interval --> quiet["Quiet: the time since<br/>the last run ÷ 30,<br/>30 s to 5 minutes"]
    interval --> failed["Quiet after a failure:<br/>the time since the<br/>last run ÷ 120,<br/>30 s to 5 minutes"]
    finishing --> stretch["Up to 8 times longer while<br/>under a quarter of the<br/>hourly limit is left"]
    running --> stretch
    overrun --> stretch
    quiet --> stretch
    failed --> stretch
    stretch --> due{"Due, and within<br/>450 requests a minute?"}
    due -- "no" --> sleep(["Sleep until a repository,<br/>the probe or the<br/>listing is due"])
    due -- "yes, most urgent first" --> fetch["GET repos/{owner}/{repo}/actions/runs<br/>with If-None-Match,<br/>8 at a time"]
    fetch -- "200 or 304" --> held{"A run on the default<br/>branch for each workflow,<br/>or none in the last hour?"}
    held -- "yes" --> rows["Update its rows"]
    held -- "no" --> workflow["GET repos/{owner}/{repo}/actions/<br/>workflows/{id}/runs?branch={default}<br/>for each workflow without one"]
    workflow --> rows
    fetch -- "429, or 403 from<br/>a secondary limit" --> pause["Pause the connection<br/>as long as GitHub asks,<br/>or from a minute, doubling"]
    fetch -- "other failure" --> backoff["Back off that repository,<br/>doubling up to 10 minutes"]
    rows --> branches{"A failed branch of a<br/>repository on this host,<br/>from any service, not<br/>answered for good?"}
    branches -- "yes, up to 20" --> ask["GET its pull request, the newest<br/>pull request from a fork's branch,<br/>or the branch, then tags of its name"]
    branches -- "no" --> sleep
    ask --> sleep
    pause --> sleep
    backoff --> sleep
```


## API notes

Researched 2026-09-14. [live] means checked with requests against api.github.com; [docs] names the evidence. See [Provider APIs](api-comparison.md) for every provider side by side.


### Rate limits

 * REST allows 5,000 requests an hour per user, shared by every OAuth app and personal access token of that user; 15,000 for apps owned by an Enterprise Cloud organization; 60 unauthenticated [docs].
 * Headers: `x-ratelimit-limit`, `x-ratelimit-remaining`, `x-ratelimit-used`, `x-ratelimit-reset` (Unix seconds) and `x-ratelimit-resource` [docs, live].
 * Secondary limits: 100 concurrent requests, 900 points a minute for REST where a GET costs 1, 90 seconds of CPU per 60 seconds, and 80 content creating requests a minute [docs].
 * Either limit answers 403 or 429. Honour `retry-after`; if remaining is 0, wait until the reset; otherwise wait at least a minute and back off exponentially. Continuing while limited risks the integration being banned [docs].
 * GraphQL has its own 5,000 points an hour, and a secondary limit of 2,000 points a minute [docs].


### Conditional requests

 * Lists carry weak ETags. A request with `If-None-Match` answered 304 and left `x-ratelimit-remaining` unchanged, on both `actions/runs` and `orgs/{org}/repos` [docs, live]. It is only free when the request carries the `Authorization` header.
 * The docs do not exempt a 304 from the secondary limits.
 * ETags are per page: a 304 for page 1 says nothing about page 2.
 * Lists send `Cache-Control: private, max-age=60`, and event feeds send `X-Poll-Interval: 60` [live].


### Change detection

 * `user/repos`, `orgs/{org}/repos` and `users/{user}/repos` accept `sort=pushed` and return `pushed_at`, so page 1 holds the most recently pushed repositories and answers 304 while nothing changed [docs, live].
 * `users/{user}/repos` lists public repositories only, whoever asks [docs]. So a named owner that is no organization is checked against `GET user`, and the signed in user's own are read from `user/repos?affiliation=owner`, which holds their private ones too [docs]. Not checked live.
 * `pushed_at` does not move for scheduled runs, manually dispatched runs, re-runs, or pull requests from forks.


### Batching

 * GraphQL can batch: one query returned the head commit and check suites of 75 repositories for 1 point, and `nodes(ids:)` over workflow `node_id`s returns `runs(first: N)` for up to 100 workflows for 1 point [live].
 * `WorkflowRun` has no status, conclusion, branch or start time of its own. They come from its `checkSuite` (status, conclusion, branch, matchingPullRequests) and that suite's `checkRuns` (startedAt, completedAt) [live].
 * GraphQL has no conditional requests.
 * `actions/runs` filters on actor, branch, event, status, created, `exclude_pull_requests`, `check_suite_id` and `head_sha`, and returns at most 1,000 results when filtered [docs].


### Permissions

Checked 2026-09-16.

 * `X-OAuth-Scopes` lists the scopes of an OAuth App's token or a classic token, comma separated: `gist, read:org, repo, workflow` on `GET user` [docs, live]. The documentation describes it for no other token, so its absence says nothing.
 * Re-running a run, re-running its failed jobs and cancelling it need the `repo` scope on those tokens, and Actions write on a fine grained one [docs]. With no repository scope a token reads public information only [docs]. Whether `public_repo` alone is enough is not documented.
 * The repository lists carry `permissions`, with `push` for write access [docs], which re-running and cancelling need. Whether a fine grained token's are its user's or its own is not documented.
 * `X-Accepted-GitHub-Permissions` names the permissions an endpoint requires, not those a token holds [docs].
 * `GET repos/{owner}/{repo}/pulls/{number}` and the pull request list need Pull requests read on a fine grained token; `branches/{branch}` and `git/matching-refs/{ref}` need Contents read [docs].


### Organizations that keep an app out

Checked 2026-12-31.

 * An organization can restrict OAuth apps to those an owner has approved, and a new one does by default [docs]. A personal access token is not an OAuth app, so the rule leaves it alone.
 * To an app not approved, public repositories read and private ones are not there [docs]. A public repository moved to a new organization left `user/repos`, while its pull requests, runs and GraphQL answers still arrived with no error to say why [live].
 * `GET user/memberships/orgs/{org}` answers 403, naming the organization and its OAuth App access restrictions, and needs only the `repo` scope. It answers the same for an organization the user is not in, so it does not say that the user is missing anything [live].
 * `permissions` on `GET repos/{owner}/{repo}` stays the user's own: `push` was true for a repository whose organization kept the app out [live]. The two together are what the warning rests on.
 * `user/orgs` and `user/memberships/orgs` leave out an organization that keeps the app out, so neither names one that is missing [live].
 * `https://github.com/settings/connections/applications/{client_id}` is where the user grants or requests an organization [docs].


### Branches and pull requests

Checked 2026-09-23.

 * A pull request carries `state`, `open` or `closed`, and `merged_at`, set once merged [docs, live].
 * The pull request list filters on `head=owner:branch`, a fork's too, and `state=all` keeps the closed ones; the newest comes first [docs, live]. A fork's run names no pull request, so this is how one is found.
 * `branches/{branch}` takes a branch with slashes in it unescaped, and answers 404 for a branch that is not there and for a repository the token cannot see alike [live].
 * `git/matching-refs/tags/{name}` lists every tag starting with the name, so `v1` lists `v1.1`; it answers `[]` for a repository the token can see with no such tag, and 404 for one it cannot [live].


### Pull requests waiting on the user

 * The pull requests to watch are two GraphQL `search` fields in one query, `is:pr is:open archived:false` with `review-requested:@me` and with `author:@me`, 50 of each. `@me` is the token's user, so no login is stored [docs].
 * [Others' pull requests](../options.md#show-others-pull-requests-in-watched-repos) are a `repository(owner, name)` field for each watched repository, under an alias each, 50 to a query, each with `pullRequests(states: OPEN, first: 20, orderBy: {field: CREATED_AT, direction: DESC})`. A repository the repository list leaves out, whose runs are fetched only because the user has a pull request open there, is not one of those watched, and is not asked. A repository the token may not see, or that is gone, is null beside an error naming it, and the rest arrive. A search naming every repository would cost less, but a search query is cut off at 256 characters, which a dozen names fill [docs].
 * A query is charged for every node its lists could hold, whether they hold it or not: a hundred to a point, counting each nested list once for every item of the list around it. Others' are listed without their last comment and review, which would be two more lists for each of the twenty a repository, and cost fifty repositories about 31 points rather than 11 [docs]. Those are asked apart, a `nodes(ids:)` query of up to 100 pull requests at about a point for 50, and only for those whose `updatedAt` has moved since they were last asked, which a comment or a review moves.
 * `review-requested:@me` includes requests to a team the user is on; `user-review-requested:@me` would keep only those naming them [docs]. A request goes from the search once the user has reviewed.
 * Each pull request carries `reviewDecision` (`APPROVED`, `CHANGES_REQUESTED`, `REVIEW_REQUIRED`, or null where no review is required), `mergeable` (`CONFLICTING` for a conflict, `UNKNOWN` while GitHub works it out) and, through `commits(last:1)`, the head commit's `statusCheckRollup.state`, which covers every check run and commit status reported to it [docs].
 * The modified time is the latest of the head commit's `committedDate`, which a rebase moves, the last comment's `createdAt` through `comments(last:1)`, and the last submitted review's `submittedAt` through `reviews(last:1, states: [APPROVED, CHANGES_REQUESTED, COMMENTED, DISMISSED])`. A comment on a line of the diff is part of a review. A pending review, which only its author sees, has no `submittedAt`, and the states leave it out so the user's own draft cannot hide the reviews before it [docs]. `updatedAt` is not used for it, since a label, an assignee or a review request moves it too.
 * What was said on one, which [an assistant asks for](../mcp.md#get_pull_request_comments), is one query of its last 100 `comments`, `reviews` and `reviewThreads`, with the last 50 comments of each thread, for a point [docs, live]. A comment on a line is in its thread and not in the review it was submitted with, whose `body` is empty where there was nothing else to say. An outdated thread has a null `line` and keeps its `originalLine` [live]. The user's own comments not submitted yet are in the threads with a `state` of `PENDING`, and are left out [docs].
 * GraphQL reaches GitHub Enterprise Server at `/api/graphql`, beside REST's `/api/v3` [docs].
 * A GraphQL error is answered 200 with an `errors` array, sometimes with partial `data` beside it, and a rate limit as an error of type `RATE_LIMITED` [docs].


### Code scanning alerts

Checked 2026-12-28.

 * `GET orgs/{org}/code-scanning/alerts` lists every repository's, each alert with its `repository`. It answers 404 to a member who is not an owner or security manager, and for a user account, rather than an empty list [docs, live].
 * `GET repos/{owner}/{repo}/code-scanning/alerts` answers 404 with `no analysis found` where nothing has been scanned, and 403 for a repository the user cannot write to or a private one whose plan leaves code scanning out [live].
 * With no `ref` named both answer for the default branch [docs].
 * The `repo` scope covers both [live], and a fine grained token needs Code scanning alerts read [docs].
 * A rule carries `severity`, `error`, `warning`, `note` or `none`, and a security rule `security_severity_level` too, `critical` to `low`, which is what GitHub's own page shows [docs, live].
 * CodeQL's default setup runs as a workflow under `dynamic/`, which is not listed among the repository's builds, and its run passes whatever it finds [live].


### Alternatives considered

 * The Events API. `users/{user}/events/orgs/{org}` includes private events, but events arrive 30 seconds to 6 hours late, only 300 events or 30 days are kept, there are no workflow run, check or status events, and a PushEvent carries only `repository_id`, `push_id`, `ref`, `head` and `before` [docs].
 * Search commits. It has its own limit of 30 requests a minute, covers the default branch only, has undocumented index lag, and commits are not runs [docs].


### Sources

 * [Rate limits for the REST API](https://docs.github.com/en/rest/using-the-rest-api/rate-limits-for-the-rest-api)
 * [Best practices for using the REST API](https://docs.github.com/en/rest/using-the-rest-api/best-practices-for-using-the-rest-api)
 * [Events](https://docs.github.com/en/rest/activity/events) and [event types](https://docs.github.com/en/rest/using-the-rest-api/github-event-types)
 * [Search](https://docs.github.com/en/rest/search/search)
 * [GraphQL rate and query limits](https://docs.github.com/en/graphql/overview/rate-limits-and-query-limits-for-the-graphql-api)
 * [Workflow runs](https://docs.github.com/en/rest/actions/workflow-runs)
 * [Repositories](https://docs.github.com/en/rest/repos/repos)
 * [Scopes for OAuth apps](https://docs.github.com/en/apps/oauth-apps/building-oauth-apps/scopes-for-oauth-apps)
 * [OAuth app access restrictions](https://docs.github.com/en/organizations/managing-oauth-access-to-your-organizations-data/about-oauth-app-access-restrictions) and [what an app kept out sees](https://developer.github.com/changes/2015-01-19-an-integrators-guide-to-organization-application-policies)
 * [Permissions required for fine-grained personal access tokens](https://docs.github.com/en/rest/authentication/permissions-required-for-fine-grained-personal-access-tokens)
 * [Searching issues and pull requests](https://docs.github.com/en/search-github/searching-on-github/searching-issues-and-pull-requests) and the GraphQL [PullRequest](https://docs.github.com/en/graphql/reference/objects#pullrequest) object
 * [Pull requests](https://docs.github.com/en/rest/pulls/pulls), [Branches](https://docs.github.com/en/rest/branches/branches) and [Git references](https://docs.github.com/en/rest/git/refs)
 * [Code scanning](https://docs.github.com/en/rest/code-scanning/code-scanning)
