# Octopus Deploy

Watches the deployments of every project in one space: the default space, or the one the connection names.


## Server

The URL of the Octopus server, such as `https://octopus.example.com`. A server entered without a scheme is taken as https, so use `http://octopus.example.com` when the server is not on TLS. When Octopus runs under a virtual directory, include the path, such as `https://octopus.example.com/octopus`. Leave off `/api`, which is added for every request.


## Credential

An [API key](https://octopus.com/docs/api/authentication/create-an-api-key), created under Profile, My API Keys.


## Rows

One per project, showing the latest deployment. The project stands in for the repository, so each row is named after its project rather than grouped under the space, and being a project rather than a repository it is plain text rather than a link; the logo opens the project. The environment stands in for the branch and the release version for the run number, so another environment whose latest deployment is running, queued or failed gets a row of its own, as another branch does on a build service.

Passing deployments are grouped under the project group the server files their project in, so a family of projects deployed together takes one row rather than one each. The group names are read with the projects, once per discovery rather than per poll, from `{space}/projectgroups`; a key that may not list them loses the grouping and nothing else, and those projects group by their own names as they did before. A prefix named in [Options](../options.md) still wins, being the one of the two someone typed.

<img src="../../src/BuildMonitor.Windows.Tests/MonitorFormTests.ProjectGroup.verified.png">



## Authors

Octopus names nobody: a deployment a pipeline started is the service account's, whoever the release was really for. A release whose notes are JSON holding an `AzureDevOpsRequestedForId` names that person instead:

```json
{ "AzureDevOpsRequestedForId": "d1a80549-4d1f-642e-b5d5-9eca49ca5e24" }
```

The pipeline that creates the release writes them. Notes that are anything else, as a person's are, name nobody and are left alone.

Nothing in Octopus can turn that id into a name, because Azure DevOps minted it. It is named from what the other connections have seen, so a row names the person once a build of theirs has been fetched, and no one before that. See [Authors](../authors.md).

A release's notes are read once each, when a deployment of it first shows, and remembered for as long as the tray runs. A space whose releases carry no such notes pays one request per release seen and nothing after.


## Actions

 * Cancel cancels a queued or executing task
 * Log copies the deployment task's log

There is no retry: Octopus refuses to re-run a deployment task.

Cancel is offered only where the user has the TaskCancel permission for the deployment's project and environment. A user without it anywhere in the space shows as watch only in [Connections](../connections.md).


## Estimates

Octopus reports the progress and the estimated time remaining of an executing task, and that drives the bar and the countdown.


## Polling

One dashboard request returns the current and previous deployment of every project to every environment, instead of separate requests for environments, deployments and tasks, so the whole space is fetched on one schedule (see [Poll intervals](../options.md#poll-intervals)). A project's newest five of those are kept, and past them the newest to each other environment, so a project deployed often to its first environments still shows a failed deployment to its last. An executing deployment costs one more request, for its progress. When a large server limits how many projects its dashboard returns, the separate requests are used instead until the projects are next listed, reading the environments once in that time and fetching the tasks missing from the tasks page fifty at a time. The space's deployments are read a page at a time, newest first, until every project has its last five, the listing runs out, a page reaches back past the [history cutoff](../options.md#show-builds-from-the-last-days), or ten pages more have been read, so a project that deploys often cannot fill the page and leave a quieter one with nothing.

The spaces, projects and project groups are read a hundred at a time, to the last page or to two thousand, past which the rest are left out and the log says so.

```mermaid
---
config:
  flowchart:
    wrappingWidth: 400
---
flowchart TD
    wake(["Wake: the connection is due,<br/>or Refresh or Cancel"]) --> listed{"Listed projects in<br/>the last 10 minutes,<br/>with this key?"}
    listed -- "no" --> discover["GET users/me, spaces and<br/>the user's permissions in<br/>the space, then spaces and<br/>the projects of the default<br/>or named space"]
    listed -- "yes" --> interval["One schedule for every<br/>project, set by the busiest"]
    discover --> interval
    interval --> finishing["A deployment executing with<br/>90 s or less left, up to 90 s<br/>over, or no estimate:<br/>every 10 s"]
    interval --> running["A queued deployment, or<br/>one executing with more<br/>than 90 s left: every 30 s"]
    interval --> overrun["A deployment executing<br/>over 90 s past Octopus's<br/>estimate: the time beyond<br/>that ÷ 10, 30 s to 5 minutes"]
    interval --> quiet["Otherwise the shortest of<br/>each project's time since<br/>its last deployment ÷ 30,<br/>or ÷ 120 when that failed,<br/>30 s to 5 minutes"]
    finishing --> due{"Due?"}
    running --> due
    overrun --> due
    quiet --> due
    due -- "no" --> sleep(["Sleep until the connection<br/>or the listing is due"])
    due -- "yes" --> known{"Cut short by ProjectLimit<br/>since the projects<br/>were listed?"}
    known -- "no" --> fetch["GET {space}/dashboard/dynamic,<br/>the current and previous<br/>deployment of every project<br/>to every environment"]
    known -- "yes" --> separately
    fetch -- "200" --> limited{"Cut short by<br/>ProjectLimit?"}
    limited -- "yes" --> separately["GET environments, once until<br/>the projects are listed again,<br/>then deployments, page by<br/>page until each project has<br/>its share, and tasks, and the<br/>tasks missing from that<br/>page by id"]
    limited -- "no" --> executing{"A deployment<br/>executing?"}
    separately --> executing
    executing -- "yes" --> details["GET its task details<br/>for progress and time left"]
    executing -- "no" --> rows["Update the rows"]
    details --> rows
    fetch -- "failure" --> backoff["Back off the connection,<br/>doubling up to 10 minutes"]
    rows --> sleep
    backoff --> sleep
```


## API notes

Researched 2026-09-14. [live] means checked with anonymous requests against the Octopus Cloud samples instance, which refuses API reads without a key; [docs] names the evidence. See [Provider APIs](api-comparison.md) for every provider side by side.


### Rate limits

None published, and no rate limit headers [live]. `Server-Timing: total;dur=…` shows how long the server took.


### Conditional requests

None seen: the API root sends `Cache-Control: private` and no ETag [live]. Endpoints behind a key are untested.


### Batching

 * `/api/{space}/dashboard/dynamic{?projects,environments,includePrevious}` returns the current and previous deployment for every project and environment in one request, each with `ProjectId`, `EnvironmentId`, `TenantId`, `ReleaseVersion`, `DeploymentId`, `TaskId`, `State` and times [docs]. It has no task description and no rerun or cancel links, and `ProjectLimit` and `IsFiltered` say when it was cut short.
 * `tasks?ids=a,b,c` fetches several tasks in one request [live].


### Change detection

 * `tasks?name=Deploy&take=1` returns the newest deployment task, and `TotalCounts` per state.
 * `/api/events?spaces=…&eventCategories=DeploymentQueued,DeploymentStarted,DeploymentSucceeded,DeploymentFailed&from=…` lists deployment events, and needs the EventView permission [docs].


### Quirks

Links are URI templates. A task's details link is `Details{?verbose,tail,ranges}` [docs], so expand or strip the template before requesting it. `verbose=false` and a small `tail` shrink the response, which otherwise carries the whole log tree.


### Permissions

Checked 2026-09-16. An API key has no scopes and acts as its user.

 * `users/{id}/permissions?spaces={space}&includeSystem=true` lists each space permission with every grant of it, each with its space and any restriction to projects, environments, tenants or project groups. `IsPermissionsComplete` says whether the requesting user could see all of it [OctopusClients].
 * Cancelling a task needs `TaskCancel`, which can be restricted to projects, environments and tenants [OctopusClients].
 * A grant that is not restricted is not answered with an empty list. Each kind carries a sentinel id instead: `projects-all`, `environments-all`, `tenants-all`, and `projectgroups-unrelated` for a permission project groups do not scope. Read as ids of their own, they match no deployment, so the row offers no cancel and the connection reports Unknown rather than Change.
 * A grant scoped to a project group is expanded into the projects in it, so the project group ids never say what a grant reaches. A group holding no projects leaves the project ids empty, which is the one case where an empty list means no project rather than every one.
 * Whether a system administrator's grants in a space are listed is not documented.


### Sources

 * [REST API](https://octopus.com/docs/octopus-rest-api)
 * [Auditing](https://octopus.com/docs/security/users-and-teams/auditing)
 * Go client: [dashboard](https://pkg.go.dev/github.com/OctopusDeploy/go-octopusdeploy/v2/pkg/dashboard), [tasks](https://pkg.go.dev/github.com/OctopusDeploy/go-octopusdeploy/v2/pkg/tasks) and [events](https://pkg.go.dev/github.com/OctopusDeploy/go-octopusdeploy/v2/pkg/events)
 * [OctopusClients](https://github.com/OctopusDeploy/OctopusClients): `TaskResourceCollection.cs`, `TaskRepository.cs` and its canned task responses, and `UserPermissionSetResource.cs`, `UserPermissionRestriction.cs`, `UserPermissionsRepository.cs` and `Permission.cs`
 * [Dashboard performance on large installs](https://github.com/OctopusDeploy/Issues/issues/2850)
