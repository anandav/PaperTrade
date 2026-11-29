using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Data.Json;

namespace PaperTrade.Api.DataProviders;

public sealed record NseRequestOptions(string? Referer = null, string? WarmPath = null);

public sealed record NseHttpResponse(int StatusCode, IReadOnlyList<string> SetCookies, string Body);

public sealed partial class NseClient : IDisposable
{
    public const string NseHome = "https://www.nseindia.com/";
    public const int MaxAttempts = 3;
    public static readonly TimeSpan CookieTtl = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan RetryBaseDelay = TimeSpan.FromMilliseconds(750);

    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36";

    private static readonly (string Name, string Value)[] BrowserHeaders =
    [
        ("User-Agent", UserAgent),
        ("Accept-Language", "en-US,en;q=0.9"),
        ("Accept-Encoding", "gzip, deflate, br"),
        ("Connection", "keep-alive"),
        ("Upgrade-Insecure-Requests", "1"),
        ("Sec-Fetch-Dest", "document"),
        ("Sec-Fetch-Mode", "navigate"),
        ("Sec-Fetch-Site", "none"),
        ("Sec-Fetch-User", "?1"),
        ("sec-ch-ua", "\"Chromium\";v=\"122\", \"Not(A:Brand\";v=\"24\", \"Google Chrome\";v=\"122\""),
        ("sec-ch-ua-mobile", "?0"),
        ("sec-ch-ua-platform", "\"Windows\""),
    ];

    [GeneratedRegex(@"symbol=\z|symbol=&")]
    private static partial Regex EmptySymbolPattern();

    private readonly TtlCache ttlCache;
    private readonly ILogger<NseClient> logger;
    private readonly TimeProvider timeProvider;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly Func<HttpRequestMessage, CancellationToken, Task<NseHttpResponse>>? httpSender;
    private readonly Func<string, NseRequestOptions?, CancellationToken, Task<BsonValue?>>? rawOverride;
    private readonly HttpClient? ownedClient;
    private readonly SemaphoreSlim sessionGate = new(1, 1);
    private readonly object cookieGate = new();

    private string? nseCookies;
    private DateTimeOffset nseCookieFetchedAt;

    public NseClient(TtlCache ttlCache, ILogger<NseClient> logger)
    {
        this.ttlCache = ttlCache;
        this.logger = logger;
        timeProvider = TimeProvider.System;
        delayAsync = Task.Delay;
        ownedClient = CreateHttpClient();
        httpSender = SendWithHttpClientAsync;
    }

    internal NseClient(
        TtlCache ttlCache,
        Func<HttpRequestMessage, CancellationToken, Task<NseHttpResponse>> httpSender,
        ILogger<NseClient> logger,
        TimeProvider? timeProvider = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null)
    {
        this.ttlCache = ttlCache;
        this.httpSender = httpSender;
        this.logger = logger;
        this.timeProvider = timeProvider ?? TimeProvider.System;
        this.delayAsync = delayAsync ?? ((_, _) => Task.CompletedTask);
    }

    internal NseClient(
        TtlCache ttlCache,
        Func<string, NseRequestOptions?, CancellationToken, Task<BsonValue?>> rawOverride,
        ILogger<NseClient> logger)
    {
        this.ttlCache = ttlCache;
        this.rawOverride = rawOverride;
        this.logger = logger;
        timeProvider = TimeProvider.System;
        delayAsync = (_, _) => Task.CompletedTask;
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private async Task<NseHttpResponse> SendWithHttpClientAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var response = await ownedClient!.SendAsync(request, cancellationToken);
        var setCookies = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToArray() : [];
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return new NseHttpResponse((int)response.StatusCode, setCookies, body);
    }

    public static string ParseSetCookieHeader(IEnumerable<string>? setCookie)
    {
        if (setCookie is null)
        {
            return "";
        }
        var parts = new List<string>();
        foreach (var raw in setCookie)
        {
            var first = Js.Trim((raw ?? "").Split(';')[0]);
            if (first.Length > 0)
            {
                parts.Add(first);
            }
        }
        return string.Join("; ", parts);
    }

    public static string MergeCookies(string? existing, IEnumerable<string>? setCookie)
    {
        var order = new List<string>();
        var map = new Dictionary<string, string>(StringComparer.Ordinal);

        void Apply(string text)
        {
            foreach (var segment in text.Split(';'))
            {
                var pair = Js.Trim(segment);
                if (pair.Length == 0)
                {
                    continue;
                }
                var idx = pair.IndexOf('=', StringComparison.Ordinal);
                if (idx > 0)
                {
                    var key = pair[..idx];
                    var val = pair[(idx + 1)..];
                    if (!map.ContainsKey(key))
                    {
                        order.Add(key);
                    }
                    map[key] = val;
                }
            }
        }

        Apply(existing ?? "");
        Apply(ParseSetCookieHeader(setCookie));

        return string.Join("; ", order.Select(k => $"{k}={map[k]}"));
    }

    public void ClearSession()
    {
        lock (cookieGate)
        {
            nseCookies = null;
            nseCookieFetchedAt = default;
        }
    }

    private (string? Cookies, DateTimeOffset FetchedAt) ReadCookies()
    {
        lock (cookieGate)
        {
            return (nseCookies, nseCookieFetchedAt);
        }
    }

    private void WriteCookies(string cookies, DateTimeOffset fetchedAt)
    {
        lock (cookieGate)
        {
            nseCookies = cookies;
            nseCookieFetchedAt = fetchedAt;
        }
    }

    private void MergeResponseCookies(IReadOnlyList<string> setCookies, DateTimeOffset now)
    {
        if (setCookies.Count == 0)
        {
            return;
        }
        lock (cookieGate)
        {
            nseCookies = MergeCookies(nseCookies, setCookies);
            nseCookieFetchedAt = now;
        }
    }

    public async Task<BsonValue?> GetDataAsync(string? url, NseRequestOptions? options = null, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(url))
        {
            logger.LogError("NSE getData skipped: url is empty or null");
            return null;
        }
        if (EmptySymbolPattern().IsMatch(url) || url.Contains("symbol=%20", StringComparison.Ordinal))
        {
            logger.LogError("NSE getData skipped: empty symbol in url {Url}", url);
            return null;
        }

        var sharedTask = ttlCache.GetOrFetchAsync(url, async () =>
        {
            logger.LogInformation("NSE fetch: {Url}", url);
            if (rawOverride is not null)
            {
                return await rawOverride(url, options, CancellationToken.None);
            }
            return await FetchFromNseAsync(url, 0, options, CancellationToken.None);
        });
        return await sharedTask.WaitAsync(cancellationToken);
    }

    internal async Task<string?> EnsureSessionAsync(string? warmPath, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var (cached, fetchedAt) = ReadCookies();
        if (!string.IsNullOrEmpty(cached) && now - fetchedAt < CookieTtl)
        {
            logger.LogDebug("NSE session: using cached cookies");
            return cached;
        }

        await sessionGate.WaitAsync(cancellationToken);
        try
        {
            now = timeProvider.GetUtcNow();
            (cached, fetchedAt) = ReadCookies();
            if (!string.IsNullOrEmpty(cached) && now - fetchedAt < CookieTtl)
            {
                logger.LogDebug("NSE session: using cached cookies");
                return cached;
            }

            logger.LogInformation("NSE session: warming home page");
            using var homeReq = BuildBrowserRequest(
                NseHome,
                accept: "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
            var home = await SendTimedAsync(homeReq, cancellationToken);
            logger.LogInformation("NSE session home status {Status} cookieCount={CookieCount}", home.StatusCode, home.SetCookies.Count);
            var cookie = ParseSetCookieHeader(home.SetCookies);

            if (!string.IsNullOrEmpty(warmPath))
            {
                var warmUrl = warmPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? warmPath
                    : $"https://www.nseindia.com{warmPath}";
                logger.LogInformation("NSE session: warming quote page {WarmUrl}", warmUrl);
                using var warmReq = BuildBrowserRequest(
                    warmUrl,
                    accept: "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
                    referer: NseHome,
                    cookie: cookie,
                    secFetchSite: "same-origin");
                var warm = await SendTimedAsync(warmReq, cancellationToken);
                cookie = MergeCookies(cookie, warm.SetCookies);
                logger.LogInformation(
                    "NSE session warm status {Status} cookieCount={CookieCount}",
                    warm.StatusCode,
                    cookie.Length > 0 ? cookie.Split(';').Length : 0);
            }

            if (string.IsNullOrEmpty(cookie))
            {
                logger.LogWarning("NSE session: no usable cookies after warm-up");
                return null;
            }

            WriteCookies(cookie, now);
            var names = cookie.Split(';').Select(p => Js.Trim(p.Split('=')[0])).Where(n => n.Length > 0);
            logger.LogInformation("NSE session: cookies ready [{Names}]", string.Join(", ", names));
            return cookie;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested || ex is not OperationCanceledException)
        {
            logger.LogError("NSE session warm-up failed: {Message}", ex.Message);
            return null;
        }
        finally
        {
            sessionGate.Release();
        }
    }

    internal async Task<BsonValue?> FetchFromNseAsync(string url, int attemptNo, NseRequestOptions? options, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                var cookies = await EnsureSessionAsync(options?.WarmPath, cancellationToken);
                using var request = BuildApiRequest(url, options?.Referer ?? NseHome, cookies);
                var response = await SendTimedAsync(request, cancellationToken);

                MergeResponseCookies(response.SetCookies, timeProvider.GetUtcNow());

                if (response.StatusCode is >= 200 and < 300)
                {
                    var parsed = ParseBody(response.Body);
                    if (attemptNo > 0)
                    {
                        logger.LogInformation("NSE fetch ok after retry url={Url} status={Status} attempt={Attempt}", url, response.StatusCode, attemptNo + 1);
                    }
                    else
                    {
                        logger.LogDebug("NSE fetch ok url={Url} status={Status} hasData={HasData}", url, response.StatusCode, Js.Truthy(parsed));
                    }
                    return parsed;
                }

                var retriableStatus = response.StatusCode is 403 or 429 or (>= 500 and < 600);
                var preview = response.Body.Length > 220 ? response.Body[..220] : response.Body;
                logger.LogError(
                    "NSE fetch failed url={Url} status={Status} attempt={Attempt}/{Max} retriable={Retriable} data={Data}",
                    url,
                    response.StatusCode,
                    attemptNo + 1,
                    MaxAttempts,
                    retriableStatus,
                    preview);

                if (retriableStatus && attemptNo < MaxAttempts - 1)
                {
                    if (response.StatusCode is 403 or 429)
                    {
                        ClearSession();
                    }
                    var delay = RetryBaseDelay * (attemptNo + 1);
                    logger.LogWarning(
                        "NSE retrying after HTTP error url={Url} status={Status} nextAttempt={Next} delayMs={Delay}",
                        url,
                        response.StatusCode,
                        attemptNo + 2,
                        (int)delay.TotalMilliseconds);
                    await delayAsync(delay, cancellationToken);
                    attemptNo++;
                    continue;
                }

                return null;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                logger.LogError(
                    "NSE fetch exception url={Url} message=timeout attempt={Attempt}/{Max} retriable=True",
                    url,
                    attemptNo + 1,
                    MaxAttempts);
                if (attemptNo < MaxAttempts - 1)
                {
                    ClearSession();
                    var delay = RetryBaseDelay * (attemptNo + 1);
                    logger.LogWarning(
                        "NSE retrying after exception url={Url} message=timeout nextAttempt={Next} delayMs={Delay} sessionCleared=True",
                        url,
                        attemptNo + 2,
                        (int)delay.TotalMilliseconds);
                    await delayAsync(delay, cancellationToken);
                    attemptNo++;
                    continue;
                }
                return null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var isTimeout = ex.Message.Contains("timeout", StringComparison.OrdinalIgnoreCase);
                var retriable = ex is HttpRequestException or IOException || isTimeout;
                logger.LogError(
                    "NSE fetch exception url={Url} message={Message} attempt={Attempt}/{Max} retriable={Retriable}",
                    url,
                    ex.Message,
                    attemptNo + 1,
                    MaxAttempts,
                    retriable);
                if (retriable && attemptNo < MaxAttempts - 1)
                {
                    if (isTimeout)
                    {
                        ClearSession();
                    }
                    var delay = RetryBaseDelay * (attemptNo + 1);
                    logger.LogWarning(
                        "NSE retrying after exception url={Url} message={Message} nextAttempt={Next} delayMs={Delay} sessionCleared={Cleared}",
                        url,
                        ex.Message,
                        attemptNo + 2,
                        (int)delay.TotalMilliseconds,
                        isTimeout);
                    await delayAsync(delay, cancellationToken);
                    attemptNo++;
                    continue;
                }
                return null;
            }
        }
    }

    private async Task<NseHttpResponse> SendTimedAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(RequestTimeout);
        return await httpSender!(request, cts.Token);
    }

    private static BsonValue ParseBody(string body)
    {
        if (string.IsNullOrEmpty(body))
        {
            return new BsonString("");
        }
        try
        {
            using var doc = JsonDocument.Parse(body);
            return BsonJson.FromJson(doc.RootElement);
        }
        catch (JsonException)
        {
            return new BsonString(body);
        }
    }

    private static HttpRequestMessage BuildBrowserRequest(
        string url,
        string accept,
        string? referer = null,
        string? cookie = null,
        string? secFetchSite = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (name, value) in BrowserHeaders)
        {
            if (name == "Sec-Fetch-Site" && secFetchSite is not null)
            {
                req.Headers.TryAddWithoutValidation(name, secFetchSite);
            }
            else
            {
                req.Headers.TryAddWithoutValidation(name, value);
            }
        }
        req.Headers.TryAddWithoutValidation("Accept", accept);
        if (!string.IsNullOrEmpty(referer))
        {
            req.Headers.TryAddWithoutValidation("Referer", referer);
        }
        if (!string.IsNullOrEmpty(cookie))
        {
            req.Headers.TryAddWithoutValidation("Cookie", cookie);
        }
        return req;
    }

    private static HttpRequestMessage BuildApiRequest(string url, string referer, string? cookies)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        foreach (var (name, value) in BrowserHeaders)
        {
            var effective = name switch
            {
                "Sec-Fetch-Dest" => "empty",
                "Sec-Fetch-Mode" => "cors",
                "Sec-Fetch-Site" => "same-origin",
                _ => value,
            };
            req.Headers.TryAddWithoutValidation(name, effective);
        }
        req.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
        req.Headers.TryAddWithoutValidation("Referer", referer);
        req.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
        if (!string.IsNullOrEmpty(cookies))
        {
            req.Headers.TryAddWithoutValidation("Cookie", cookies);
        }
        return req;
    }

    public void Dispose()
    {
        ownedClient?.Dispose();
        sessionGate.Dispose();
    }
}
