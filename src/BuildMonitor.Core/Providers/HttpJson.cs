/// <summary>
/// The one HTTP client shape every provider uses: a base address, a credential applied per
/// <see cref="AuthScheme"/>, JSON in and out through source generated contexts, and the two
/// failures the poller cares about surfaced as their own exceptions.
/// <para>
/// The credential goes on each request on its own, and only on one to the connection's own
/// origin, as <see cref="CredentialHosts"/> rules. As a default header of the client it went with
/// every request, and Jenkins and GoCD hand out absolute URLs written from whatever root URL they
/// were configured with, so the token went to whatever host and scheme the server named.
/// </para>
/// <para>
/// GET responses carrying an ETag are cached, as the value parsed from them, and revalidated with
/// If-None-Match. GitHub answers an unchanged resource with a 304 that does not count against the
/// rate limit, which is what makes polling a hundred repositories every thirty seconds affordable.
/// The cache is the caller's, because this client lives for one poll; see <see cref="ETagCache"/>.
/// So is the <see cref="RateBudget"/> every response is recorded in.
/// </para>
/// </summary>
sealed class HttpJson : IDisposable
{
    /// <summary>
    /// How long a call is given. Azure DevOps delays a throttled request by up to thirty seconds
    /// before answering it, and a thirty second limit turned that delay into an error.
    /// <para>
    /// Armed per call rather than through <see cref="HttpClient.Timeout"/>, which is a deadline for
    /// the whole exchange: under <see cref="HttpCompletionOption.ResponseHeadersRead"/> it stays
    /// armed while the body is read, so a file that takes longer than this to arrive fails however
    /// fast it is arriving. A download re-arms its deadline as each chunk lands, which is what lets
    /// this mean "nothing arrived for 75 seconds" there rather than "it took 75 seconds".
    /// </para>
    /// </summary>
    static TimeSpan defaultTimeout = TimeSpan.FromSeconds(75);

    HttpClient client;
    ETagCache cache;
    RateBudget? budget;
    TimeSpan timeout;
    AuthScheme scheme;
    string? secret;
    string? user;

    public HttpJson(
        HttpMessageHandler handler,
        Uri baseAddress,
        AuthScheme scheme,
        string? secret,
        string? user,
        IEnumerable<KeyValuePair<string, string>>? headers = null,
        ETagCache? cache = null,
        RateBudget? budget = null,
        TimeSpan? timeout = null)
    {
        this.cache = cache ?? new();
        this.budget = budget;
        this.timeout = timeout ?? defaultTimeout;
        this.scheme = scheme;
        this.secret = secret;
        this.user = user;
        client = new(handler, disposeHandler: false)
        {
            BaseAddress = baseAddress,
            // The deadline is each call's, through UnderDeadline, so that a download can hold one
            // open for as long as bytes keep arriving. See defaultTimeout.
            Timeout = Timeout.InfiniteTimeSpan
        };
        var defaultHeaders = client.DefaultRequestHeaders;
        defaultHeaders.UserAgent.ParseAdd("BuildMonitor");
        defaultHeaders.Accept.ParseAdd("application/json");
        if (headers is not null)
        {
            foreach (var (name, value) in headers)
            {
                defaultHeaders.Remove(name);
                defaultHeaders.TryAddWithoutValidation(name, value);
            }
        }
    }

    public Uri BaseAddress => client.BaseAddress!;

    public bool IsCached([Uri] string path) =>
        cache.Contains(Resolve(path).ToString());

    /// <summary>
    /// <paramref name="accept"/> replaces the JSON the client asks for otherwise, for a route that
    /// answers JSON but refuses the Accept an API route wants: GoCD serves its artifact listing
    /// from the file routes, which 404 anything but a type they know.
    /// </summary>
    public Task<T> Get<T>([Uri] string path, JsonTypeInfo<T> info, Cancel cancel, string? accept = null) =>
        GetParsed(path, json: true, (content, token) => Deserialize(content, info, path, token), cancel, accept);

    /// <summary>
    /// A GET whose body is cut down to what <paramref name="keep"/> returns before it is cached, so
    /// the cache holds that between polls rather than the whole parsed body. A body is parsed into
    /// the service's shape, nested objects and all, and the graph of a page of runs is several times
    /// the few fields a build is made from.
    /// </summary>
    public Task<T> Get<TBody, T>([Uri] string path, JsonTypeInfo<TBody> info, Func<TBody, T> keep, Cancel cancel) =>
        GetParsed(path, json: true, async (content, token) => keep(await Deserialize(content, info, path, token)), cancel);

    public Task<string> GetText([Uri] string path, Cancel cancel) =>
        GetParsed(path, json: false, (content, token) => content.ReadAsStringAsync(token), cancel);

    /// <summary>
    /// One header of the answer to a GET, or null when the answer has none. Sent without
    /// If-None-Match even where an ETag is cached: which headers a 304 repeats is up to the service,
    /// and one left off would read as a header the service never sends.
    /// </summary>
    public Task<string?> GetHeader([Uri] string path, string name, Cancel cancel) =>
        UnderDeadline<string?>(
            path,
            cancel,
            async _ =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                using var response = await Exchange(request, HttpCompletionOption.ResponseHeadersRead, _.Token);
                await Throw(response, Resolve(path), _.Token);
                if (!response.Headers.TryGetValues(name, out var values))
                {
                    return null;
                }

                return string.Join(',', values);
            });

    /// <summary>
    /// A build log, as text. Never cached: a log can run to megabytes, and the cache would hold it
    /// for as long as the client lives. <paramref name="accept"/> replaces the JSON the client asks
    /// for otherwise, which one service answers with the log's lines as a JSON array and another
    /// refuses with a 406. A web page is refused as it is where JSON was expected, because a sign
    /// in page or a web app on the clipboard is no log.
    /// </summary>
    public Task<string> GetLog([Uri] string path, Cancel cancel, string? accept = null) =>
        UnderDeadline(
            path,
            cancel,
            async _ =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                if (accept is not null)
                {
                    request.Headers.Accept.ParseAdd(accept);
                }

                using var response = await Exchange(request, HttpCompletionOption.ResponseHeadersRead, _.Token);
                await Throw(response, Resolve(path), _.Token);
                await ThrowIfHtml(response, "a log", _.Token);
                return await response.Content.ReadAsStringAsync(_.Token);
            });

    /// <summary>
    /// A file, copied to <paramref name="destination"/> as it arrives rather than read into memory:
    /// an artifact runs to hundreds of megabytes, and a tray holding one would be paged out before
    /// it finished. Never cached, as a log is not. <paramref name="accept"/> replaces the JSON the
    /// client asks for otherwise, which a file endpoint answers with a 406, or with a description of
    /// the file in place of the file. A web page is refused where a file was expected, because a
    /// sign in page saved as a zip is worse than an error, unless the file is itself a page and
    /// arrived from where it was asked for: see <see cref="IsThePage"/>.
    /// <para>
    /// Stops at <paramref name="maxBytes"/> rather than filling a disk with a build output nobody
    /// asked for. A declared length over the limit is refused before a byte is read; a service that
    /// declares none, as Jenkins does, is caught while copying instead. Returns the bytes written.
    /// </para>
    /// </summary>
    public Task<long> Download([Uri] string path, Stream destination, long maxBytes, Cancel cancel, string? accept = null) =>
        UnderDeadline(
            path,
            cancel,
            async _ =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                // Always replaced, unlike a log's, which may keep the default: the client asks for
                // JSON, and a file endpoint that honours that answers with a description of the file,
                // not the file.
                request.Headers.Accept.ParseAdd(accept ?? "*/*");
                using var response = await Exchange(request, HttpCompletionOption.ResponseHeadersRead, _.Token);
                await Throw(response, Resolve(path), _.Token);
                if (!IsThePage(request.RequestUri!, response))
                {
                    await ThrowIfHtml(response, "a file", _.Token);
                }

                if (response.Content.Headers.ContentLength is { } declared &&
                    declared > maxBytes)
                {
                    throw new ArtifactTooLargeException(declared, maxBytes);
                }

                await using var stream = await response.Content.ReadAsStreamAsync(_.Token);
                // What Stream.CopyTo uses, and under the 85,000 bytes that would put it on the large
                // object heap for the life of the download.
                var buffer = new byte[81920];
                var total = 0L;
                while (true)
                {
                    var read = await stream.ReadAsync(buffer, _.Token);
                    if (read == 0)
                    {
                        return total;
                    }

                    total += read;
                    if (total > maxBytes)
                    {
                        throw new ArtifactTooLargeException(null, maxBytes);
                    }

                    await destination.WriteAsync(buffer.AsMemory(0, read), _.Token);
                    // Pushed out as each chunk lands, so the deadline means "nothing arrived for 75
                    // seconds" rather than "the file took 75 seconds", which no large artifact would
                    // survive.
                    _.CancelAfter(timeout);
                }
            });

    /// <summary>
    /// Whether a web page is the file that was asked for rather than one standing in for it: the
    /// path names a page, as the HTML test and coverage reports builds archive do, and it arrived
    /// from that same address rather than at the end of a redirect, which is how a sign in page
    /// arrives. Every such report was refused as a sign in page saved under its name. A page from
    /// another host is caught before this, as the sign in page it is; see <see cref="SignInPage"/>.
    /// </summary>
    static bool IsThePage(Uri requested, HttpResponseMessage response)
    {
        var path = requested.AbsolutePath;
        if (!path.EndsWith(".html", StringComparison.OrdinalIgnoreCase) &&
            !path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return response.RequestMessage?.RequestUri is { } landed &&
               landed == requested;
    }

    /// <summary>
    /// A GET revalidated against the value cached for its URL, which a 304 hands back without
    /// parsing again. A value of another type counts as nothing cached, and a body is kept only once
    /// it has parsed, so a 304 never answers for one that did not.
    /// </summary>
    Task<T> GetParsed<T>([Uri] string path, bool json, Func<HttpContent, Cancel, Task<T>> parse, Cancel cancel, string? accept = null) =>
        UnderDeadline(
            path,
            cancel,
            async _ =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, path);
                if (accept is not null)
                {
                    request.Headers.Accept.ParseAdd(accept);
                }

                var requested = Resolve(path);
                var key = requested.ToString();
                var cached = cache.TryGet(key, out var entry) &&
                             entry.Value is T;
                if (cached)
                {
                    request.Headers.TryAddWithoutValidation("If-None-Match", entry.ETag);
                }

                using var response = await Exchange(request, HttpCompletionOption.ResponseHeadersRead, _.Token);
                if (response.StatusCode == HttpStatusCode.NotModified &&
                    cached)
                {
                    return (T) entry.Value;
                }

                await Throw(response, requested, _.Token);
                if (json)
                {
                    await ThrowIfHtml(response, "JSON", _.Token);
                }

                var value = await parse(response.Content, _.Token);
                var etag = response.Headers.ETag?.ToString();
                if (etag is not null)
                {
                    cache.Set(key, etag, value!);
                }

                return value;
            });

    public Task<T> Send<T>(HttpMethod method, [Uri] string path, HttpContent? content, JsonTypeInfo<T> info, Cancel cancel) =>
        UnderDeadline(
            path,
            cancel,
            async _ =>
            {
                using var request = new HttpRequestMessage(method, path)
                {
                    Content = content
                };
                using var response = await Exchange(request, HttpCompletionOption.ResponseContentRead, _.Token);
                await Throw(response, Resolve(path), _.Token);
                await ThrowIfHtml(response, "JSON", _.Token);
                return await Deserialize(response.Content, info, path, _.Token);
            });

    public Task Send(HttpMethod method, [Uri] string path, HttpContent? content, Cancel cancel, IEnumerable<KeyValuePair<string, string>>? headers = null) =>
        UnderDeadline(
            path,
            cancel,
            async _ =>
            {
                using var request = new HttpRequestMessage(method, path)
                {
                    Content = content
                };
                if (headers is not null)
                {
                    foreach (var (name, value) in headers)
                    {
                        request.Headers.TryAddWithoutValidation(name, value);
                    }
                }

                using var response = await Exchange(request, HttpCompletionOption.ResponseContentRead, _.Token);
                await Throw(response, Resolve(path), _.Token);
                // Nothing to hand back, but UnderDeadline takes a call that returns a value, which
                // keeps the deadline in one place.
                return true;
            });

    /// <summary>
    /// Sends and reports the status rather than throwing, for the calls whose failure is an
    /// answer: a crumb issuer that does not exist, a build endpoint that wants parameters.
    /// </summary>
    public Task<HttpStatusCode> TrySend(HttpMethod method, [Uri] string path, HttpContent? content, Cancel cancel, IEnumerable<KeyValuePair<string, string>>? headers = null) =>
        UnderDeadline(
            path,
            cancel,
            async _ =>
            {
                using var request = new HttpRequestMessage(method, path)
                {
                    Content = content
                };
                if (headers is not null)
                {
                    foreach (var (name, value) in headers)
                    {
                        request.Headers.TryAddWithoutValidation(name, value);
                    }
                }

                using var response = await Exchange(request, HttpCompletionOption.ResponseContentRead, _.Token);
                var requested = Resolve(path);
                if (response.StatusCode is
                        HttpStatusCode.Unauthorized or
                        HttpStatusCode.Forbidden or
                        HttpStatusCode.TooManyRequests ||
                    SignInPage(response, requested))
                {
                    await Throw(response, requested, _.Token);
                }

                return response.StatusCode;
            });

    public static StringContent Json<T>(T body, JsonTypeInfo<T> info) =>
        new(JsonSerializer.Serialize(body, info), Encoding.UTF8, "application/json");

    public static StringContent Json(string body) =>
        new(body, Encoding.UTF8, "application/json");

    /// <summary>
    /// Runs a call under its deadline: the caller's token, with <see cref="timeout"/> on top. The
    /// call holds it for as long as it holds the response, so the deadline still covers reading the
    /// body the way <see cref="HttpClient.Timeout"/> did, and so a download can push it out per
    /// chunk.
    /// <para>
    /// A deadline that passes is thrown as a <see cref="TimeoutException"/> rather than as the
    /// cancellation the token raises. Every caller reads a cancellation as the app stopping the
    /// call, and lets it through: a probe or a discovery that timed out failed the whole poll where
    /// any other failure of theirs is logged and passed over, and a sign in whose check of the new
    /// token timed out stopped without saying so.
    /// </para>
    /// </summary>
    async Task<T> UnderDeadline<T>([Uri] string path, Cancel cancel, Func<CancelSource, Task<T>> call)
    {
        using var deadline = CancelSource.CreateLinkedTokenSource(cancel);
        deadline.CancelAfter(timeout);
        try
        {
            return await call(deadline);
        }
        catch (OperationCanceledException exception) when (deadline.IsCancellationRequested &&
                                                           !cancel.IsCancellationRequested)
        {
            throw new TimeoutException($"Nothing arrived from {Resolve(path)} for {timeout.TotalSeconds:0} seconds", exception);
        }
    }

    /// <summary>
    /// Sends with the credential on the request itself, and only on a request to the connection's
    /// own origin. The address is resolved against the base address here, as the client would
    /// resolve it, so the address the credential is weighed against is the one it goes to.
    /// </summary>
    async Task<HttpResponseMessage> Exchange(HttpRequestMessage request, HttpCompletionOption completion, Cancel cancel)
    {
        var target = request.RequestUri!;
        if (!target.IsAbsoluteUri)
        {
            target = new(client.BaseAddress!, target);
            request.RequestUri = target;
        }

        if (secret is not null &&
            CredentialHosts.Follows(client.BaseAddress!, target))
        {
            Credential.Apply(request.Headers, scheme, secret, user);
        }

        budget?.Sent();
        var response = await client.SendAsync(request, completion, cancel);
        budget?.Record(response);
        return response;
    }

    Uri Resolve([Uri] string path) =>
        new(client.BaseAddress!, path);

    /// <summary>
    /// Parsed as the body arrives rather than read into an array first, which for a response of a
    /// few hundred kilobytes, as GitHub's runs are, put an array on the large object heap each time.
    /// </summary>
    static async Task<T> Deserialize<T>(HttpContent content, JsonTypeInfo<T> info, [Uri] string path, Cancel cancel)
    {
        try
        {
            await using var stream = await content.ReadAsStreamAsync(cancel);
            return await JsonSerializer.DeserializeAsync(stream, info, cancel) ??
                   throw new HttpRequestException($"Empty response from {path}");
        }
        catch (JsonException exception)
        {
            throw new HttpRequestException($"Unexpected response from {path}: {exception.Message}", exception);
        }
    }

    static async Task Throw(HttpResponseMessage response, Uri requested, Cancel cancel)
    {
        var status = response.StatusCode;
        if (SignInPage(response, requested))
        {
            throw new AuthException($"{(int) status} {response.ReasonPhrase}: answered with a sign in page");
        }

        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var text = await Text(response, cancel);
        var now = DateTimeOffset.UtcNow;
        var observation = RateHeaders.Read(response.Headers, now);
        if (status == HttpStatusCode.TooManyRequests ||
            (status == HttpStatusCode.Forbidden && RateLimited(observation, text)))
        {
            throw new RateLimitException(RetryAfter(observation, now));
        }

        var body = Snippet(text);
        if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            throw new AuthException($"{(int) status} {response.ReasonPhrase}{body}", status);
        }

        throw new HttpRequestException($"{(int) status} {response.ReasonPhrase} from {response.RequestMessage?.RequestUri}{body}", null, status);
    }

    /// <summary>
    /// Azure DevOps refuses a wrong or expired personal access token with a redirect to its sign
    /// in page, or a 203 carrying that page, rather than a 401. The handler follows the redirect,
    /// so the refusal arrived as a successful HTML response, failed JSON parsing, and backed off as
    /// an error instead of asking the user to sign in again.
    /// </summary>
    static bool SignInPage(HttpResponseMessage response, Uri requested)
    {
        if (response.Content.Headers.ContentType?.MediaType != "text/html")
        {
            return false;
        }

        if (response.StatusCode == HttpStatusCode.NonAuthoritativeInformation)
        {
            return true;
        }

        return response is
               {
                   IsSuccessStatusCode: true,
                   RequestMessage.RequestUri: { } landed
               } &&
               !string.Equals(landed.Host, requested.Host, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A server with no route for a path can answer it with a 200 carrying its web app, as
    /// AppVeyor does for some api/account paths, and a server address that points at a web UI or
    /// a proxy gets such a page for every path. Parsed as JSON, the page failed on its opening
    /// angle bracket with an error naming neither the status nor what arrived, and a page sent
    /// with an ETag was cached as a body to revalidate. The exception carries no status, as that
    /// parse failure did, because GitLab reads a GraphQL request failing without one as a server
    /// with no GraphQL and fetches over REST.
    /// </summary>
    static async Task ThrowIfHtml(HttpResponseMessage response, string expected, Cancel cancel)
    {
        if (response.Content.Headers.ContentType?.MediaType != "text/html")
        {
            return;
        }

        var text = await Text(response, cancel);
        throw new HttpRequestException($"{(int) response.StatusCode} {response.ReasonPhrase} from {response.RequestMessage?.RequestUri}: text/html where {expected} was expected{Snippet(text)}");
    }

    /// <summary>
    /// GitHub answers its secondary rate limits with a 403 that leaves the hourly quota untouched,
    /// so remaining is not 0. Read as a refused credential, one burst of requests put the
    /// connection into sign in required and stopped polling until the user acted.
    /// </summary>
    static bool RateLimited(RateObservation observation, string text) =>
        observation.Remaining == 0 ||
        observation.RetryAfter is not null ||
        text.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase) ||
        text.Contains("abuse detection", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The reset is when the whole quota comes back, which only matters once it has run out. A
    /// 429 with quota left is a secondary limit, and waiting for the reset stalled the connection
    /// for up to an hour; with no time named, the poller backs off from a minute instead.
    /// </summary>
    static TimeSpan? RetryAfter(RateObservation observation, DateTimeOffset now)
    {
        if (observation.RetryAfter is { } retryAfter)
        {
            return retryAfter;
        }

        if (observation is
            {
                Remaining: 0,
                Reset: { } reset
            } &&
            reset > now)
        {
            return reset - now;
        }

        return null;
    }

    static async Task<string> Text(HttpResponseMessage response, Cancel cancel)
    {
        try
        {
            return (await response.Content.ReadAsStringAsync(cancel)).Trim();
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// A body that is not JSON, most often an HTML page, runs over many indented lines, and the
    /// message ends up in a connection's status on a single row.
    /// </summary>
    static string Snippet(string text)
    {
        var flat = string.Join(' ', text.Split((char[]?) null, StringSplitOptions.RemoveEmptyEntries));
        if (flat.Length == 0)
        {
            return "";
        }

        return $": {(flat.Length > 200 ? flat[..200] : flat)}";
    }

    public void Dispose() =>
        client.Dispose();
}
