# Bitbucket Pipelines

Watches every repository the user is a member of in one workspace.


## Credential

An Atlassian [API token](https://id.atlassian.com/manage-profile/security/api-tokens) with the scopes `read:pipeline:bitbucket`, `write:pipeline:bitbucket`, `read:repository:bitbucket` and `read:workspace:bitbucket`, together with the Atlassian account email. App passwords stopped working in June 2026.

`read:pullrequest:bitbucket` as well lets it say what became of a failed pull request, under [Rows](#rows); without it a failed pull request goes only once the main branch has built since.


## Rows

One per repository, showing its latest pipeline on the repository's main branch, which the repository listing names. Pull request pipelines link to the pull request. A pull request pipeline names the branch it came from as its source rather than as a ref, and is shown on that branch; Bitbucket builds no pull request from a fork.

A pipeline paused on a manual step reads as paused rather than running, since it waits for someone to run the step, which can be days. It is polled as a quiet repository is, rather than every few seconds as a running one, so it shows as running again only when its repository's schedule comes round. It can still be cancelled.

A failed branch whose pull request has been merged, declined or superseded, or which has been deleted, loses its row (see [the window](../tray.md#the-window)). The connection asks Bitbucket: a pull request for its state, and any other branch whether it, or a tag of its name, is still there, and then whether the repository is, since Bitbucket answers a repository the token cannot see with the same 404 as a missing branch. What passed on the same pipeline since a failed tag is asked the same way whether it is a tag, and a newer one takes the row away. A pull request found open or a branch found there is asked about again after ten minutes. Merged, closed or deleted is not asked again, unless the branch builds again.


## Actions

 * Retry starts a new pipeline for the same commit; Bitbucket has no rerun. A pull request pipeline is retried as a pull request pipeline for the same pull request and the same commits of both branches, not as the commit's default pipeline. A tag's pipeline is retried for its tag, and every retry names the pipeline the run ran, so a custom pipeline runs again rather than its branch's
 * Cancel stops a pending or running pipeline
 * Log copies the logs of the failed steps


## Estimates

The countdown comes from the median of the repository's last ten successful pipelines.


## Polling

Bitbucket allows a thousand requests an hour, or the larger limit a workspace reports, and charges one per repository. Requests are budgeted to fit that hour: running and recently built repositories go first, and a quiet repository waits up to thirty minutes.

Once a minute the ten most recently updated repositories are read, which a push moves to the top within seconds, so a pushed repository is fetched at once rather than when its schedule comes round. Pipelines started without a push, such as scheduled and manual runs, wait for the schedule.

A repository whose last five pipelines hold none on its main branch, as a burst of pull requests leaves them, is asked for its newest pipeline on that branch, which leaves out the pull request pipelines targeting it. A repository with none since the [history cutoff](../options.md#show-builds-from-the-last-days) is not asked again for an hour.

After each cycle the failed branches due an answer are asked about, one question a branch however many pipelines failed on it, up to twenty a cycle and eight at a time, each counting against the hourly limit, and none while that is spent. A question that fails is asked again after a minute, doubling, and leaves the connection's health alone.

```mermaid
---
config:
  flowchart:
    wrappingWidth: 400
---
flowchart TD
    wake(["Wake: something is due,<br/>or Refresh, Retry or Cancel"]) --> listed{"Listed repositories in<br/>the last 10 minutes?"}
    listed -- "no" --> discover["GET repositories/{workspace}<br/>as a member, up to 5 pages"]
    listed -- "yes" --> probed{"Probed in the<br/>last minute?"}
    probed -- "no" --> probe["GET the 10 most recently<br/>updated repositories,<br/>sort=-updated_on"]
    probe --> moved{"A repository's<br/>updated_on moved?"}
    moved -- "yes" --> nudge["Fetch that repository<br/>now, then every 30 s<br/>for 3 minutes"]
    discover --> interval["Each repository is polled<br/>as its latest pipelines need"]
    probed -- "yes" --> interval
    moved -- "no" --> interval
    nudge --> interval
    interval --> finishing["Running, from its fastest<br/>recent pipeline to 90 s past<br/>its slowest, or with no<br/>history: every 10 s"]
    interval --> running["Running for less than its<br/>fastest recent pipeline, or<br/>pending: every 30 s, and<br/>again when it reaches that"]
    interval --> overrun["Running over 90 s past<br/>its slowest recent pipeline:<br/>the time beyond that ÷ 10,<br/>30 s to 30 minutes"]
    interval --> quiet["Quiet: the time since<br/>the last pipeline ÷ 30,<br/>30 s to 30 minutes"]
    interval --> failed["Quiet after a failure:<br/>the time since the<br/>last pipeline ÷ 120,<br/>30 s to 30 minutes"]
    finishing --> stretch["Up to 8 times longer while<br/>under a quarter of the<br/>hourly limit is left"]
    running --> stretch
    overrun --> stretch
    quiet --> stretch
    failed --> stretch
    stretch --> due{"Due, and within<br/>1,000 requests an hour,<br/>or the workspace's limit?"}
    due -- "no" --> sleep(["Sleep until a repository,<br/>the probe or the<br/>listing is due"])
    due -- "yes, most urgent first" --> fetch["GET repositories/<br/>{workspace}/{slug}/pipelines,<br/>newest 5, with If-None-Match"]
    fetch -- "200 or 304" --> rows["Update its rows"]
    fetch -- "429" --> pause["Pause the connection<br/>until the limit resets, or<br/>from a minute, doubling"]
    fetch -- "other failure" --> backoff["Back off that repository,<br/>doubling up to 10 minutes"]
    rows --> branches{"A failed branch not<br/>answered for good?"}
    branches -- "yes, up to 20" --> ask["GET its pull request, or<br/>the branch, then a tag of its<br/>name, then the repository"]
    branches -- "no" --> sleep
    ask --> sleep
    pause --> sleep
    backoff --> sleep
```


## API notes

Researched 2026-09-14. [live] means checked with anonymous requests against api.bitbucket.org; [docs] names the evidence. See [Provider APIs](api-comparison.md) for every provider side by side.


### Rate limits

 * 1,000 requests an hour per user, over a rolling hour, for `/2.0/repositories/*` including pipelines [docs].
 * Scaled limits, 1,000 plus 10 per seat above 100 up to 10,000, apply only to workspace, project and repository access tokens on Standard and Premium plans with more than 100 seats. An Atlassian account API token stays at 1,000 [docs].
 * Anonymous requests get 60 an hour per IP address [docs].
 * `X-RateLimit-Limit` lists windows, `60, 60;w=3600`, so read the first number. `X-RateLimit-Reset` is the seconds remaining in the window, not a Unix time: it read 960 at 01:44 UTC [live]. `X-RateLimit-NearLimit` is true below 20% remaining [docs].
 * Past the limit the answer is 429. Whether it carries `Retry-After` is undocumented.


### Conditional requests

 * Repository and pipeline lists send strong ETags and answer `If-None-Match` with 304 [live]. Whether a 304 counts against the limit is undocumented.
 * Anonymous repository lists are cached by CloudFront for 900 seconds, varying on `Authorization` [live].


### Change detection

 * `repositories/{workspace}?role=member&sort=-updated_on&fields=values.slug,values.updated_on` puts the most recently updated repositories first.
 * A push moved `updated_on` within two seconds, and its pipeline appeared 14 seconds after that [live, one sample]. Updating a pull request did not move it, and it sometimes moves with no new commit.


### Batching

None. Pipelines exist only per repository, and no workspace endpoint lists pipelines, commits or activity [docs].


### Quirks

 * The default order of the pipelines list is undocumented; `sort=-created_on` returns the newest first. The other sort keys are `creator.uuid` and `run_creation_date`.
 * `pagelen` is at most 100. Filters include `status`, `trigger_type` (PUSH, MANUAL, SCHEDULED, PARENT_STEP) and `target.*` [docs].


### Branches and pull requests

Checked 2026-09-23.

 * A pull request's `state` is `OPEN`, `MERGED`, `DECLINED` or `SUPERSEDED` [docs, live]. Reading one needs `read:pullrequest:bitbucket` [docs].
 * `refs/branches/{name}` and `refs/tags/{name}` take a name with slashes as it is, or escaped, and answer 404 for one that is not there, as the repository routes do for a repository the token cannot see [live].


### Sources

 * [API request limits](https://support.atlassian.com/bitbucket-cloud/docs/api-request-limits/)
 * [Rate limit troubleshooting](https://support.atlassian.com/bitbucket-cloud/kb/bitbucket-cloud-rate-limit-troubleshooting/)
 * [Scaled rate limits](https://www.atlassian.com/bitbucket/blog/introducing-scaled-rate-limits-for-bitbucket-cloud-api)
 * [OpenAPI specification](https://dac-static.atlassian.com/cloud/bitbucket/swagger.v3.json)
 * [Pipelines API](https://developer.atlassian.com/cloud/bitbucket/rest/api-group-pipelines/)
 * [Pull requests API](https://developer.atlassian.com/cloud/bitbucket/rest/api-group-pullrequests/) and [Refs API](https://developer.atlassian.com/cloud/bitbucket/rest/api-group-refs/)
