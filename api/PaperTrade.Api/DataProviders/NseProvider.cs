using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;

namespace PaperTrade.Api.DataProviders;

public sealed class NseProvider(MasterDataService masterData, AppConfig config, ILogger<NseProvider> logger)
{
    public const int CurrencyLotSize = 1000;

    private static readonly (string Name, int LotSize)[] IndexSymbols =
    [
        ("NIFTY", 65),
        ("BANKNIFTY", 30),
        ("FINNIFTY", 60),
    ];

    public int GetLotSize(string? symbol, string? expiry = null) =>
        masterData.GetLotSize(symbol, expiry);

    public BsonValue GetLotSizeValue(BsonValue? symbol, BsonValue? expiry = null) =>
        masterData.GetLotSizeValue(symbol, expiry);

    public BsonArray BuildSymbols()
    {
        var result = new BsonArray();
        foreach (var (name, fallback) in IndexSymbols)
        {
            var lot = masterData.GetLotSizeValue(new BsonString(name));
            result.Add(new BsonDocument
            {
                ["name"] = name,
                ["lotsize"] = Js.Truthy(lot) ? lot : fallback,
                ["symboltype"] = "Indices",
                ["istradeble"] = true,
            });
        }
        foreach (var item in masterData.GetDataset("fo_stocks").Data)
        {
            var lot = masterData.GetLotSizeValue(item);
            result.Add(new BsonDocument
            {
                ["name"] = item,
                ["lotsize"] = Js.Truthy(lot) ? lot : 0,
                ["symboltype"] = "Equity",
                ["istradeble"] = true,
            });
        }
        foreach (var item in masterData.GetDataset("currency").Data)
        {
            if (item is null || item.IsBsonNull || item.IsBsonUndefined)
            {
                throw new InvalidOperationException("Cannot read properties of null (reading 'symbol')");
            }
            var doc = new BsonDocument();
            if (item is BsonDocument itemDoc && itemDoc.TryGetValue("symbol", out var sym) && !sym.IsBsonUndefined)
            {
                doc["name"] = sym;
            }
            doc["lotsize"] = CurrencyLotSize;
            doc["symboltype"] = "Currency";
            doc["istradeble"] = true;
            result.Add(doc);
        }
        return result;
    }

    public string ResolveSymbol(BsonValue? strategy)
    {
        var directRaw = JsonBody.Get(strategy ?? BsonNull.Value, "symbol");
        var direct = Js.Trim(Js.Truthy(directRaw) ? Js.ToString(directRaw) : "");
        if (direct.Length > 0)
        {
            return direct;
        }
        if (JsonBody.Get(strategy ?? BsonNull.Value, "trades") is BsonArray trades)
        {
            foreach (var trade in trades)
            {
                if (Js.Truthy(JsonBody.Get(trade, "isexit")))
                {
                    continue;
                }
                if (trade is null || trade.IsBsonNull || trade.IsBsonUndefined)
                {
                    throw new InvalidOperationException("Cannot read properties of null (reading 'symbol')");
                }
                var fromTradeRaw = JsonBody.Get(trade, "symbol");
                var fromTrade = Js.Trim(Js.Truthy(fromTradeRaw) ? Js.ToString(fromTradeRaw) : "");
                if (fromTrade.Length > 0)
                {
                    logger.LogInformation(
                        "NSE symbol resolved from trade: symbol={Symbol}, tradetype={TradeType}, tradeId={TradeId}",
                        fromTrade,
                        JsonBody.Get(trade, "tradetype"),
                        JsonBody.Get(trade, "_id"));
                    return fromTrade;
                }
            }
        }
        return "";
    }

    public static bool IsJmesPathFalse(BsonValue? value) => value switch
    {
        null or { IsBsonNull: true } or { IsBsonUndefined: true } => true,
        { IsBoolean: true } => !value.AsBoolean,
        { IsString: true } => value.AsString.Length == 0,
        BsonArray arr => arr.Count == 0,
        BsonDocument doc => doc.ElementCount == 0,
        _ => false,
    };

    public static BsonArray GetTradeTypes(BsonValue? strategy)
    {
        var types = new BsonArray();
        if (JsonBody.Get(strategy ?? BsonNull.Value, "trades") is not BsonArray trades)
        {
            return types;
        }
        foreach (var trade in trades)
        {
            if (!IsJmesPathFalse(JsonBody.Get(trade, "isexit")))
            {
                continue;
            }
            if (JsonBody.Get(trade, "tradetype") is { IsBsonNull: false, IsBsonUndefined: false } tt)
            {
                types.Add(tt);
            }
        }
        return types;
    }

    private static bool ContainsString(BsonArray values, string target)
    {
        foreach (var item in values)
        {
            if (item.IsString && item.AsString == target)
            {
                return true;
            }
        }
        return false;
    }

    public BsonValue GetNonInit(BsonValue? strategy, BsonValue? action)
    {
        if (strategy is null || strategy.IsBsonNull || strategy.IsBsonUndefined)
        {
            throw new InvalidOperationException("Cannot read properties of undefined (reading 'symboltype')");
        }

        var symbolTypeRaw = JsonBody.Get(strategy, "symboltype");
        if (Js.Truthy(symbolTypeRaw) && !symbolTypeRaw!.IsString)
        {
            throw new InvalidOperationException("(strategy.symboltype || \"\").toLowerCase is not a function");
        }
        var symbolType = Js.Truthy(symbolTypeRaw) ? Js.Trim(symbolTypeRaw!.AsString.ToLowerInvariant()) : "";

        if (symbolType == "equity" && Js.Truthy(JsonBody.Get(strategy, "ismultiplesymbol")))
        {
            return RefreshBasket(strategy, action);
        }

        var symbol = ResolveSymbol(strategy);
        var tradeTypes = GetTradeTypes(strategy);
        var hasEquity = ContainsString(tradeTypes, "Equity") || ContainsString(tradeTypes, "Stock");
        var hasFutures = ContainsString(tradeTypes, "Future");
        var hasOptions = ContainsString(tradeTypes, "Call") || ContainsString(tradeTypes, "Put");
        var tradeCount = JsonBody.Get(strategy, "trades") is BsonArray trades ? trades.Count : 0;

        logger.LogInformation(
            "NSE quote request: action={Action}, symboltype={SymbolType}, symbol={Symbol}, strategyId={StrategyId}, strategyName={StrategyName}, tradeCount={TradeCount}, hasEquity={HasEquity}, hasFutures={HasFutures}, hasOptions={HasOptions}",
            action,
            symbolType,
            symbol.Length > 0 ? symbol : "(empty)",
            JsonBody.Get(strategy, "_id"),
            JsonBody.Get(strategy, "name"),
            tradeCount,
            hasEquity,
            hasFutures,
            hasOptions);

        if (symbol.Length == 0)
        {
            logger.LogWarning(
                "NSE skip: strategy has no symbol. Set Symbol Type and Symbol before refreshing LTP. action={Action}, symboltype={SymbolType}, strategyId={StrategyId}, strategyName={StrategyName}",
                action,
                symbolType,
                JsonBody.Get(strategy, "_id"),
                JsonBody.Get(strategy, "name"));
            return strategy;
        }

        if (symbolType == "equity")
        {
            if (!hasEquity && !hasFutures && !hasOptions)
            {
                return strategy;
            }
            throw new ApiException(StatusCodes.Status501NotImplemented, "Live NSE quotes are not available yet.");
        }

        if (symbolType == "indices")
        {
            if (!hasFutures && !hasOptions)
            {
                return strategy;
            }
            throw new ApiException(StatusCodes.Status501NotImplemented, "Live NSE quotes are not available yet.");
        }

        if (symbolType == "currency")
        {
            if (!hasFutures && !hasOptions)
            {
                return strategy;
            }
            throw new ApiException(StatusCodes.Status501NotImplemented, "Live NSE quotes are not available yet.");
        }

        logger.LogWarning("NSE skip: unsupported symboltype {SymbolType} symbol={Symbol} action={Action}", symbolType, symbol, action);
        return strategy;
    }

    private BsonValue RefreshBasket(BsonValue strategy, BsonValue? action)
    {
        var trades = JsonBody.Get(strategy, "trades") as BsonArray;
        var symbols = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (trades is not null)
        {
            foreach (var trade in trades)
            {
                if (trade is null || trade.IsBsonNull || trade.IsBsonUndefined)
                {
                    throw new InvalidOperationException("Cannot read properties of null (reading 'symbol')");
                }
                var symbol = Symbols.Normalize(JsonBody.Get(trade, "symbol"));
                if (symbol.Length == 0 || !seen.Add(symbol))
                {
                    continue;
                }
                if (Symbols.Pattern().IsMatch(symbol))
                {
                    symbols.Add(symbol);
                }
            }
        }

        var limit = Symbols.BasketMaxSymbols(config);
        logger.LogInformation(
            "NSE basket quote request: action={Action}, strategyId={StrategyId}, strategyName={StrategyName}, tradeCount={TradeCount}, symbolCount={SymbolCount}",
            action,
            JsonBody.Get(strategy, "_id"),
            JsonBody.Get(strategy, "name"),
            trades?.Count ?? 0,
            symbols.Count);

        if (symbols.Count == 0)
        {
            strategy.AsBsonDocument["quoteError"] = "Add stocks to this basket before refreshing prices.";
            return strategy;
        }
        if (symbols.Count > limit)
        {
            strategy.AsBsonDocument["quoteError"] = $"This basket has {symbols.Count} stocks. Prices refresh for at most {limit} at a time.";
            return strategy;
        }

        throw new ApiException(StatusCodes.Status501NotImplemented, "Live NSE quotes are not available yet.");
    }
}
