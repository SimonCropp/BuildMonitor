# GitLab CI

Watches every project the user is a member of, or the projects of one group and its subgroups.


## Credential

A [personal access token](https://gitlab.com/-/user_settings/personal_access_tokens) with `api`, or `read_api` to only watch, sent in the `PRIVATE-TOKEN` header; a project or group access token works the same way. Or sign in with PKCE or the device flow, once an application is registered; a self hosted GitLab needs its own application, whose id goes in the connection. A sign in's token is sent as `Authorization: Bearer`, the only header GitLab finds an OAuth token in. See [Authentication](../auth.md).

Test reads the user, then the project listing polling reads, of the group where one is entered. A token with only `read_user` reads the user but not the listing, so Test fails and names the scope it needs; saved anyway, the connection would show sign in required. Where the token's scopes can be read, Test also says whether it can retry and cancel or only watch: from `personal_access_tokens/self` for an access token, and `oauth/token/info` for a sign in's. A fine grained token holds its rights outside its scopes, and Test says nothing about them.


## Rows

One per project, showing its latest pipeline on the project's default branch, which the project listing names. Merge request pipelines show the merge request number and link to it. A merge request pipeline's ref is the merge request's, so it is shown on the branch it came from instead, as `namespace:branch` when that is in a fork. GraphQL names it; over REST, which names neither, the merge request is asked for once, and its source project too when that is a fork, and what GraphQL named is used without asking, so a row does not move to another branch when the connection goes from one to the other. A merge request that cannot be read, or one from a fork the token cannot see, is shown as `merge-requests/n`.

A failed branch whose merge request has been merged or closed, or which has been deleted, loses its row (see [the window](../tray.md#the-window)). The connection asks its server: a merge request for its state, and any other branch whether it, or a tag of its name, is still there, and then whether the project is, since GitLab answers a project the token cannot see with the same 404 as a missing branch. What passed on the same pipeline since a failed tag is asked the same way whether it is a tag, and a newer one takes the row away. A merge request found open or a branch found there is asked about again after ten minutes. Merged, closed or deleted is not asked again, unless the branch builds again.


## Actions

 * Retry retries the failed jobs of the pipeline
 * Cancel cancels a pending or running pipeline
 * Log copies the traces of the failed jobs, leaving out jobs allowed to fail

A token with `read_api` and not `api`, pasted or from a sign in, offers neither Retry nor Cancel, and the connection shows as watch only in [Connections](../connections.md). Nor does a project where the user is only a Reporter, unless the user is an administrator.


## Estimates

The countdown comes from the median of the project's last ten successful pipelines.


## Polling

The pipelines of fifty projects at a time come from one GraphQL request, instead of a request per project and another per running pipeline, so the whole connection is fetched on one schedule (see [Poll intervals](../options.md#poll-intervals)). A project GraphQL leaves out of its answer is fetched over REST, eight projects at a time. A server without GraphQL, which answers it with a 404 or with something that is not JSON, or one that refuses the query outright, as a GitLab without one of its fields does, is fetched over REST for an hour before GraphQL is asked again. A query that ran into an error on the way, as one that times out does, is fetched over REST for that poll only, and a request that gets no answer fails the poll, as a REST one would. GitLab.com allows 2,000 authenticated requests a minute, and counts a 304 as one.

The project listing is read a hundred at a time, to its last page or to two thousand projects, past which the rest are left out and the log says so; entering a group watches fewer.

Each project's last five pipelines can all be merge requests'. A project left without one on its default branch is asked over REST for its newest pipeline on that ref, which leaves out the merge request pipelines; one with none since the [history cutoff](../options.md#show-builds-from-the-last-days) is not asked again for an hour.

After each cycle the failed branches due an answer are asked about, one question a branch however many pipelines failed on it, up to twenty a cycle and eight at a time. A question that fails is asked again after a minute, doubling, and leaves the connection's health alone.

```mermaid
---
config:
  flowchart:
    wrappingWidth: 400
---
flowchart TD
    wake(["Wake: the connection is due,<br/>or Refresh, Retry or Cancel"]) --> listed{"Listed projects in<br/>the last 10 minutes,<br/>with this token?"}
    listed -- "no" --> discover["GET user and the token's<br/>scopes, then projects with<br/>Reporter access or above,<br/>or the group's, subgroups<br/>included, and again with<br/>Developer access"]
    listed -- "yes" --> interval["One schedule for every<br/>project, set by the busiest"]
    discover --> interval
    interval --> finishing["A pipeline running from its<br/>fastest recent run to 90 s<br/>past its slowest, or with<br/>no history: every 10 s"]
    interval --> running["A pending pipeline, or one<br/>running for less than its<br/>fastest recent run: every<br/>30 s, and again when it<br/>reaches that"]
    interval --> overrun["A pipeline running over<br/>90 s past its slowest<br/>recent run: the time beyond<br/>that ÷ 10, 30 s to 5 minutes"]
    interval --> quiet["Otherwise the shortest of<br/>each project's time since<br/>its last pipeline ÷ 30,<br/>or ÷ 120 when that failed,<br/>30 s to 5 minutes"]
    finishing --> due{"Due?"}
    running --> due
    overrun --> due
    quiet --> due
    due -- "no" --> sleep(["Sleep until the connection<br/>or the listing is due"])
    due -- "yes" --> failed{"GraphQL failed in<br/>the last hour?"}
    failed -- "no" --> query["GET graphql: the last<br/>5 pipelines of up to<br/>50 projects a request,<br/>with If-None-Match"]
    failed -- "yes" --> rest
    query -- "200 or 304" --> missing{"GraphQL failed, or<br/>left a project out?"}
    missing -- "yes" --> rest["GET projects/{id}/pipelines<br/>for each, 8 at a time, and<br/>each running one for its times"]
    missing -- "no" --> rows["Update the rows"]
    rest --> rows
    query -- "429" --> pause["Pause the connection<br/>for Retry-After"]
    query -- "other failure" --> backoff["Back off the connection,<br/>doubling up to 10 minutes"]
    rest -- "failure" --> backoff
    rows --> branches{"A failed branch not<br/>answered for good?"}
    branches -- "yes, up to 20" --> ask["GET its merge request, or<br/>the branch, then a tag of<br/>its name, then the project"]
    branches -- "no" --> sleep
    ask --> sleep
    pause --> sleep
    backoff --> sleep
```


## API notes

Researched 2026-09-14. [live] means checked with anonymous requests against gitlab.com; [docs] and [source] name the evidence. See [Provider APIs](api-comparison.md) for every provider side by side.


### Rate limits

 * GitLab.com allows authenticated API requests 2,000 a minute per user, unauthenticated ones 500 a minute per IP address, and all traffic 2,000 a minute per IP address. Some endpoints are tighter: `GET /projects` 2,000 per ten minutes, `GET /groups/:id/projects` 600 a minute, and `GET /projects/:id` 400 a minute [docs].
 * Self managed servers have these limits off by default [docs].
 * Every response carries `RateLimit-Limit`, `RateLimit-Name`, `RateLimit-Observed`, `RateLimit-Remaining` and `RateLimit-Reset`, a Unix time [live]. A 429 adds `RateLimit-ResetTime`, an HTTP date, and `Retry-After` [docs]. The limits on the Projects, Groups and Users APIs send no informational headers [docs].


### Conditional requests

The pipelines list, a single pipeline, events and GraphQL over GET send weak ETags that digest the body, and answer `If-None-Match` with 304. A 304 still counts against the limit: `RateLimit-Remaining` fell from 499 to 498 [live].


### Change detection

 * `GET /events?scope=all&action=pushed` lists pushes across every project the user can see, with `read_api`, `read_user` or `api` [docs, source]. It misses scheduled, triggered and manual pipelines, and merge trains.
 * A project's `last_activity_at` updates at most once an hour, and pipelines do not touch it [source].
 * A project's `updated_at` moves with a push at most every five minutes, and with any change to the project [source].
 * `GET /pipelines`, from GitLab 19.3, returns only pipelines the user started [docs].


### Batching

GraphQL over GET returns the latest pipelines of many projects in one request, and sends ETags and 304 [live]. For example:

```
api/graphql?query={projects(ids:[…],first:50){nodes{id pipelines(first:5){nodes{id iid status ref sha name createdAt startedAt finishedAt user{name}}}}}}
```

A page holds at most 100 nodes, a query at most 10,000 characters, and a request times out after 30 seconds [docs]. 100 projects with 5 pipelines each is a complexity of about 40 against a limit of 250 [source]. A 200 can still carry `errors`.


### Quirks

 * The pipelines list has no `started_at`, `finished_at`, `duration` or `user`; only a single pipeline does [live, docs].
 * `membership=true` includes projects where the user is only a Guest. Their pipelines need `read_pipeline` and answer 403; `min_access_level=20`, Reporter, leaves them out [docs, source].
 * A project with CI/CD turned off is listed all the same, and its pipelines answer 403 whatever the role [source]. Not checked live. A project that refuses has no builds and the rest are fetched; only when every project refuses, and GraphQL answered for none, is the refusal taken as the token's.


### Branches and merge requests

Checked 2026-09-23.

 * A project is found by its whole path in place of its id, escaped as one segment: `projects/group%2Fproject` [docs, live].
 * A merge request's `state` is `opened`, `closed`, `locked` or `merged`; locked is one in the middle of being merged [docs, live].
 * `repository/branches/{branch}` and `repository/tags/{tag}` take the name escaped, slashes too, and answer `404 Branch Not Found` or `404 Tag Not Found`. A project the token cannot see is `404 Project Not Found` on the same routes, so only the message tells the two apart [live].


### Permissions

Checked 2026-09-16.

 * `GET personal_access_tokens/self` describes the token a request was made with, `scopes` included, and refuses any token that is not a personal, project or group access token [docs, source]. A granular token, `granular: true`, holds its rights outside its scopes [source].
 * An OAuth token is found only in `Authorization: Bearer` or the `access_token` parameter. A token in `PRIVATE-TOKEN` is looked up only as an access token, so an OAuth token there is refused [docs, source].
 * `GET oauth/token/info` reports an OAuth token's scopes as the array `scope`. It sits beside `api/v4`, under the same relative URL root [docs, source].
 * Retrying and cancelling need the `api` scope and the Developer role or above; a Reporter can do neither. A project can restrict cancelling further, and a protected branch needs the right to merge to it [docs].
 * `min_access_level=30` lists the projects where the user holds Developer or above through a membership, so an administrator's other projects are left out [source]. `GET user` sends `is_admin` only to an administrator [source].


### Sources

 * [GitLab.com rate limits](https://docs.gitlab.com/user/gitlab_com/)
 * [User and IP rate limits](https://docs.gitlab.com/administration/settings/user_and_ip_rate_limits/)
 * [Pipelines API](https://docs.gitlab.com/api/pipelines/), [Projects API](https://docs.gitlab.com/api/projects/), [Events API](https://docs.gitlab.com/api/events/) and [GraphQL API](https://docs.gitlab.com/api/graphql/)
 * [Merge requests API](https://docs.gitlab.com/api/merge_requests/), [Branches API](https://docs.gitlab.com/api/branches/) and [Tags API](https://docs.gitlab.com/api/tags/)
 * [Permissions](https://docs.gitlab.com/user/permissions/)
 * [Personal access tokens API](https://docs.gitlab.com/api/personal_access_tokens/) and [OAuth 2.0 identity provider API](https://docs.gitlab.com/api/oauth2/)
 * Source: [event.rb](https://github.com/gitlabhq/gitlabhq/blob/master/app/models/event.rb), [events_finder.rb](https://github.com/gitlabhq/gitlabhq/blob/master/app/finders/events_finder.rb), [pipeline_type.rb](https://github.com/gitlabhq/gitlabhq/blob/master/app/graphql/types/ci/pipeline_type.rb), [projects_resolver.rb](https://github.com/gitlabhq/gitlabhq/blob/master/app/graphql/resolvers/projects_resolver.rb), [pipelines.rb](https://github.com/gitlabhq/gitlabhq/blob/master/lib/api/ci/pipelines.rb), [auth_finders.rb](https://github.com/gitlabhq/gitlabhq/blob/master/lib/gitlab/auth/auth_finders.rb), [self_information.rb](https://github.com/gitlabhq/gitlabhq/blob/master/lib/api/personal_access_tokens/self_information.rb), [personal_access_token.rb](https://github.com/gitlabhq/gitlabhq/blob/master/lib/api/entities/personal_access_token.rb), [users.rb](https://github.com/gitlabhq/gitlabhq/blob/master/lib/api/users.rb), [projects_finder.rb](https://github.com/gitlabhq/gitlabhq/blob/master/app/finders/projects_finder.rb) and [token_info_controller.rb](https://github.com/gitlabhq/gitlabhq/blob/master/app/controllers/oauth/token_info_controller.rb)
