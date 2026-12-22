# Travis CI

Watches every active repository the token can see, on travis-ci.com or a Travis CI Enterprise server.


## Credential

An [API token](https://app.travis-ci.com/account/preferences), also shown by `travis token --com`.


## Rows

One per repository, showing its latest build on the repository's default branch, which the repository listing names. Pull request builds link to the pull request, on GitHub, Bitbucket or GitLab as the repository listing says, in that service's own form. The repository, branch and pull request links are on the host each build's commit names, which for a Travis CI Enterprise server is the GitHub Enterprise server it builds from; an Enterprise build whose commit names none has no such links, nor does an Assembla repository, whose pages are under an id Travis does not list. Travis reports a pull request build's branch as the one it targets and names the branch it came from nowhere, so a pull request build is shown as `pull/n`. Travis sends no time a build was queued, and one not yet started, as a restarted build is until an agent takes it, has no start or finish either, so it counts from its last change of state, which is when it was asked for.

A failed branch is asked of a [GitHub connection](github.md#rows), where there is one, whether its pull request was merged or closed or the branch deleted, and loses its row if so. Without one it loses its row once the default branch has built since it failed.


## Actions

 * Retry restarts the build
 * Cancel cancels a queued or running build
 * Log copies the logs of the failed and errored jobs, leaving out jobs allowed to fail

Each build says whether the user may restart and cancel it, and a build that says no offers neither.


## Estimates

The countdown comes from the median of the repository's last ten successful builds.


## Polling

Each repository is fetched on its own schedule (see [Poll intervals](../options.md#poll-intervals)). Travis sends no ETags, so every request returns a full response, and no rate limit headers, so a limit is only seen when a request is refused; the pause then starts at a minute and doubles. Once a minute the repositories are listed with the newest builds first, each with its last started build, and a repository whose last started build changed is fetched at once rather than when its schedule comes round, which for a quiet repository is up to thirty minutes. A build created but not yet started shows once it starts. The repositories are read a hundred at a time, to the last page or to two thousand repositories, past which the rest are left out and the log says so.

A repository whose last five builds hold none on its default branch, as a burst of pull requests leaves them, is asked for its newest build there, by branch and by every event but a pull request's. A repository with none since the [history cutoff](../options.md#show-builds-from-the-last-days) is not asked again for an hour.

```mermaid
---
config:
  flowchart:
    wrappingWidth: 400
---
flowchart TD
    wake(["Wake: something is due,<br/>or Refresh, Retry or Cancel"]) --> listed{"Listed repositories in<br/>the last 10 minutes?"}
    listed -- "no" --> discover["GET repos?repository.active=true,<br/>100 a page, up to 20 pages"]
    listed -- "yes" --> probed{"Probed in the<br/>last minute?"}
    probed -- "no" --> probe["GET repos, newest builds<br/>first, with each one's<br/>last started build"]
    probe --> moved{"A last started build<br/>changed its id<br/>or state?"}
    moved -- "yes" --> nudge["Fetch that repository<br/>now, then every 30 s<br/>for 3 minutes"]
    discover --> interval["Each repository is polled<br/>as its latest builds need"]
    probed -- "yes" --> interval
    moved -- "no" --> interval
    nudge --> interval
    interval --> finishing["Started, from its fastest<br/>recent build to 90 s past<br/>its slowest, or with no<br/>history: every 10 s"]
    interval --> running["Started for less than its<br/>fastest recent build, or<br/>created or queued: every<br/>30 s, and again when it<br/>reaches that"]
    interval --> overrun["Started over 90 s past<br/>its slowest recent build:<br/>the time beyond that ÷ 10,<br/>30 s to 30 minutes"]
    interval --> quiet["Quiet: the time since<br/>the last build ÷ 30,<br/>30 s to 30 minutes"]
    interval --> failed["Quiet after a failed or<br/>errored build: the time<br/>since it ÷ 120,<br/>30 s to 30 minutes"]
    finishing --> due{"Due?"}
    running --> due
    overrun --> due
    quiet --> due
    failed --> due
    due -- "no" --> sleep(["Sleep until a repository,<br/>the probe or the<br/>listing is due"])
    due -- "yes, most urgent first,<br/>up to 8 at a time" --> fetch["GET repo/{slug}/builds,<br/>the last 5 with<br/>their commits"]
    fetch -- "200" --> rows["Update its rows"]
    fetch -- "429" --> pause["Pause the connection<br/>for Retry-After, or from<br/>a minute, doubling"]
    fetch -- "other failure" --> backoff["Back off that repository,<br/>doubling up to 10 minutes"]
    rows --> sleep
    pause --> sleep
    backoff --> sleep
```


## API notes

Researched 2026-09-14. [live] means checked with anonymous requests against api.travis-ci.com; [docs] and [source] name the evidence. See [Provider APIs](api-comparison.md) for every provider side by side.


### Rate limits

2,000 requests a minute per token, and 500 a minute per IP address without one [source]. Successful responses carry no rate limit headers [live], and a 429 carries `Retry-After` only if the server enabled it, which it does not by default [source].


### Conditional requests

None, although CORS exposes an `Etag` header [live]. A build with its commit is about 3.6 KB.


### Change detection

 * `repos?repository.active=true&sort_by=current_build:desc&include=repository.last_started_build` puts the repositories with the newest builds first. The sort key is undocumented but works [live, source].
 * `current_build` is deprecated in favour of `last_started_build`, and neither includes builds created but not yet started [docs, live].
 * `/builds` returns only builds started by the token's own user [source].


### Batching

None beyond one build per repository.


### Quirks

 * A request without a login answers 403 `login_required` [live].
 * A build has no `created_at`, and its commit has no author unless requested with `include=build.commit` [live].
 * A repository names no address on the host it is on [docs]. The only one is its commits' `compare_url`, the compare, commit or pull request page GitHub's webhook gave, which push, pull request, `api` and `cron` builds all carry [live].


### Permissions

Checked 2026-09-16. A token has no scopes and acts as its user.

 * An object with permissions carries `@permissions` in any representation but the minimal one, and a listing renders its builds in the standard one [docs, source].
 * A build's are `read`, `cancel`, `restart` and `prioritize`. `cancel` and `restart` are the checks the cancel and restart endpoints make, from the user's rights on the repository [source].


### Sources

 * [builds](https://developer.travis-ci.com/resource/builds), [repository](https://developer.travis-ci.com/resource/repository), [repositories](https://developer.travis-ci.com/resource/repositories) and [the payload format](https://developer.travis-ci.com/format)
 * Source: [attack.rb](https://github.com/travis-ci/travis-api/blob/master/lib/travis/api/attack.rb), [builds.rb](https://github.com/travis-ci/travis-api/blob/master/lib/travis/api/v3/queries/builds.rb), [repositories.rb](https://github.com/travis-ci/travis-api/blob/master/lib/travis/api/v3/queries/repositories.rb), [model_renderer.rb](https://github.com/travis-ci/travis-api/blob/master/lib/travis/api/v3/model_renderer.rb), [permissions/build.rb](https://github.com/travis-ci/travis-api/blob/master/lib/travis/api/v3/permissions/build.rb) and [rack-attack](https://github.com/rack/rack-attack)
