using System.Text.RegularExpressions;

/// <summary>
/// What an assistant is told when it connects. It names tools and a prompt, so a rename would
/// leave it sending the assistant after something the server no longer has.
/// </summary>
public class McpInstructionsTests
{
    [Test]
    public Task WhatItSays() =>
        Verify(McpInstructions.Text)
            .Snapshot(
                """
                BuildMonitor watches the user's CI builds and deployments on AppVeyor, Azure DevOps, Bitbucket Pipelines, GitHub Actions, GitLab CI, GoCD, Jenkins, Octopus Deploy, TeamCity and Travis CI, across every connection the user has set up. Questions about builds, pipelines, CI runs, failures or deployments usually mean these, even when BuildMonitor is not named: "what's building?", "is main green?", "why did the release fail?".

                Start from list_builds, or list_failing for failures. A pipeline's build is its run on the default branch; its pull requests and other branches that are running, queued or failed are listed too, marked otherBranch, and one of those failing is not its pipeline failing, so list_failing leaves them out. list_builds leaves passing builds out unless a filter or includePassing asks for them, and counts them instead, so an unfiltered list holds only what is running, queued or failed. Each build they return has a key, which get_build, list_runs, get_build_log, wait_for_build, retry_build, cancel_build, run_build_next and open_build_in_browser take. list_builds gives each build's status and timing only: get_build has its commit, author and links, and, where its repository is checked out on this machine, a directory, the path of that checkout, which list_failing's builds carry too. Read a failure's log with get_build_log before deciding what caused it. A key names the latest run on its branch: to read an older one, such as an earlier failure list_runs lists, pass its run number as run to get_build, get_build_log or download_build_artifacts. Where the log points at a file the run published, such as a test report or a crash dump, download_build_artifacts writes that build's artifacts and its whole log to a local directory for you to read from disk. When several builds fail, compare their logs before investigating each: one shared workflow or dependency often breaks many.

                The builds are as of the tray's last poll. To tell the user when a build finishes, call wait_for_build, which returns once it has. A running build is already polled often near when it should finish, so it needs no refresh. A pipeline that has been quiet is polled less often. After a push, wait_for_build with commit, the commit pushed, finds the push's run however long ago it finished and has the tray poll it if it has not, and with wholePush waits for every pipeline the push started; after retry_build, which runs the same commit again, pass nextRun instead. To list a push's run instead, call refresh with the key of one of its builds, then list again after a few seconds: refresh returns before the poll has run. Missing or stale builds for a service usually mean its connection is failing, and list_connections says why. Only the user can sign in again, from the tray.

                Use retry_build, cancel_build and run_build_next only when asked, not to test a theory: they change the user's CI. run_build_next only suits a build still waiting on a service that can reorder its queue, which the build's canRunNext says. To work through several failures at once, the user can run the triage prompt.

                list_pull_requests lists the open pull requests waiting on the user: those they were asked to review, and their own. Use it for "what should I review?" or "where are my pull requests?". Each carries a directory where its repository is checked out on this machine, to review from. get_pull_request_comments takes one's url and reads what its reviewers said, and which of their threads are still open.

                list_code_scanning_alerts lists what code scanning, such as CodeQL, has found on the default branch of the repositories the user watches. Use it for "any security alerts?" or "what did CodeQL find?": no build says, since a scan passes whatever it finds.
                """);

    [Test]
    public async Task EveryToolItNamesIsOneTheServerHas()
    {
        var tools = typeof(BuildTools)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(_ => _.GetCustomAttribute<McpServerToolAttribute>()!.Name)
            .ToList();
        var named = Regex.Matches(McpInstructions.Text, @"\b[a-z]+(?:_[a-z]+)+\b")
            .Select(_ => _.Value)
            .Distinct()
            .ToList();

        await Assert.That(named).IsNotEmpty();
        await Assert.That(named.Except(tools)).IsEmpty();
    }

    /// <summary>
    /// The instructions a channel adds name only tools the channel's server has, and explain every
    /// kind of event it sends, which its tags name and nothing else does.
    /// </summary>
    [Test]
    public async Task TheChannelInstructionsNameWhatTheChannelSends()
    {
        var tools = new[] { typeof(BuildTools), typeof(ChannelTools) }
            .SelectMany(_ => _.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Select(_ => _.GetCustomAttribute<McpServerToolAttribute>()!.Name)
            .ToList();
        var named = Regex.Matches(McpInstructions.Channel, @"\b[a-z]+(?:_[a-z]+)+\b")
            .Select(_ => _.Value)
            .Distinct()
            .ToList();

        await Assert.That(named.Except(tools).Except(ChannelText.Kinds)).IsEmpty();
        await Assert.That(ChannelText.Kinds.Except(named)).IsEmpty();
    }

    [Test]
    public async Task ThePromptItNamesIsOneTheServerHas()
    {
        var prompts = typeof(BuildPrompts)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(_ => _.GetCustomAttribute<McpServerPromptAttribute>()!.Name);

        await Assert.That(McpInstructions.Text).Contains("the triage prompt");
        await Assert.That(prompts).Contains("triage");
    }
}
