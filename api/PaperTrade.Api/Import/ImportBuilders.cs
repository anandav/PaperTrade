using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data.Json;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Import;

public sealed record SkippedImportItem(
    [property: JsonPropertyName("symbol")] string Symbol,
    [property: JsonPropertyName("reason")] string Reason);

public sealed class SplitPlanImportItem
{
    [JsonPropertyName("symbol")]
    public required string Symbol { get; init; }

    [JsonPropertyName("holdqty")]
    public double HoldQty { get; set; }

    [JsonPropertyName("avgprice")]
    public double AvgPrice { get; set; }

    [JsonPropertyName("price")]
    public double Price { get; set; }

    [JsonPropertyName("lasttradedprice")]
    public double LastTradedPrice { get; set; }
}

public sealed record HoldingsBuildResult(
    [property: JsonPropertyName("items")] List<SplitPlanImportItem> Items,
    [property: JsonPropertyName("skipped")] List<SkippedImportItem> Skipped);

public sealed record SplitPlanImportResponse(
    [property: JsonPropertyName("items")] List<SplitPlanImportItem> Items,
    [property: JsonPropertyName("skipped")] List<SkippedImportItem> Skipped,
    [property: JsonPropertyName("notes")] List<string> Notes,
    [property: JsonPropertyName("warnings")] List<string> Warnings);

public sealed record ImportedTrade(
    [property: JsonPropertyName("symbol")] string Symbol,
    [property: JsonPropertyName("buyorsell")] string BuyOrSell,
    [property: JsonPropertyName("tradetype")] string? TradeType,
    [property: JsonPropertyName("quantity")] double Quantity,
    [property: JsonPropertyName("units")] double Units,
    [property: JsonPropertyName("selectedstrike")] double SelectedStrike,
    [property: JsonPropertyName("price")] double Price,
    [property: JsonPropertyName("lasttradedprice")] double LastTradedPrice,
    [property: JsonPropertyName("order")] int Order,
    [property: JsonPropertyName("note")] string Note);

public sealed record ImportedStrategy(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("symbol")] string Symbol,
    [property: JsonPropertyName("symboltype")] string? SymbolType,
    [property: JsonPropertyName("lotsize")] double LotSize,
    [property: JsonPropertyName("expiry")] string? Expiry,
    [property: JsonPropertyName("strikepricestep")] double StrikePriceStep,
    [property: JsonPropertyName("hidechart")] bool HideChart,
    [property: JsonPropertyName("trades")] List<ImportedTrade> Trades);

public sealed record StrategiesBuildResult(
    [property: JsonPropertyName("strategies")] List<ImportedStrategy> Strategies,
    [property: JsonPropertyName("skipped")] List<SkippedImportItem> Skipped,
    [property: JsonPropertyName("warnings")] List<string> Warnings);

public sealed record PaperTradeImportResponse(
    [property: JsonPropertyName("strategies")] List<ImportedStrategy> Strategies,
    [property: JsonPropertyName("skipped")] List<SkippedImportItem> Skipped,
    [property: JsonPropertyName("notes")] List<string> Notes,
    [property: JsonPropertyName("warnings")] List<string> Warnings);

public static partial class ImportBuilders
{
    public const int MaxNotes = 20;
    public const int MaxPositions = 200;

    private static readonly Dictionary<string, double> DefaultStrikeStep = new(StringComparer.Ordinal)
    {
        ["Indices"] = 50,
        ["Equity"] = 10,
        ["Currency"] = 0.25,
    };

    private static readonly Dictionary<string, double> IndexStrikeStep = new(StringComparer.Ordinal)
    {
        ["NIFTY"] = 50,
        ["BANKNIFTY"] = 100,
        ["FINNIFTY"] = 50,
        ["MIDCPNIFTY"] = 25,
        ["NIFTYNXT50"] = 100,
        ["SENSEX"] = 100,
        ["BANKEX"] = 100,
    };

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}\z")]
    private static partial Regex ExpiryPattern();

    private sealed class StrategyGroup(string symbol, string? symbolType)
    {
        public string Symbol { get; } = symbol;
        public string? SymbolType { get; } = symbolType;
        public List<(BsonValue Row, string? Instrument, double Units, double Strike, bool IsOption)> Legs { get; } = [];
    }

    public static List<string> CleanNotes(JsonElement? notes)
    {
        var result = new List<string>();
        if (notes is not { ValueKind: JsonValueKind.Array } array)
        {
            return result;
        }
        foreach (var item in array.EnumerateArray())
        {
            var bson = BsonJson.FromJson(item);
            var raw = Js.Truthy(bson) ? Js.ToString(bson) : "";
            var trimmed = Js.Trim(raw);
            if (trimmed.Length > 300)
            {
                trimmed = trimmed[..300];
            }
            if (trimmed.Length == 0)
            {
                continue;
            }
            result.Add(trimmed);
            if (result.Count >= MaxNotes)
            {
                break;
            }
        }
        return result;
    }

    public static double Round2(double value) => Math.Floor(value * 100.0 + 0.5) / 100.0;

    public static HoldingsBuildResult BuildHoldings(JsonElement? holdings, AppConfig config)
    {
        var skipped = new List<SkippedImportItem>();
        var bySymbol = new Dictionary<string, SplitPlanImportItem>(StringComparer.Ordinal);
        if (holdings is { ValueKind: JsonValueKind.Array } array)
        {
            foreach (var element in array.EnumerateArray())
            {
                var row = BsonJson.FromJson(element);
                var rowTruthy = Js.Truthy(row);
                var symbolVal = rowTruthy ? JsonBody.Get(row, "symbol") : null;
                var symbol = Symbols.Normalize(symbolVal);
                var quantity = Math.Floor(Symbols.PositiveOrZero(rowTruthy ? JsonBody.Get(row, "quantity") : null));
                if (!Symbols.Pattern().IsMatch(symbol))
                {
                    var rawSymbol = Js.Truthy(symbolVal) ? Js.ToString(symbolVal) : "";
                    if (rawSymbol.Length > 40)
                    {
                        rawSymbol = rawSymbol[..40];
                    }
                    skipped.Add(new SkippedImportItem(rawSymbol, "Not a valid NSE symbol."));
                    continue;
                }
                if (quantity == 0)
                {
                    skipped.Add(new SkippedImportItem(symbol, "No shares held."));
                    continue;
                }
                var avgprice = Symbols.PositiveOrZero(JsonBody.Get(row, "avgprice"));
                var ltp = Symbols.PositiveOrZero(JsonBody.Get(row, "ltp"));
                if (bySymbol.TryGetValue(symbol, out var existing))
                {
                    var total = existing.HoldQty + quantity;
                    existing.AvgPrice = Round2((existing.AvgPrice * existing.HoldQty + avgprice * quantity) / total);
                    existing.HoldQty = total;
                    if (ltp != 0)
                    {
                        existing.Price = ltp;
                        existing.LastTradedPrice = ltp;
                    }
                    continue;
                }
                bySymbol[symbol] = new SplitPlanImportItem
                {
                    Symbol = symbol,
                    HoldQty = quantity,
                    AvgPrice = avgprice,
                    Price = ltp,
                    LastTradedPrice = ltp,
                };
            }
        }

        var items = bySymbol.Values.ToList();
        var limit = Symbols.SplitPlanMaxItems(config);
        if (items.Count > limit)
        {
            foreach (var item in items.GetRange(limit, items.Count - limit))
            {
                skipped.Add(new SkippedImportItem(item.Symbol, $"A plan can have at most {limit} stocks."));
            }
            items.RemoveRange(limit, items.Count - limit);
        }
        return new HoldingsBuildResult(items, skipped);
    }

    public static string? ValidExpiry(string? value) =>
        value is not null && ExpiryPattern().IsMatch(value) ? value : null;

    public static double StrikeStep(string symbol, string? symboltype)
    {
        if (IndexStrikeStep.TryGetValue(symbol, out var indexStep))
        {
            return indexStep;
        }
        if (symboltype is not null && DefaultStrikeStep.TryGetValue(symboltype, out var defaultStep))
        {
            return defaultStep;
        }
        return 1;
    }

    public static double? MostCommon(IEnumerable<double> values)
    {
        var counts = new Dictionary<double, int>();
        foreach (var v in values)
        {
            counts[v] = counts.GetValueOrDefault(v) + 1;
        }
        double? best = null;
        var bestCount = 0;
        foreach (var (value, count) in counts)
        {
            if (best is null || count > bestCount)
            {
                best = value;
                bestCount = count;
            }
        }
        return best;
    }

    public static StrategiesBuildResult BuildStrategies(JsonElement? positions)
    {
        var skipped = new List<SkippedImportItem>();
        var groups = new Dictionary<string, StrategyGroup>(StringComparer.Ordinal);
        if (positions is { ValueKind: JsonValueKind.Array } array)
        {
            var count = 0;
            foreach (var element in array.EnumerateArray())
            {
                if (count >= MaxPositions)
                {
                    break;
                }
                count++;
                var row = BsonJson.FromJson(element);
                var rowTruthy = Js.Truthy(row);
                var underlyingVal = rowTruthy ? JsonBody.Get(row, "underlying") : null;
                var symbol = Symbols.Normalize(underlyingVal);
                var units = Symbols.PositiveOrZero(rowTruthy ? JsonBody.Get(row, "units") : null);
                if (!Symbols.Pattern().IsMatch(symbol))
                {
                    var rawSymbol = Js.Truthy(underlyingVal) ? Js.ToString(underlyingVal) : "";
                    if (rawSymbol.Length > 40)
                    {
                        rawSymbol = rawSymbol[..40];
                    }
                    skipped.Add(new SkippedImportItem(rawSymbol, "Not a valid NSE symbol."));
                    continue;
                }
                if (units == 0)
                {
                    skipped.Add(new SkippedImportItem(symbol, "No open quantity."));
                    continue;
                }
                var instrumentVal = JsonBody.Get(row, "instrument");
                var instrument = instrumentVal is { IsString: true } instStr ? instStr.AsString : null;
                var isOption = instrument == "Call" || instrument == "Put";
                var strike = Symbols.PositiveOrZero(JsonBody.Get(row, "strike"));
                if (isOption && strike == 0)
                {
                    skipped.Add(new SkippedImportItem(symbol, "Option without a strike price."));
                    continue;
                }
                var symbolTypeVal = JsonBody.Get(row, "symboltype");
                var rawSymbolType = symbolTypeVal is { IsString: true } stStr ? stStr.AsString : null;
                var symboltype = instrument == "Equity" ? "Equity" : rawSymbolType;
                var key = $"{symbol}|{symboltype ?? "null"}";
                if (!groups.TryGetValue(key, out var group))
                {
                    group = new StrategyGroup(symbol, symboltype);
                    groups[key] = group;
                }
                group.Legs.Add((row, instrument, units, strike, isOption));
            }
        }

        var warnings = new List<string>();
        var strategies = new List<ImportedStrategy>(groups.Count);
        foreach (var group in groups.Values)
        {
            var isEquity = group.SymbolType == "Equity";
            var knownLots = new List<double>();
            foreach (var leg in group.Legs)
            {
                if (leg.Instrument != "Equity")
                {
                    var lot = Symbols.PositiveOrZero(JsonBody.Get(leg.Row, "lotsize"));
                    if (lot != 0)
                    {
                        knownLots.Add(lot);
                    }
                }
            }
            var lotsize = isEquity ? 1 : MostCommon(knownLots) ?? 1;
            if (!isEquity && knownLots.Count == 0)
            {
                warnings.Add($"{group.Symbol}: lot size not found, quantity is in units. Set the lot size and quantity in lots if needed.");
            }

            var trades = new List<ImportedTrade>(group.Legs.Count);
            var expiries = new List<string>();
            for (var index = 0; index < group.Legs.Count; index++)
            {
                var leg = group.Legs[index];
                var price = Symbols.PositiveOrZero(JsonBody.Get(leg.Row, "avgprice"));
                var quantity = leg.Units;
                if (!isEquity && lotsize > 1)
                {
                    var lots = leg.Units / lotsize;
                    if (double.IsInteger(lots))
                    {
                        quantity = lots;
                    }
                    else
                    {
                        warnings.Add($"{group.Symbol}: {JsNumber.ToString(leg.Units)} units is not a whole number of lots of {JsNumber.ToString(lotsize)}.");
                    }
                }
                var sideVal = JsonBody.Get(leg.Row, "side");
                var buyOrSell = sideVal is { IsString: true } sideStr && sideStr.AsString == "Sell" ? "Sell" : "Buy";
                var expiryVal = JsonBody.Get(leg.Row, "expiry");
                var expiry = ValidExpiry(Js.Truthy(expiryVal) ? Js.ToString(expiryVal) : null);
                if (expiry is not null)
                {
                    expiries.Add(expiry);
                }
                trades.Add(new ImportedTrade(
                    Symbol: group.Symbol,
                    BuyOrSell: buyOrSell,
                    TradeType: leg.Instrument,
                    Quantity: quantity,
                    Units: leg.Units,
                    SelectedStrike: leg.IsOption ? leg.Strike : price,
                    Price: price,
                    LastTradedPrice: Symbols.PositiveOrZero(JsonBody.Get(leg.Row, "ltp")),
                    Order: index,
                    Note: "Imported"));
            }

            expiries.Sort(StringComparer.Ordinal);
            strategies.Add(new ImportedStrategy(
                Name: $"{group.Symbol} import",
                Symbol: group.Symbol,
                SymbolType: group.SymbolType,
                LotSize: lotsize,
                Expiry: expiries.Count > 0 ? expiries[0] : null,
                StrikePriceStep: StrikeStep(group.Symbol, group.SymbolType),
                HideChart: true,
                Trades: trades));
        }

        return new StrategiesBuildResult(strategies, skipped, warnings);
    }
}
