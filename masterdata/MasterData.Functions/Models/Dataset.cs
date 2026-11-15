using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MasterData.Functions.Models;

public static class DatasetKind
{
    public const string Indices = "indices";
    public const string FoStocks = "fo_stocks";
    public const string Currency = "currency";
    public const string LotSizes = "lotsizes";
    public const string Equities = "equities";

    public static readonly string[] All = [Indices, FoStocks, Currency, LotSizes, Equities];

    public static string IdFor(string exchange, string kind) => $"{exchange}:{kind}";
}

public sealed class Dataset
{
    [BsonId]
    public required string Id { get; init; }

    [BsonElement("exchange")]
    public required string Exchange { get; init; }

    [BsonElement("kind")]
    public required string Kind { get; init; }

    [BsonElement("data")]
    public required BsonArray Data { get; init; }

    [BsonElement("count")]
    public int Count { get; init; }

    [BsonElement("fetchedon")]
    public DateTime FetchedOn { get; init; }

    [BsonElement("source")]
    public required string Source { get; init; }

    [BsonElement("version")]
    public int Version { get; init; }
}

public sealed record IndexItem(
    [property: BsonElement("symbol")] string Symbol,
    [property: BsonElement("name")] string Name);

public sealed record CurrencyItem(
    [property: BsonElement("symbol")] string Symbol,
    [property: BsonElement("unit")] string Unit);

public sealed record LotSizeItem(
    [property: BsonElement("symbol")] string Symbol,
    [property: BsonElement("lotsize")] int LotSize,
    [property: BsonElement("bymonth")] Dictionary<string, int> ByMonth);

public sealed record EquityItem(
    [property: BsonElement("symbol")] string Symbol,
    [property: BsonElement("name")] string Name,
    [property: BsonElement("series")] string Series,
    [property: BsonElement("isin")] string Isin);
