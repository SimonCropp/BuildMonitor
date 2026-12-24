# Azure DevOps

Watches the pipelines of one organization, across every project or one named project.


## Credential

A [personal access token](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate) with Build: Read & execute, and Code: Read to list [pull requests](#pull-requests), to say what became of a failed branch of an Azure Repos repository (under [Rows](#rows)), and to read an Azure Repos repository's default branch for a pipeline with no pull request builds (under [Polling](#polling)), sent as Basic authentication with an empty user name. Or sign in through Microsoft Entra ID, once an application is registered; see [Authentication](../auth.md). Personal Microsoft accounts cannot sign in that way: Microsoft's page turns the address away, so a personal account needs the token. A sign in's token is sent as `Authorization: Bearer`, as Microsoft's REST samples send one.

For Azure DevOps Server enter the server URL and the collection as the organization.


## Rows

One per pipeline definition. Pull request builds show the pull request number and link to it, on Azure Repos and on GitHub repositories, which are also the two kinds whose name links to the repository. The logo opens the pipeline definition.

A pull request build's source branch is the pull request's merge ref, so it is shown on the branch it came from instead, from the build's `system.pullRequest.sourceBranch` parameter or its `pr.sourceBranch` trigger info. Azure DevOps names neither a fork nor its owner, so a pull request from a fork is shown as `pull/n` rather than on a branch name that would read as one of the repository's own. A tag's build is shown under the tag's name, and opens the tag.

A failed branch whose pull request has been completed or abandoned, or which has been deleted, loses its row (see [the window](../tray.md#the-window)). A branch of an Azure Repos repository in the organization is asked of this connection: a pull request for its status, and any other branch for the refs of its name, a branch's and then a tag's, which answer with none for a repository the token can see and a 404 for one it cannot. What passed on the same pipeline since a failed tag is asked the same way whether it is a tag, and a newer one takes the row away. A branch of a GitHub repository is asked of a [GitHub connection](github.md#rows), where there is one. Any other failed branch loses its row once the default branch has built since it failed.


## Pull requests

The active pull requests of the organization, or of the connection's project, that wait on the signed in account are listed beside the builds (see [Pull requests](../tray.md#pull-requests)): those it opened, and those naming it as a reviewer that it has not yet voted on or declined. Azure DevOps keeps a reviewer on a pull request after they vote, so the vote is what takes one off the list to review. A review asked of a group the account is in is not listed.

 * Checks are the pull request's build validation and status policies: failing if any is rejected, running if any is queued or running, and passing if any is approved.
 * The review is sent back where any reviewer voted Waiting for author or Rejected, required where a reviewer policy is not yet met or a required reviewer has not approved, and approved where a reviewer policy passes or anyone approved.
 * [Others' pull requests](../options.md#show-others-pull-requests-in-watched-repos) in the watched Azure Repos repositories are one listing of each project they are in, at most every five minutes, with nothing asked of each: their checks are the watched builds of the commit their branch is at, their review the votes in the listing, and their age when each was opened until a listing shows its branch pushed to or a vote changed, and then when that listing saw it, which ends a deferral of it. A reviewer added who has not voted moves nothing.
 * Each pull request costs a request on top of the two searches for its policy evaluations, and another for its threads, which hold its pushes and votes beside its comments. The threads are read again only once the list shows a push or a changed vote or reviewer, or ten minutes after they were last read, so a poll where nothing moved costs the evaluations alone. A comment shows nowhere in the list, so one that comes without a push or a vote takes up to ten minutes to move its row, or to end a deferral of it.


## Authors

A failed row names whoever the build was queued for, which for a build a pipeline queued on someone else's behalf is a service account rather than the person the failure concerns. Such a build can name that person itself, as an end to end suite run for whoever committed the code does, through a `TriggeredBy` build property holding their name.

Azure DevOps has no such property of its own. It is a name BuildMonitor reads and a pipeline chooses to write, so no build carries it by accident and one that does not is unaffected. [Update Build Properties](https://learn.microsoft.com/en-us/rest/api/azure/devops/build/properties/update-build-properties) writes it:

```
PATCH {project}/_apis/build/builds/{buildId}/properties?api-version=7.1
Content-Type: application/json-patch+json

[{"op": "add", "path": "/TriggeredBy", "value": "Ada Lovelace"}]
```

The value is a name, shown as it is written, or the id of one, which is named from what the other connections have seen (see [Authors](../authors.md)). An id nothing has named yet leaves the row naming whoever queued the build, so a name is the surer thing to write. The property's name is matched without case, and a value of nothing but spaces counts as none.

Which name a build settled on is in the log at Debug level (see [Troubleshooting](../troubleshooting.md)), because a row that fell back to the requester looks like any other.

Every build also leaves behind the name of the identity it was queued for, id and all, which is how a connection handed that id and no name — an Octopus release created by a pipeline — names it. See [Authors](../authors.md).


## Actions

 * Retry re-runs the build
 * Cancel cancels a queued or running build
 * Run next moves a build still in the queue to the front of it, which is what the run's own page
   calls Run next. Only on a queued row: a build that has started has left the queue. Besides the
   token's Build (Read & execute), the user needs the Manage build queue permission on the
   pipeline, which is a project security setting rather than a token scope
 * Log copies the logs of the failed tasks, or of a failed job when none of its tasks failed. A build that partially succeeded failed no task, only ones allowed to, which the timeline marks as succeeded with issues, so their logs are copied instead


## Estimates

The countdown comes from the median of the pipeline's last ten successful runs.


## Polling

Builds are fetched a project at a time, each on its own schedule (see [Poll intervals](../options.md#poll-intervals)). Azure DevOps sends no ETags, so every request is a full one, and it allows each user 200 throughput units in any five minutes. Requests are budgeted to half of that by the cost Azure DevOps reports on each response, and a pause it asks for is honoured before it starts delaying requests.

The organization's projects are read a hundred at a time, to the last page or to two thousand projects, past which the rest are left out and the log says so; naming a project in the connection watches that one alone. The account the pull requests are listed for is asked again each time the pipelines are, so another credential lists its own.

Each project asks for the last five builds of every definition, so a busy definition cannot push a quiet one out of the list. Each poll interval, each project is also asked only for builds queued since the newest one seen, which costs a small fraction of a fetch, so a new build on a quiet project shows within about thirty seconds. A retry started outside the tray reuses its build, and may wait for the schedule, which on a quiet project is up to thirty minutes.

A definition's default branch is the one its pull request builds target, from their `system.pullRequest.targetBranch` parameter, or its other builds ran on, and is remembered for the windows without a pull request in them.

A definition with no pull request builds seen yet, as one that only builds what is pushed to it, takes its repository's own default branch where that is an Azure Repos repository of the same project, so a failed push to a feature branch is a branch of its own rather than the pipeline failing. The project's repositories are listed with `{project}/_apis/git/repositories` when such a definition is fetched, at most once an hour. A GitHub repository's default branch is never taken: a pipeline on one keeps the branch the repository had when the pipeline was made. Without a default branch, as for a definition on a GitHub repository or one of another project, or one whose listing was refused for want of Code: Read, a definition's row is its latest build on any branch.

Where a burst of pull requests leaves a definition's last five without a build on its default branch, the definitions missing one on the same branch are asked for their newest there in one request, filtered on the branch's ref, which leaves out the pull request builds targeting it. A definition with none since the [history cutoff](../options.md#show-builds-from-the-last-days) is not asked again for an hour.

After each cycle the failed branches of Azure Repos repositories due an answer are asked about, one question a branch however many pipelines failed on it, up to twenty a cycle and eight at a time, and none while the throughput budget is spent. A pull request or a branch found still there is asked about again after ten minutes. A question that fails is asked again after a minute, doubling, and leaves the connection's health alone.

```mermaid
---
config:
  flowchart:
    wrappingWidth: 400
---
flowchart TD
    wake(["Wake: something is due,<br/>or Refresh, Retry or Cancel"]) --> listed{"Listed pipelines in<br/>the last 10 minutes?"}
    listed -- "no" --> discover["GET _apis/projects, 100 a<br/>page, unless one is named,<br/>then each project's<br/>_apis/pipelines"]
    listed -- "yes" --> probed{"Probed in the<br/>last 30 seconds?"}
    probed -- "no" --> probe["For each project, GET<br/>_apis/build/builds queued<br/>since the newest one seen,<br/>about 0.002 throughput<br/>units when there are none"]
    probe --> moved{"A newer build?"}
    moved -- "yes" --> nudge["Fetch that project<br/>now, then every 30 s<br/>for 3 minutes"]
    discover --> interval["Each project is polled<br/>as its busiest pipeline needs"]
    probed -- "yes" --> interval
    moved -- "no" --> interval
    nudge --> interval
    interval --> finishing["Running, from its fastest<br/>recent build to 90 s past<br/>its slowest, or with no<br/>history: every 10 s"]
    interval --> running["Running for less than its<br/>fastest recent build, or<br/>queued: every 30 s, and<br/>again when it reaches that"]
    interval --> overrun["Running over 90 s past<br/>its slowest recent build:<br/>the time beyond that ÷ 10,<br/>30 s to 30 minutes"]
    interval --> quiet["Quiet: the time since<br/>the last build ÷ 30,<br/>30 s to 30 minutes"]
    interval --> failed["Quiet after a failure:<br/>the time since the<br/>last build ÷ 120,<br/>30 s to 30 minutes"]
    finishing --> stretch["Up to 8 times longer while<br/>under a quarter of<br/>the limit is left"]
    running --> stretch
    overrun --> stretch
    quiet --> stretch
    failed --> stretch
    stretch --> due{"Due, and within 100<br/>throughput units<br/>in 5 minutes?"}
    due -- "no" --> sleep(["Sleep until a project,<br/>the probe or the<br/>listing is due"])
    due -- "yes, most urgent first" --> fetch["GET {project}/_apis/build/builds,<br/>the last 5 builds<br/>of each definition"]
    fetch -- "200" --> unwitnessed{"An Azure Repos definition<br/>with no pull request build,<br/>and the repositories not<br/>listed in the last hour?"}
    unwitnessed -- "yes" --> repositories["GET {project}/_apis/git/repositories,<br/>each one's default branch"]
    unwitnessed -- "no" --> held{"Each definition has a build<br/>on its default branch, or<br/>had none in the last hour?"}
    repositories --> held
    held -- "yes" --> rows["Update its rows"]
    held -- "no" --> branch["GET {project}/_apis/build/builds<br/>?branchName=refs/heads/{default},<br/>the newest build of each<br/>definition missing one"]
    branch --> rows
    rows -- "Retry-After on the answer" --> pause["Pause the connection<br/>for Retry-After"]
    fetch -- "429" --> pause
    fetch -- "other failure" --> backoff["Back off that project,<br/>doubling up to 10 minutes"]
    rows --> branches{"A failed branch of an<br/>Azure Repos repository<br/>not answered for good?"}
    branches -- "yes, up to 20" --> ask["GET its pull request, or<br/>the refs of its name, heads<br/>and then tags"]
    branches -- "no" --> sleep
    ask --> sleep
    pause --> sleep
    backoff --> sleep
```


## API notes

Researched 2026-09-14. [live] means checked with anonymous requests against the public dnceng-public organization; [docs] names the evidence. See [Provider APIs](api-comparison.md) for every provider side by side.


### Rate limits

 * Consumption is measured in throughput units (TSTU): 200 TSTU in any sliding five minutes per user, with each pipeline tracked separately. A typical user uses about 1 TSTU per five minutes [docs].
 * Past the limit, requests are first delayed by up to 30 seconds each, then blocked with a 429 and `TF400733` [docs].
 * `X-RateLimit-Cost` comes on every response, in TSTU to five decimal places [live]. `X-RateLimit-Limit`, `X-RateLimit-Remaining` and `X-RateLimit-Reset` (Unix seconds) come only as usage nears the limit, `X-RateLimit-Delay` once a request was delayed, and `X-RateLimit-Resource` is a label for people. `Retry-After` can arrive on a 200 [docs].
 * Only the Basic + Test Plans access level raises the limit [docs].

Measured costs [live]:

| Request | TSTU |
|---|---|
| builds, `$top=5` | 0.027 to 0.049 |
| builds, `$top=200` (1.16 MB) | 0.183 |
| builds, five `definitions` with `maxBuildsPerDefinition=2` | 0.052 |
| builds, `minTime` matching nothing | 0.0016 to 0.0024 |
| definitions, `includeLatestBuilds&$top=3` | 0.041 |
| pipelines, `$top=3` | 0.0056 |


### Conditional requests

None. Builds, definitions and pipelines lists send no ETag or Last-Modified, and `Cache-Control: no-cache, no-store, must-revalidate` [live]. Every request is a full, billed one.


### Change detection

 * `{project}/_apis/build/builds?minTime=…&queryOrder=queueTimeDescending` returns only builds queued after `minTime`. `minTime` applies to the queue, start or finish time according to `queryOrder` [docs]. An empty answer costs about 0.002 TSTU [live].
 * Rejected: a project's `lastUpdateTime` is metadata only, dated 2023 on a project building today [live]; git pushes need the `vso.code` scope and cover Azure Repos only; the Runs API has no top or time filter and returns up to 10,000 runs; service hooks need a public endpoint [docs].


### Batching

 * `maxBuildsPerDefinition=N` together with `definitions=` returns exactly N builds per definition, including definitions idle for years [live].
 * `$top` alone fills with the busiest definitions: 200 builds covered only 42 definitions [live].
 * An organization level `_apis/build/builds`, without a project in the path, exists in the .NET client but is unverified over REST; anonymous calls are redirected to sign in.


### Quirks

 * A personal access token that is wrong or expired is answered with a 302 to `…vssps.visualstudio.com/_signin` [live], or a 203 with an HTML page [docs]. A client that follows redirects sees HTML, not a 401.
 * The builds list needs a project in the path [docs].


### Branches and pull requests

Checked 2026-09-23.

 * `{project}/_apis/git/repositories/{repository}/pullrequests/{id}` takes the repository's name as well as its id, and answers a pull request's `status`: `active`, `abandoned` or `completed`, which is merged [docs, live].
 * `refs?filter=heads/{branch}` lists every ref starting with the filter, so `heads/fix` lists `heads/fix-2` too. None is `{"value":[],"count":0}` for a repository the token can see, and a missing repository is a 404 [live].
 * Reading either needs the Code (Read) scope on a personal access token [docs].
 * `{project}/_apis/git/repositories` lists the project's Azure Repos repositories, each with its `id`, which is the `repository.id` a build of it carries, and its `defaultBranch` as a ref, `refs/heads/main`. A repository with nothing pushed to it has none. A definition's own `repository.defaultBranch` is not used: on a GitHub repository it is the branch the repository had when the pipeline was made [docs]. Not checked live.


### Pull requests waiting on the user

Not checked live.

 * `_apis/connectionData` names the credential's user in `authenticatedUser.id`, which is asked once per connection and remembered.
 * `_apis/git/pullrequests` with `searchCriteria.status=active` and `searchCriteria.reviewerId` or `searchCriteria.creatorId` searches the organization, or a project with the project in the path. Each pull request carries its `reviewers` with their `vote` (10 approved, 5 approved with suggestions, 0 none, -5 waiting for author, -10 rejected), `isRequired` and `hasDeclined`, its `mergeStatus` (`conflicts` for a conflict), `isDraft`, `forkSource`, and `lastMergeSourceCommit.commitId`, the head of the source branch when the pull request was last merged, which Azure DevOps does again after every push [docs].
 * `_apis/policy/evaluations?artifactId=vstfs:///CodeReview/CodeReviewId/{projectId}/{pullRequestId}` (api-version 7.1-preview.1) answers each policy's `status`, `queued`, `running`, `approved`, `rejected`, `notApplicable` or `broken`, under its `configuration.type.id` [docs].
 * The list has no time but `creationDate`. A pull request's threads carry `lastUpdatedDate`, and Azure DevOps writes a thread of its own for a push and for a vote, named by a `CodeReviewThreadType` property of `RefUpdate` and `VoteUpdate`; those and the threads with a person's comment are what modified counts. Nothing in the list moves for a comment alone [docs].
 * What was said on one, which [an assistant asks for](../mcp.md#get_pull_request_comments), is `{project}/_apis/git/repositories/{repository}/pullRequests/{id}/threads`, every thread in one answer. A thread's `status` is `active`, `pending`, `fixed`, `wontFix`, `closed`, `byDesign` or `unknown`, and its `threadContext` holds the file with the line on the changed side in `rightFileStart` or on the base in `leftFileStart`. What Azure DevOps writes itself has a `commentType` of `system`, and a deleted comment stays with `isDeleted` and no content [docs]. A thread's line is the one it was written on, since asking for lines as of the latest push needs an iteration, and nothing says a thread is outdated.


### Queue order

`PATCH build/builds/{id}` with `{"queuePosition":1}`. Azure DevOps documents no verb for this: the run's own page has a Run next button, and `queuePosition` is one of the fields Update Build takes [docs]. `priority`, which is set when a build is queued, is the other candidate and is not what the button is described as changing.

Not checked live: it needs a real organization with a build waiting behind another, which the read tests' sandbox does not have. The live action round exercises the equivalent call for TeamCity only.


### Authentication

Checked 2026-09-16.

 * A personal access token goes as Basic authentication with an empty user name, as in `curl -u :{PAT}` [docs].
 * Microsoft's REST samples send a Microsoft Entra token as `Authorization: Bearer`. The personal access token page says an Entra token works anywhere a personal access token does, and one of its samples passes one to curl as Basic [docs].
 * A personal access token cannot read its own scopes: the PAT Lifecycle Management APIs, like the organization and profile APIs, take Microsoft Entra tokens only [docs].


### Sources

 * [Rate and usage limits](https://learn.microsoft.com/en-us/azure/devops/integrate/concepts/rate-limits)
 * [Use personal access tokens](https://learn.microsoft.com/en-us/azure/devops/organizations/accounts/use-personal-access-tokens-to-authenticate) and [REST API samples](https://learn.microsoft.com/en-us/azure/devops/integrate/get-started/rest/samples)
 * [Builds - List](https://learn.microsoft.com/en-us/rest/api/azure/devops/build/builds/list?view=azure-devops-rest-7.1)
 * [Builds - Update Build](https://learn.microsoft.com/en-us/rest/api/azure/devops/build/builds/update-build?view=azure-devops-rest-7.1), which lists `queuePosition` and `priority` among the fields it takes
 * [Properties - Update Build Properties](https://learn.microsoft.com/en-us/rest/api/azure/devops/build/properties/update-build-properties?view=azure-devops-rest-7.1)
 * [Definitions - List](https://learn.microsoft.com/en-us/rest/api/azure/devops/build/definitions/list?view=azure-devops-rest-7.1)
 * [Pushes - List](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pushes/list?view=azure-devops-rest-7.1)
 * [Runs - List](https://learn.microsoft.com/en-us/rest/api/azure/devops/pipelines/runs/list?view=azure-devops-rest-7.1)
 * [Pull Requests - Get Pull Request](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-requests/get-pull-request?view=azure-devops-rest-7.1) and [Refs - List](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/refs/list?view=azure-devops-rest-7.1)
 * [Pull Request Threads - List](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/pull-request-threads/list?view=azure-devops-rest-7.1)
 * [Repositories - List](https://learn.microsoft.com/en-us/rest/api/azure/devops/git/repositories/list?view=azure-devops-rest-7.1)
 * [BuildHttpClientBase.GetBuildsAsync](https://learn.microsoft.com/en-us/dotnet/api/microsoft.teamfoundation.build.webapi.buildhttpclientbase.getbuildsasync?view=azure-devops-dotnet)
 * [HTTP 203 from the REST API](https://learn.microsoft.com/en-us/answers/questions/559772/azure-devops-rest-api-keep-getting-http-203)
