using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Common;
using PaperTrade.Api.Data.Json;

namespace PaperTrade.Api.Data;

public sealed partial class MasterDataService : IHostedService
{
    public const string Exchange = "NSE";
    public static readonly string[] Kinds = ["indices", "fo_stocks", "currency", "lotsizes", "equities"];
    public static readonly TimeSpan CacheTtl = TimeSpan.FromHours(6);
    public static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(10);

    private static readonly string[] Months = ["JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC"];

    [GeneratedRegex(@"^(\d{4})-(\d{2})")]
    private static partial Regex ExpiryMonthPattern();

    public sealed record DatasetEntry(BsonArray Data, BsonValue FetchedOn, string Source, int? Version, DateTimeOffset? LoadedAt);
    public sealed record DatasetStatus(string Kind, string Source, int Count, BsonValue FetchedOn);
    private sealed record LotSizeIndex(BsonArray Source, Dictionary<string, BsonDocument> Map);

    private readonly bool isConfigured;
    private readonly Func<string[], CancellationToken, Task<List<BsonDocument>>>? storeLoader;
    private readonly BsonDocument seedDoc;
    private readonly ILogger<MasterDataService> logger;
    private readonly TimeProvider timeProvider;
    private readonly ConcurrentDictionary<string, DatasetEntry> cache = new(StringComparer.Ordinal);
    private readonly object gate = new();

    private volatile LotSizeIndex? lotSizeIndex;
    private Task? refreshing;
    private DateTimeOffset? lastAttemptAt;
    private DateTimeOffset? lastFailedAt;
    private int warnedNoStore;

    public MasterDataService(MasterDataContext context, ILogger<MasterDataService> logger)
        : this(
            context.IsConfigured,
            context.IsConfigured
                ? (ids, ct) => context.Datasets!.Find(Builders<BsonDocument>.Filter.In("_id", ids)).ToListAsync(ct)
                : null,
            LoadSeed(),
            logger,
            TimeProvider.System)
    {
    }

    internal MasterDataService(
        bool isConfigured,
        Func<string[], CancellationToken, Task<List<BsonDocument>>>? storeLoader,
        BsonDocument seedDoc,
        ILogger<MasterDataService> logger,
        TimeProvider timeProvider)
    {
        this.isConfigured = isConfigured;
        this.storeLoader = storeLoader;
        this.seedDoc = seedDoc;
        this.logger = logger;
        this.timeProvider = timeProvider;
    }

    public static BsonDocument LoadSeed()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("masterdata.seed.json")
            ?? throw new InvalidOperationException("Embedded masterdata.seed.json not found");
        using var doc = JsonDocument.Parse(stream);
        return BsonJson.FromJsonObject(doc.RootElement);
    }

    private DatasetEntry SeedEntry(string kind)
    {
        var datasets = seedDoc.TryGetValue("datasets", out var ds) && ds is BsonDocument dsDoc ? dsDoc : null;
        var data = datasets is not null && datasets.TryGetValue(kind, out var val) && val is BsonArray arr
            ? arr
            : new BsonArray();
        var fetchedOn = seedDoc.TryGetValue("generatedon", out var gen) ? gen : BsonNull.Value;
        return new DatasetEntry(data, fetchedOn, "seed", null, null);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (isConfigured)
        {
            var task = RefreshInBackground();
            if (task is not null)
            {
                await task.WaitAsync(cancellationToken);
            }
        }
        else
        {
            await LoadFromStoreAsync(cancellationToken);
        }
        logger.LogInformation("Master data ready: datasets=[{Datasets}]", string.Join(", ", Status().Select(s => $"{s.Kind}:{s.Count}:{s.Source}")));
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public DatasetEntry GetDataset(string kind)
    {
        _ = RefreshInBackground();
        return cache.TryGetValue(kind, out var entry) ? entry : SeedEntry(kind);
    }

    public int GetLotSize(string? symbol, string? expiry = null)
    {
        var value = GetLotSizeValue(
            symbol is null ? null : new BsonString(symbol),
            expiry is null ? null : new BsonString(expiry));
        return value.IsNumeric ? value.ToInt32() : 0;
    }

    public BsonValue GetLotSizeValue(BsonValue? symbol, BsonValue? expiry = null)
    {
        var entry = GetDataset("lotsizes");
        var index = lotSizeIndex;
        if (index is null || !ReferenceEquals(index.Source, entry.Data))
        {
            var map = new Dictionary<string, BsonDocument>(StringComparer.Ordinal);
            foreach (var element in entry.Data)
            {
                if (element is not BsonDocument doc)
                {
                    continue;
                }
                var sym = doc.TryGetValue("symbol", out var s) && Js.Truthy(s)
                    ? Js.ToUpperCase(Js.ToString(s))
                    : "";
                map[sym] = doc;
            }
            index = new LotSizeIndex(entry.Data, map);
            lotSizeIndex = index;
        }

        var key = Js.Trim(Js.ToUpperCase(Js.Truthy(symbol) ? Js.ToString(symbol) : ""));
        if (!index.Map.TryGetValue(key, out var item))
        {
            return new BsonInt32(0);
        }

        var expiryText = Js.Truthy(expiry) ? Js.ToString(expiry) : "";
        var match = ExpiryMonthPattern().Match(expiryText);
        if (match.Success && item.TryGetValue("bymonth", out var bm) && bm is BsonDocument byMonth)
        {
            var month = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            if (month >= 1 && month <= 12)
            {
                var monthKey = $"{Months[month - 1]}-{match.Groups[1].Value[2..]}";
                if (byMonth.TryGetValue(monthKey, out var mv) && Js.Truthy(mv))
                {
                    return mv;
                }
            }
        }

        return item.TryGetValue("lotsize", out var ls) && Js.Truthy(ls) ? ls : new BsonInt32(0);
    }

    public IReadOnlyList<DatasetStatus> Status() =>
        Kinds.Select(kind =>
        {
            var entry = cache.TryGetValue(kind, out var cached) ? cached : SeedEntry(kind);
            return new DatasetStatus(kind, entry.Source, entry.Data.Count, entry.FetchedOn);
        }).ToArray();

    public Task? RefreshInBackground()
    {
        lock (gate)
        {
            if (refreshing is not null || !IsStaleCore())
            {
                return refreshing;
            }
            var task = Task.Run(RunRefreshAsync);
            refreshing = task;
            return task;
        }
    }

    private async Task RunRefreshAsync()
    {
        try
        {
            await LoadFromStoreAsync(CancellationToken.None);
        }
        finally
        {
            lock (gate)
            {
                refreshing = null;
            }
        }
    }

    private bool IsStaleCore()
    {
        if (!isConfigured)
        {
            return false;
        }
        var now = timeProvider.GetUtcNow();
        if (lastFailedAt is { } failed && now - failed < RetryAfterFailure)
        {
            return false;
        }
        if (lastAttemptAt is null)
        {
            return true;
        }
        return Kinds.Any(kind =>
                !cache.TryGetValue(kind, out var entry) ||
                entry.LoadedAt is null ||
                now - entry.LoadedAt.Value > CacheTtl)
            && now - lastAttemptAt.Value > RetryAfterFailure;
    }

    internal async Task LoadFromStoreAsync(CancellationToken cancellationToken)
    {
        if (!isConfigured)
        {
            if (Interlocked.Exchange(ref warnedNoStore, 1) == 0)
            {
                var gen = seedDoc.TryGetValue("generatedon", out var g) && !g.IsBsonNull && !g.IsBsonUndefined
                    ? Js.ToString(g)
                    : "";
                logger.LogWarning("MASTERDATA_DBCONNECTIONSTRING is not set. Using bundled master data seed (generatedon: {GeneratedOn})", gen);
            }
            return;
        }

        lock (gate)
        {
            lastAttemptAt = timeProvider.GetUtcNow();
        }

        try
        {
            var ids = Kinds.Select(kind => $"{Exchange}:{kind}").ToArray();
            var docs = await storeLoader!(ids, cancellationToken);
            var loadedAt = timeProvider.GetUtcNow();
            foreach (var doc in docs)
            {
                var kind = doc.TryGetValue("kind", out var k) && k.IsString ? k.AsString : null;
                var data = doc.TryGetValue("data", out var d) && d is BsonArray arr ? arr : null;
                if (kind is not null && data is not null && data.Count > 0)
                {
                    var fetchedOn = doc.TryGetValue("fetchedon", out var fo) ? fo : BsonNull.Value;
                    int? version = doc.TryGetValue("version", out var v) && v.IsNumeric ? v.ToInt32() : null;
                    cache[kind] = new DatasetEntry(data, fetchedOn, "store", version, loadedAt);
                }
            }
            lock (gate)
            {
                lastFailedAt = null;
            }
            var loadedSummary = string.Join(", ", docs.Select(d =>
                $"{(d.TryGetValue("kind", out var dk) && dk.IsString ? dk.AsString : "")}:{(d.TryGetValue("data", out var da) && da is BsonArray a ? a.Count : 0)}"));
            var missingSummary = string.Join(", ", Kinds.Where(kind =>
                !docs.Any(d => d.TryGetValue("kind", out var dk) && dk.IsString && dk.AsString == kind)));
            logger.LogInformation("Master data loaded from store: datasets=[{Datasets}], missing=[{Missing}]", loadedSummary, missingSummary);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            lock (gate)
            {
                lastFailedAt = timeProvider.GetUtcNow();
            }
            logger.LogWarning("Master data store read failed. Serving cached or seed data: {Message}", ex.Message);
        }
    }
}
