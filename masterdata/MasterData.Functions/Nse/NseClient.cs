using System.Net;
using Microsoft.Extensions.Logging;

namespace MasterData.Functions.Nse;

public sealed class NseFetchException(string message) : Exception(message);

public sealed class NseClient : IDisposable
{
    private const string Home = "https://www.nseindia.com/";
    private const int MaxAttempts = 3;
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SessionTtl = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan RetryBaseDelay = TimeSpan.FromMilliseconds(750);
    private const string UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36";

    private readonly ILogger<NseClient> _logger;
    private readonly SemaphoreSlim _sessionLock = new(1, 1);
    private HttpClient _http;
    private DateTime _sessionReadyAt = DateTime.MinValue;

    public NseClient(ILogger<NseClient> logger)
    {
        _logger = logger;
        _http = CreateClient();
    }

    public async Task<string> GetStringAsync(string url, bool isCsv, CancellationToken cancellationToken)
    {
        string lastError = "no attempt made";
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            await EnsureSessionAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept", isCsv ? "text/csv,text/plain,*/*" : "application/json, text/plain, */*");
            request.Headers.TryAddWithoutValidation("Referer", Home);
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "empty");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "cors");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "same-origin");
            request.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            try
            {
                using var response = await _http.SendAsync(request, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    var body = await response.Content.ReadAsStringAsync(timeout.Token);
                    if (attempt > 1)
                    {
                        _logger.LogInformation("NSE fetch ok after retry {Url} attempt {Attempt}", url, attempt);
                    }
                    return body;
                }

                var status = (int)response.StatusCode;
                lastError = $"HTTP {status}";
                var retriable = status == 403 || status == 429 || status >= 500;
                _logger.LogWarning("NSE fetch failed {Url} status {Status} attempt {Attempt}/{Max}", url, status, attempt, MaxAttempts);
                if (!retriable)
                {
                    break;
                }
                if (status == 403 || status == 429)
                {
                    ResetSession();
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                lastError = $"timeout after {RequestTimeout.TotalSeconds:0} s";
                _logger.LogWarning("NSE fetch timed out {Url} attempt {Attempt}/{Max}", url, attempt, MaxAttempts);
                ResetSession();
            }
            catch (HttpRequestException ex)
            {
                lastError = ex.Message;
                _logger.LogWarning("NSE fetch error {Url} attempt {Attempt}/{Max}: {Message}", url, attempt, MaxAttempts, ex.Message);
            }

            if (attempt < MaxAttempts)
            {
                await Task.Delay(RetryBaseDelay * attempt, cancellationToken);
            }
        }
        throw new NseFetchException($"{url}: {lastError}");
    }

    private async Task EnsureSessionAsync(CancellationToken cancellationToken)
    {
        if (DateTime.UtcNow - _sessionReadyAt < SessionTtl)
        {
            return;
        }
        await _sessionLock.WaitAsync(cancellationToken);
        try
        {
            if (DateTime.UtcNow - _sessionReadyAt < SessionTtl)
            {
                return;
            }
            using var request = new HttpRequestMessage(HttpMethod.Get, Home);
            request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Dest", "document");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Mode", "navigate");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-Site", "none");
            request.Headers.TryAddWithoutValidation("Sec-Fetch-User", "?1");
            request.Headers.TryAddWithoutValidation("Upgrade-Insecure-Requests", "1");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(RequestTimeout);
            try
            {
                using var response = await _http.SendAsync(request, timeout.Token);
                _logger.LogInformation("NSE session warm-up status {Status}", (int)response.StatusCode);
                _sessionReadyAt = DateTime.UtcNow;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                _logger.LogWarning("NSE session warm-up failed: {Message}", ex.Message);
            }
        }
        finally
        {
            _sessionLock.Release();
        }
    }

    private void ResetSession()
    {
        var old = _http;
        _http = CreateClient();
        _sessionReadyAt = DateTime.MinValue;
        old.Dispose();
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            CookieContainer = new CookieContainer(),
            UseCookies = true,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = 5,
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        };
        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "en-US,en;q=0.9");
        return client;
    }

    public void Dispose()
    {
        _http.Dispose();
        _sessionLock.Dispose();
    }
}
