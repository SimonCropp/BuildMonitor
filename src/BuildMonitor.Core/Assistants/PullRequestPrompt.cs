/// <summary>
/// The text a pull request's AI chip hands an assistant: a review of one the user was asked to
/// review or of their own, or, where their own is held up, a triage of what holds it up.
/// <para>
/// Pure, so it verifies as text, as <see cref="TriagePrompt"/> does. Self contained for the reason
/// that one's single failure is: it lands in whatever assistant the user pastes it into, which may
/// have no connection to BuildMonitor and no tool to call, so it says where to look rather than
/// which tool to ask.
/// </para>
/// </summary>
static class PullRequestPrompt
{
    /// <summary>
    /// Whether the user's own pull request has something holding it up that an assistant can work
    /// through: checks failing, changes asked for, or a conflict. One the user was asked to review
    /// is reviewed whatever state it is in, since the review is what waits on the user; and one of
    /// their own with nothing holding it up is reviewed too, as its reviewers would, since
    /// a triage of nothing sends an assistant looking for a failure that is not there.
    /// </summary>
    public static bool Triages(PullRequest pullRequest) =>
        pullRequest.Role == PullRequestRole.Authored &&
        (pullRequest.Checks == PullRequestChecks.Failing ||
         pullRequest.Review == PullRequestReview.ChangesRequested ||
         pullRequest.Conflicts);

    /// <summary>
    /// What the chip, its menu item and the status line call it.
    /// </summary>
    public static string Label(PullRequest pullRequest) =>
        Triages(pullRequest) ? "Triage" : "Review";

    /// <summary>
    /// How the status line names the prompt, as <see cref="PromptHandoff.Hand"/> takes it.
    /// </summary>
    public static string Subject(PullRequest pullRequest) =>
        $"a {Label(pullRequest).ToLowerInvariant()} prompt for {pullRequest.RepoName}#{pullRequest.Number}";

    /// <param name="directory">The checkout, as <see cref="PullRequestChips.Directory"/> finds it.</param>
    /// <param name="providerId">The connection's service, which decides how its head is fetched.</param>
    public static string Of(PullRequest pullRequest, string directory, string providerId)
    {
        var builder = new StringBuilder();
        builder.Append(Opening(pullRequest));
        builder.Append("\n\n## Pull request\n");
        builder.Append(Entry(pullRequest, directory));
        builder.Append("\n## Steps\n\n");
        builder.Append(Triages(pullRequest) ? TriageSteps(pullRequest) : ReviewSteps(pullRequest, providerId));
        builder.Append(next);
        return builder.ToString().TrimEnd();
    }

    static string Opening(PullRequest pullRequest)
    {
        if (pullRequest.Role == PullRequestRole.Review)
        {
            return "A pull request the user was asked to review. Review it.";
        }

        if (pullRequest.Role == PullRequestRole.Other)
        {
            return "Someone else's pull request, in a repository the user watches. Review it.";
        }

        if (!Triages(pullRequest))
        {
            return "The user's own pull request. Review it as a reviewer would.";
        }

        return $"The user's own pull request, held up: {Join(Holdups(pullRequest))}. Work through it.";
    }

    static IEnumerable<string> Holdups(PullRequest pullRequest)
    {
        if (pullRequest.Checks == PullRequestChecks.Failing)
        {
            yield return "its checks are failing";
        }

        if (pullRequest.Review == PullRequestReview.ChangesRequested)
        {
            yield return "a reviewer asked for changes";
        }

        if (pullRequest.Conflicts)
        {
            yield return $"it conflicts with {pullRequest.BaseBranch}";
        }
    }

    /// <summary>
    /// The checkout is on its own line and unquoted, as the triage prompt has it: it is an absolute
    /// path in the platform's own form, and a Windows one inside markdown loses its separators to
    /// escaping.
    /// </summary>
    static string Entry(PullRequest pullRequest, string directory)
    {
        var builder = new StringBuilder();
        builder.Append($"\n- {pullRequest.RepoName} #{pullRequest.Number}: {pullRequest.Title}\n");
        builder.Append($"  page: {pullRequest.Url}\n");
        builder.Append($"  branch: {Head(pullRequest)} into {pullRequest.BaseBranch}\n");
        if (pullRequest.Author is { Length: > 0 } author)
        {
            builder.Append($"  author: {author}\n");
        }

        builder.Append($"  state: {string.Join(", ", State(pullRequest))}\n");
        builder.Append($"  code: {directory}\n");
        return builder.ToString();
    }

    /// <summary>
    /// The head branch, behind the fork it is in where it is not the repository's own, which is how
    /// the row's hover names it.
    /// </summary>
    static string Head(PullRequest pullRequest)
    {
        if (pullRequest.HeadRepository is { } fork)
        {
            return $"{fork}:{pullRequest.HeadBranch}";
        }

        return pullRequest.HeadBranch;
    }

    static IEnumerable<string> State(PullRequest pullRequest)
    {
        if (pullRequest.Draft)
        {
            yield return "draft";
        }

        yield return pullRequest.Checks switch
        {
            PullRequestChecks.Passing => "checks passing",
            PullRequestChecks.Failing => "checks failing",
            PullRequestChecks.Pending => "checks running",
            _ => "no checks"
        };

        switch (pullRequest.Review)
        {
            case PullRequestReview.Required:
                yield return "review required";
                break;
            case PullRequestReview.Approved:
                yield return "approved";
                break;
            case PullRequestReview.ChangesRequested:
                yield return "changes requested";
                break;
        }

        if (pullRequest.Conflicts)
        {
            yield return $"conflicts with {pullRequest.BaseBranch}";
        }
    }

    /// <summary>
    /// A review needs the change, not the checkout's branch: fetched rather than checked out, so a
    /// checkout with work in progress in it is left as it was, and nothing has to stop and ask.
    /// </summary>
    static string ReviewSteps(PullRequest pullRequest, string providerId) =>
        $"""
         1. Read its description and the discussion so far on its page.
         2. In the `code:` directory, fetch its head without switching branch or touching the working tree: {Fetch(pullRequest, providerId)}. Then diff it against its merge base with `{pullRequest.BaseBranch}` from the remote for {pullRequest.RepoName}.
         3. Review the change: whether it does what it says, what it breaks or misses, its tests, and whether it follows the repository's own conventions.
         4. Report findings, the most important first, each with the file and line it is about. Change no source files, and post nothing on the pull request.

         """;

    /// <summary>
    /// GitHub keeps every pull request's head under a ref of the repository it merges into, a fork's
    /// included, so one fetch from the remote the user already has reaches it. Elsewhere the branch
    /// is fetched by name, from wherever it lives.
    /// </summary>
    static string Fetch(PullRequest pullRequest, string providerId)
    {
        if (providerId == ProviderDescriptors.GitHub.Id)
        {
            return $"`git fetch <remote> pull/{pullRequest.Number}/head`, where `<remote>` is the one for {pullRequest.RepoName}";
        }

        return $"`git fetch <remote> {pullRequest.HeadBranch}`, where `<remote>` is the one for {pullRequest.HeadRepository ?? pullRequest.RepoName}";
    }

    /// <summary>
    /// The checkout under <c>code:</c> is where the user works, so the branch is only switched to
    /// once it has nothing uncommitted, for the reason the build triage's is: a switch, a stash or
    /// a discard can lose what nothing here knows is there.
    /// </summary>
    static string TriageSteps(PullRequest pullRequest)
    {
        List<string> read = ["its description and discussion"];
        if (pullRequest.Checks == PullRequestChecks.Failing)
        {
            read.Add("the logs of its failing checks");
        }

        if (pullRequest.Review == PullRequestReview.ChangesRequested)
        {
            read.Add("the reviews and comments still open");
        }

        List<string> steps =
        [
            $"Read its page: {Join(read)}.",
            $"In the `code:` directory, if it has uncommitted work, stop and tell the user to resolve it before continuing. Otherwise check out `{pullRequest.HeadBranch}` and bring it up to date with {pullRequest.HeadRepository ?? pullRequest.RepoName}."
        ];
        if (pullRequest.Checks == PullRequestChecks.Failing)
        {
            steps.Add("Reproduce each failing check. If one fails for a reason that isn't code (expired credential, runner or agent problem, outage), say so instead.");
        }

        if (pullRequest.Review == PullRequestReview.ChangesRequested)
        {
            steps.Add("Work out what each open review comment asks for, and whether the code already answers it.");
        }

        if (pullRequest.Conflicts)
        {
            steps.Add($"Find where it conflicts with `{pullRequest.BaseBranch}` without touching the working tree, such as with `git merge-tree --write-tree`, and what each side meant.");
        }

        steps.Add("Report findings and suggested fixes. Change no source files, and post nothing on the pull request.");
        var builder = new StringBuilder();
        for (var index = 0; index < steps.Count; index++)
        {
            builder.Append($"{index + 1}. {steps[index]}\n");
        }

        return builder.ToString();
    }

    /// <summary>
    /// The last thing every one of these says, as it is the triage prompt's: what to do with what
    /// was found is the user's call, and on a pull request that includes anything said on it,
    /// which others read.
    /// </summary>
    const string next = "\nThen stop and ask what to do next, with suggestions. No changes, commits, pushes or comments on the pull request without an answer.";

    static string Join(IEnumerable<string> items)
    {
        var parts = items.ToList();
        return parts.Count switch
        {
            1 => parts[0],
            2 => $"{parts[0]} and {parts[1]}",
            _ => $"{string.Join(", ", parts.Take(parts.Count - 1))} and {parts[^1]}"
        };
    }
}
