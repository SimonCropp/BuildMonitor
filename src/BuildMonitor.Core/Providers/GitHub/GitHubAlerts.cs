/// <summary>
/// The open code scanning alerts of the repositories discovery watches. An organization lists those
/// of every repository it has in one request, but only to its owners and security managers, and a
/// user account has no such listing at all, so the rest are asked a repository at a time.
/// <para>
/// GitHub refuses a member the organization's listing with a 404 rather than an empty one, which is
/// what makes falling back safe: an empty answer always means there are none. Of a repository, a
/// 404 is one with no code scanning set up and a 403 one the user cannot write to or whose plan does
/// not include it. Neither is a fault anyone watching builds has to put right, so both read as no
/// alerts rather than as the connection failing.
/// </para>
/// </summary>
static class GitHubAlerts
{
    // The repositories the last discovery watches, whose alerts are the ones asked for.
    const string watchedKey = "github.alert-repositories";

    // Each repository's alerts as last answered, by its full name.
    const string foundKey = "github.alerts";

    /// <summary>
    /// The most pages of a hundred one listing reads, the newest alerts first. Past this a
    /// repository has a backlog to work through on GitHub rather than in a tray.
    /// </summary>
    const int maxPages = 5;

    public static void Watch(ProviderContext context, IEnumerable<GitHubRepository> repositories) =>
        context.Memory.Set(watchedKey, repositories.ToImmutableArray());

    /// <summary>
    /// A listing that fails keeps what it last answered, so one repository GitHub could not serve
    /// does not empty the list of the rest. Only where every one failed is there nothing new to say,
    /// and then it throws, as it does on a refused token or a spent limit, which no other request
    /// would fare better with.
    /// </summary>
    public static async Task<IReadOnlyList<CodeAlert>> Fetch(ProviderContext context, Cancel cancel)
    {
        if (!context.Memory.TryGet<ImmutableArray<GitHubRepository>>(watchedKey, out var watched))
        {
            // Not an empty list, which would say there are no alerts of repositories nobody has listed.
            throw new InvalidOperationException("The repositories have not been listed yet");
        }

        context.Memory.TryGet<ImmutableDictionary<string, ImmutableArray<CodeAlert>>>(foundKey, out var previous);
        previous ??= ImmutableDictionary<string, ImmutableArray<CodeAlert>>.Empty;
        var next = ImmutableDictionary.CreateBuilder<string, ImmutableArray<CodeAlert>>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<(string Name, Exception Exception)>();
        var answered = 0;

        var organizations = watched
            .Where(_ => _.Owner is {Type: "Organization", Login.Length: > 0})
            .GroupBy(_ => _.Owner!.Login, StringComparer.OrdinalIgnoreCase)
            // One repository costs the one request either way, and its own is refused to fewer.
            .Where(_ => _.Count() > 1)
            .ToList();
        var single = watched
            .Except(organizations.SelectMany(_ => _))
            .ToList();
        var ofOrganizations = await Concurrently.Settle(
            organizations,
            Concurrently.Limit,
            (organization, token) => Listing(context, $"orgs/{Uri.EscapeDataString(organization.Key)}/code-scanning/alerts", token),
            cancel);
        for (var index = 0; index < organizations.Count; index++)
        {
            var organization = organizations[index];
            var (listed, exception) = ofOrganizations[index];
            if (exception is not null)
            {
                Failed(organization.Key, exception, organization);
                continue;
            }

            if (listed is null)
            {
                single.AddRange(organization);
                continue;
            }

            answered++;
            var byRepository = listed.ToLookup(_ => _.Repository?.FullName ?? "", StringComparer.OrdinalIgnoreCase);
            foreach (var repository in organization)
            {
                next[repository.FullName] = AlertsOf(context.Connection.Id, repository, byRepository[repository.FullName]);
            }
        }

        // GitHub refuses them to anyone who cannot write to the repository, so those are not asked.
        single.RemoveAll(_ => _.Permissions is {Push: false});
        var ofRepositories = await Concurrently.Settle(
            single,
            Concurrently.Limit,
            (repository, token) => Listing(context, $"repos/{repository.FullName}/code-scanning/alerts", token),
            cancel);
        for (var index = 0; index < single.Count; index++)
        {
            var repository = single[index];
            var (listed, exception) = ofRepositories[index];
            if (exception is not null)
            {
                Failed(repository.FullName, exception, [repository]);
                continue;
            }

            answered++;
            if (listed is not null)
            {
                next[repository.FullName] = AlertsOf(context.Connection.Id, repository, listed);
            }
        }

        if (failures.Count > 0)
        {
            var (name, exception) = failures[0];
            if (answered == 0)
            {
                ExceptionDispatchInfo.Throw(exception);
            }

            Log.Warning(exception, "Listing the code scanning alerts of {Count} on {Connection} failed, {Name} the first, and they keep those last found", failures.Count, context.Connection.Name, name);
        }

        context.Memory.Set(foundKey, next.ToImmutable());
        // By name, since a dictionary's own order is another on every start, and that of the watched
        // moves with each push: a poll that found the same alerts in another order reads as a change.
        return [.. next.OrderBy(_ => _.Key, StringComparer.OrdinalIgnoreCase).SelectMany(_ => _.Value)];

        void Failed(string name, Exception exception, IEnumerable<GitHubRepository> repositories)
        {
            if (exception is RateLimitException or AuthException {Status: HttpStatusCode.Unauthorized})
            {
                ExceptionDispatchInfo.Throw(exception);
            }

            failures.Add((name, exception));
            foreach (var repository in repositories)
            {
                if (previous.TryGetValue(repository.FullName, out var kept))
                {
                    next[repository.FullName] = kept;
                }
            }
        }
    }

    /// <summary>
    /// Every open alert of a listing, or null where GitHub refuses it. With no ref named, GitHub
    /// answers for the default branch, so a pull request's own findings are not among them. An alert
    /// found while the pages are read moves the last of one page to the next, so each is taken once.
    /// </summary>
    static async Task<List<GitHubAlert>?> Listing(ProviderContext context, string path, Cancel cancel)
    {
        var all = new List<GitHubAlert>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var page = 1; page <= maxPages; page++)
        {
            List<GitHubAlert> alerts;
            try
            {
                alerts = await context.Http.Get($"{path}?state=open&per_page=100&page={page}", GitHubContext.Default.ListGitHubAlert, cancel);
            }
            catch (Exception exception) when (exception is HttpRequestException {StatusCode: HttpStatusCode.NotFound} or AuthException {Status: HttpStatusCode.Forbidden})
            {
                return null;
            }

            all.AddRange(alerts.Where(_ => _.HtmlUrl.Length > 0 && seen.Add(_.HtmlUrl)));
            if (alerts.Count < 100)
            {
                break;
            }
        }

        return all;
    }

    static ImmutableArray<CodeAlert> AlertsOf(string connectionId, GitHubRepository repository, IEnumerable<GitHubAlert> alerts) =>
        [.. alerts.Select(_ => AlertOf(connectionId, repository, _))];

    static CodeAlert AlertOf(string connectionId, GitHubRepository repository, GitHubAlert alert)
    {
        var rule = OneLine(alert.Rule?.Id) ?? "";
        var instance = alert.MostRecentInstance;
        var path = OneLine(instance?.Location?.Path);
        int? line = null;
        if (path is not null &&
            instance?.Location?.StartLine is > 0 and var start)
        {
            line = start;
        }

        return new(
            connectionId,
            repository.FullName,
            repository.HtmlUrl,
            alert.Number.ToString(CultureInfo.InvariantCulture),
            rule,
            OneLine(alert.Rule?.Description) ?? (rule.Length > 0 ? rule : "Code scanning alert"),
            SeverityOf(alert.Rule),
            OneLine(alert.Tool?.Name) ?? "code scanning",
            string.IsNullOrWhiteSpace(instance?.Message?.Text) ? null : instance.Message.Text.Trim(),
            path,
            line,
            alert.HtmlUrl,
            alert.CreatedAt);
    }

    /// <summary>
    /// The security rating where the rule has one, as GitHub shows it: CodeQL gives a rule both, and
    /// calls a critical injection an error like any other.
    /// </summary>
    static AlertSeverity SeverityOf(GitHubAlertRule? rule) =>
        (rule?.SecuritySeverityLevel ?? rule?.Severity) switch
        {
            "critical" => AlertSeverity.Critical,
            "high" => AlertSeverity.High,
            "error" => AlertSeverity.Error,
            "medium" => AlertSeverity.Medium,
            "warning" => AlertSeverity.Warning,
            "low" => AlertSeverity.Low,
            "note" => AlertSeverity.Note,
            _ => AlertSeverity.Unrated
        };

    /// <summary>
    /// The text on one line, or null where there is none. A scanner other than CodeQL writes its own
    /// rules, and a description with a line break in it would draw over the row below.
    /// </summary>
    static string? OneLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return string.Join(' ', text.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
    }
}
