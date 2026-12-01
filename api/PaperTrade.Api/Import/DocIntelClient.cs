using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Import;

public interface IDocIntelClient
{
    Task<string> AnalyzeLayoutAsync(byte[] bytes, CancellationToken ct = default);
}

public sealed class DocIntelClient : IDocIntelClient
{
    private const string ApiVersion = "2024-11-30";
    private const int PollTimeoutMs = 60000;
    private const int DefaultRetryMs = 1000;
    private const int MaxRetryMs = 5000;

    private readonly IHttpClientFactory httpClientFactory;
    private readonly ICognitiveTokenProvider tokenProvider;
    private readonly AppConfig config;
    private readonly ILogger<DocIntelClient> logger;
    private readonly Func<TimeSpan, CancellationToken, Task> delayAsync;
    private readonly TimeProvider timeProvider;

    [ActivatorUtilitiesConstructor]
    public DocIntelClient(
        IHttpClientFactory httpClientFactory,
        ICognitiveTokenProvider tokenProvider,
        AppConfig config,
        ILogger<DocIntelClient> logger)
        : this(httpClientFactory, tokenProvider, config, logger, null, null)
    {
    }

    public DocIntelClient(
        IHttpClientFactory httpClientFactory,
        ICognitiveTokenProvider tokenProvider,
        AppConfig config,
        ILogger<DocIntelClient> logger,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        TimeProvider? timeProvider = null)
    {
        this.httpClientFactory = httpClientFactory;
        this.tokenProvider = tokenProvider;
        this.config = config;
        this.logger = logger;
        this.delayAsync = delayAsync ?? Task.Delay;
        this.timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<string> AnalyzeLayoutAsync(byte[] bytes, CancellationToken ct = default)
    {
        var endpoint = (config.AzureDocIntelEndpoint ?? "").TrimEnd('/');
        var token = await tokenProvider.GetTokenAsync(ct);
        var url = $"{endpoint}/documentintelligence/documentModels/prebuilt-layout:analyze?api-version={ApiVersion}&outputContentFormat=markdown";

        var client = httpClientFactory.CreateClient("docintel");
        var payload = JsonSerializer.Serialize(
            new Dictionary<string, string> { ["base64Source"] = Convert.ToBase64String(bytes) },
            JsonDefaults.Options);

        using var startRequest = new HttpRequestMessage(HttpMethod.Post, url);
        startRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        startRequest.Content = new StringContent(payload, Encoding.UTF8, "application/json");

        using var startResponse = await client.SendAsync(startRequest, ct);
        if (startResponse.StatusCode != HttpStatusCode.Accepted)
        {
            var body = await ReadBodySafelyAsync(startResponse, ct);
            logger.LogWarning(
                "Document Intelligence analyze rejected status={Status} body={Body}",
                (int)startResponse.StatusCode,
                body.Length > 500 ? body[..500] : body);
            throw ReadFailed();
        }

        var operationUrl = startResponse.Headers.TryGetValues("Operation-Location", out var opValues)
            ? opValues.FirstOrDefault()
            : null;
        if (string.IsNullOrWhiteSpace(operationUrl))
        {
            logger.LogWarning("Document Intelligence analyze missing Operation-Location header");
            throw ReadFailed();
        }

        var deadline = timeProvider.GetUtcNow() + TimeSpan.FromMilliseconds(PollTimeoutMs);
        var wait = GetRetryAfter(startResponse);
        while (timeProvider.GetUtcNow() < deadline)
        {
            await delayAsync(wait, ct);
            using var pollRequest = new HttpRequestMessage(HttpMethod.Get, operationUrl);
            pollRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

            using var pollResponse = await client.SendAsync(pollRequest, ct);
            if (!pollResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Document Intelligence poll failed status={Status}", (int)pollResponse.StatusCode);
                throw ReadFailed();
            }

            var pollBody = await pollResponse.Content.ReadAsStringAsync(ct);
            using var doc = JsonDocument.Parse(pollBody);
            var root = doc.RootElement;
            var status = root.TryGetProperty("status", out var statusProp) && statusProp.ValueKind == JsonValueKind.String
                ? statusProp.GetString()
                : null;

            if (status == "succeeded")
            {
                string? content = null;
                var pages = 0;
                if (root.TryGetProperty("analyzeResult", out var analyzeResult) && analyzeResult.ValueKind == JsonValueKind.Object)
                {
                    if (analyzeResult.TryGetProperty("content", out var contentProp) && contentProp.ValueKind == JsonValueKind.String)
                    {
                        content = contentProp.GetString();
                    }
                    if (analyzeResult.TryGetProperty("pages", out var pagesProp) && pagesProp.ValueKind == JsonValueKind.Array)
                    {
                        pages = pagesProp.GetArrayLength();
                    }
                }
                logger.LogDebug("Document Intelligence pages: {Pages}", pages);
                return content ?? "";
            }

            if (status == "failed")
            {
                var errorText = root.TryGetProperty("error", out var errorProp) ? errorProp.ToString() : "";
                logger.LogWarning("Document Intelligence analyze failed error={Error}", errorText);
                throw ReadFailed();
            }

            wait = GetRetryAfter(pollResponse);
        }

        logger.LogWarning("Document Intelligence analyze timed out");
        throw ReadFailed();
    }

    private static ApiException ReadFailed() =>
        new(StatusCodes.Status502BadGateway, "Could not read the document. Try again or upload a CSV.");

    private static TimeSpan GetRetryAfter(HttpResponseMessage response)
    {
        if (response.Headers.TryGetValues("Retry-After", out var values))
        {
            var raw = values.FirstOrDefault();
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) &&
                double.IsFinite(seconds) &&
                seconds > 0)
            {
                return TimeSpan.FromMilliseconds(Math.Min(seconds * 1000.0, MaxRetryMs));
            }
        }
        return TimeSpan.FromMilliseconds(DefaultRetryMs);
    }

    private static async Task<string> ReadBodySafelyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return "";
        }
    }
}
