using System.Text.Json;
using MongoDB.Bson;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data.Json;

namespace PaperTrade.Api.DataProviders;

public sealed class CboeProvider
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromHours(24);

    private readonly Func<string, CancellationToken, Task<string?>> fetcher;
    private readonly AppConfig config;
    private readonly ILogger<CboeProvider> logger;
    private readonly TimeProvider timeProvider;
    private readonly SemaphoreSlim gate = new(1, 1);

    private BsonArray? symbolList;
    private DateTimeOffset? lastUpdated;

    public CboeProvider(IHttpClientFactory httpClientFactory, AppConfig config, ILogger<CboeProvider> logger)
        : this(
            async (url, ct) =>
            {
                var client = httpClientFactory.CreateClient("cboe");
                using var response = await client.GetAsync(url, ct);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }
                return await response.Content.ReadAsStringAsync(ct);
            },
            config,
            logger,
            TimeProvider.System)
    {
    }

    internal CboeProvider(
        Func<string, CancellationToken, Task<string?>> fetcher,
        AppConfig config,
        ILogger<CboeProvider> logger,
        TimeProvider timeProvider)
    {
        this.fetcher = fetcher;
        this.config = config;
        this.logger = logger;
        this.timeProvider = timeProvider;
    }

    public async Task<BsonValue> GetInitAsync(CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (symbolList is not null && lastUpdated is { } updated && now - updated <= CacheDuration)
            {
                return symbolList;
            }

            if (string.IsNullOrWhiteSpace(config.CboeListApi))
            {
                return BsonNull.Value;
            }

            string? payload;
            try
            {
                payload = await fetcher(config.CboeListApi, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("CBOE symbol book fetch failed: {Message}", ex.Message);
                return BsonNull.Value;
            }

            if (string.IsNullOrWhiteSpace(payload))
            {
                return BsonNull.Value;
            }

            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                    !doc.RootElement.TryGetProperty("data", out var dataProp) ||
                    dataProp.ValueKind != JsonValueKind.Array)
                {
                    return BsonNull.Value;
                }

                var result = new BsonArray();
                foreach (var element in dataProp.EnumerateArray())
                {
                    if (element.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                    {
                        continue;
                    }
                    result.Add(BsonJson.FromJson(element));
                }

                symbolList = result;
                lastUpdated = now;
                return result;
            }
            catch (JsonException ex)
            {
                logger.LogWarning("CBOE symbol book parse failed: {Message}", ex.Message);
                return BsonNull.Value;
            }
        }
        finally
        {
            gate.Release();
        }
    }
}
