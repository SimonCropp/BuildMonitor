# Troubleshooting


## Logs

The log directory sits beside the installed tool, so it moves with the version:

```
~/.dotnet/tools/.store/buildmonitor/{VERSION}/buildmonitor/{VERSION}/tools/net11.0/any/heads/{RID}/logs
```

The tray menu's "Open logs" and the [About](options.md#about) page open it without any of that. Ten files of a megabyte each are kept.

The log holds information, warnings and errors. Set the `BuildMonitor_LogLevel` environment variable to `Debug` to also log each connection's schedule every poll, a line per repository or pipeline. On a large account that fills the ten files in about an hour, so set it only while chasing a problem.


## The tray is not running

`buildmonitor status` prints the connections and builds, or says nothing answered on the port. Run `buildmonitor` to start it. If it exits at once, the log says why; the usual reasons are settings.json not being readable, or the port being taken by something that is not BuildMonitor. Set the `BuildMonitor_Port` environment variable, or change the port in Options, to use another.

When it says something other than this user's tray answered, the port is held by a BuildMonitor started before an update, by another user's, or by another program. Quit any BuildMonitor running as this user and start it again; if it still says so, use another port.


## An update fails

When `dotnet tool update` fails, the tray's [Update](options.md#update) starts the version that was already installed again, and a notification gives the reason. The whole output is in the log.

On Windows the usual reason is that something is still running from the installed version:

```
Failed to uninstall tool package 'buildmonitor': Access to the path '...\.store\buildmonitor\{VERSION}' is denied.
```

Update stops BuildMonitor's [MCP servers](mcp.md#updating) before it starts, but an assistant session opened in the meantime can start another one. From the command line nothing is stopped for you: quit the tray with `buildmonitor quit`, close the AI assistants using the MCP server, then update:

```
dotnet tool update --global BuildMonitor
```


## A connection says "sign in required"

The credential was refused, or it was accepted but may not read what the connection watches.

 * Refused, a 401: edit the connection and enter a new token, or sign in again. GitHub fine grained tokens and Azure DevOps personal access tokens also expire; check the date.
 * Not allowed, a 403 to the pipeline listing or to every pipeline: the token signs in but lacks a scope or permission. A new token of the same kind fails the same way. [Tokens](auth.md#tokens) lists what each service needs, such as `read_api` for GitLab CI. Test on the connection's page can pass for such a token where it reads only the user; GitLab CI's also reads the project listing, and fails one without `read_api`.

Hover the footer to see what the service answered, which tells the two apart. The [`list_connections`](mcp.md#list_connections) MCP tool returns the same answer as the connection's `error`.


## Builds are missing from a GitHub organization

An organization can keep out OAuth apps its owners have not approved, and every new one does. A connection signed in to through the browser or a device code is an OAuth app, so none of that organization's builds show, though the connection is ok and `gh` or the website shows them. Moving a repository to a new organization has the same effect.

 1. Click Grant access at the bottom of the window, or the text beside it naming the organization, or open [BuildMonitor's authorization](https://github.com/settings/connections/applications/Ov23lidsjnhnW0pniEFX) on GitHub.
 2. Under Organization access, click Grant beside the organization. Someone who does not own it gets Request instead, which asks an owner.
 3. Refresh. There is no need to sign in again.

GitHub leaves such an organization out of what it lists without naming it, so BuildMonitor can only ask about one it already knows of: one where the user has an open pull request whose branch is in the organization's own public repository rather than in a fork. With none open, nothing warns that the organization is missing: check the authorization page.

Until access is granted, only the runs of open pull requests the user made to its public repositories show, and those can be up to half an hour late. If an owner will not approve it, [exclude](filters.md) the organization to be rid of the warning, or use a [personal access token](auth.md#tokens), which this rule does not cover.


## A connection says "rate limited"

The provider asked for a pause. The row says when polling resumes, and Refresh waits for it, because retrying while limited risks the provider blocking the token. When the provider names no time, the pause starts at a minute and doubles while it keeps refusing, up to ten minutes.

A GitHub limit is shared by every tool signed in as the same account, and GitHub also limits bursts of requests a minute, so another tool can use up the quota. Lengthen the poll interval in Options if it keeps happening.


## A build on a quiet repository appears late

A repository, project or pipeline that has not built for a while is checked less often, up to every five minutes on GitHub Actions, GitLab CI and Octopus Deploy, and every thirty on the others, which look for new builds more cheaply in between. Refresh, or a retry from the tray, checks at once. See [Poll intervals](options.md#poll-intervals).


## Settings

`settings.json` in the local application data directory, under `BuildMonitor`: `%LocalAppData%` on Windows, `~/.local/share` on Linux and macOS. It holds no credentials. Set `BuildMonitor_Home` to run with a different directory.


## Reporting a problem

"Raise issue" in the tray menu or on the [About](options.md#about) page opens a new issue with the version, the operating system and the log location filled in. Attach the latest log file.
