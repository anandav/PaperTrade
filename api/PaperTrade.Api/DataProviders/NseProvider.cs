using System.Text.Json;
using System.Text.RegularExpressions;
using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;

namespace PaperTrade.Api.DataProviders;

public sealed partial class NseProvider(
    MasterDataService masterData,
    NseClient nseClient,
    EquityQuotes equityQuotes,
    AppConfig config,
    ILogger<NseProvider> logger,
    TimeProvider? timeProvider = null)
{
    public const int CurrencyLotSize = 1000;

    private static readonly (string Name, int LotSize)[] IndexSymbols =
    [
        ("NIFTY", 65),
        ("BANKNIFTY", 30),
        ("FINNIFTY", 60),
    ];

    private static readonly string[] TitleMonths = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}\z")]
    private static partial Regex IsoDatePattern();

    [GeneratedRegex(@"INR\z")]
    private static partial Regex InrSuffixPattern();

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;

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

    public static DateOnly GetLastThursdayOfMonth(int year, int month)
    {
        var lastDay = new DateOnly(year, month, DateTime.DaysInMonth(year, month));
        var diff = ((int)lastDay.DayOfWeek - (int)DayOfWeek.Thursday + 7) % 7;
        return lastDay.AddDays(-diff);
    }

    public string FormatDate(BsonValue? dateValue)
    {
        logger.LogInformation("dateString:>> {DateString}", dateValue);
        if (!Js.Truthy(dateValue))
        {
            var now = clock.GetLocalNow();
            var fallback = GetLastThursdayOfMonth(now.Year, now.Month);
            return $"{fallback.Day:D2}-{TitleMonths[fallback.Month - 1]}-{fallback.Year:D4}";
        }
        if (!dateValue!.IsString)
        {
            throw new InvalidOperationException("dateString.split is not a function");
        }
        var parts = dateValue.AsString.Split('-');
        var year = parts[0];
        var monthRaw = parts.Length > 1 ? parts[1] : "undefined";
        var day = parts.Length > 2 ? parts[2] : "undefined";
        var monthNum = Js.StringToNumber(monthRaw);
        var monthName = double.IsInteger(monthNum) && monthNum >= 1 && monthNum <= 12
            ? TitleMonths[(int)monthNum - 1]
            : "undefined";
        return $"{day}-{monthName}-{year}";
    }

    public async Task<BsonValue> GetNonInitAsync(BsonValue? strategy, BsonValue? action, CancellationToken cancellationToken = default)
    {
        logger.LogInformation("Setting cache value for: \"action\" and value is: {Action}", action);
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
            return await RefreshBasketAsync(strategy, action, cancellationToken);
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
            if (hasEquity)
            {
                var equityData = await equityQuotes.GetEquityDetailAsync(symbol, cancellationToken);
                if (!Js.Truthy(equityData))
                {
                    logger.LogWarning("NSE equity quote returned no data symbol={Symbol} action={Action}", symbol, action);
                }
                strategy = BindEquityData(strategy, equityData, action);
            }
            if (hasFutures)
            {
                var futuresData = await GetEquityFutureAsync(symbol, cancellationToken);
                logger.LogDebug("equityData Futures: {State}", Js.Truthy(futuresData) ? "present" : "null");
            }
            if (hasOptions)
            {
                var optionData = await GetEquityOptionChainAsync(symbol, cancellationToken);
                logger.LogDebug("equityData Option: {State}", Js.Truthy(optionData) ? "present" : "null");
                strategy = BindOptionData(strategy, optionData, action);
            }
            return strategy;
        }

        if (symbolType == "indices")
        {
            if (hasFutures)
            {
                var futuresData = await GetIndicesFuturesAsync(symbol, cancellationToken);
                var matched = BindIndexFutureData(strategy, futuresData, action, symbol);
                if (!matched && action is { IsString: true } actStr && actStr.AsString is "updateltp" or "updateexit" or "updateall")
                {
                    var expiryRaw = JsonBody.Get(strategy, "expiry");
                    var expiryLabel = Js.Truthy(expiryRaw) ? Js.ToString(expiryRaw) : "not set";
                    strategy.AsBsonDocument["quoteError"] = $"Could not refresh {symbol} futures for expiry {expiryLabel}. Existing prices were kept.";
                }
            }
            if (hasOptions)
            {
                var optionData = await GetIndicesOptionChainAsync(symbol, FormatDate(JsonBody.Get(strategy, "expiry")), cancellationToken);
                strategy = BindOptionData(strategy, optionData, action);
                if (Js.LooseEqualsString(action, "getexpiries"))
                {
                    strategy = BindExpiriesData(strategy, optionData);
                }
            }
            return strategy;
        }

        if (symbolType == "currency")
        {
            if (hasFutures)
            {
                var currencyData = await GetCurrencyFutureAsync(cancellationToken);
                strategy = BindCurrencyData(strategy, currencyData, action, symbol);
            }
            if (hasOptions)
            {
                var optionData = await GetCurrencyOptionChainAsync(symbol, cancellationToken);
                strategy = BindOptionData(strategy, optionData, action);
            }
            return strategy;
        }

        logger.LogWarning("NSE skip: unsupported symboltype {SymbolType} symbol={Symbol} action={Action}", symbolType, symbol, action);
        return strategy;
    }

    private Task<BsonValue?> GetIndicesFuturesAsync(string indices, CancellationToken cancellationToken)
    {
        var encoded = Js.EncodeUriComponent(indices);
        var url = $"https://www.nseindia.com/api/NextApi/apiClient/GetQuoteApi?functionName=getSymbolDerivativesData&symbol={encoded}";
        return nseClient.GetDataAsync(url, new NseRequestOptions(WarmPath: $"/get-quotes/derivatives?symbol={encoded}"), cancellationToken);
    }

    private Task<BsonValue?> GetIndicesOptionChainAsync(string indices, string date, CancellationToken cancellationToken)
    {
        var baseUrl = EquityQuotes.BuildNseUrl(config.NseIndicesOptionsApi, indices, logger);
        if (string.IsNullOrEmpty(baseUrl))
        {
            return Task.FromResult<BsonValue?>(null);
        }
        var idx = baseUrl.IndexOf("DATE", StringComparison.Ordinal);
        var url = idx < 0 ? baseUrl : string.Concat(baseUrl.AsSpan(0, idx), date, baseUrl.AsSpan(idx + "DATE".Length));
        return nseClient.GetDataAsync(url, cancellationToken: cancellationToken);
    }

    private Task<BsonValue?> GetEquityFutureAsync(string equity, CancellationToken cancellationToken) =>
        nseClient.GetDataAsync(EquityQuotes.BuildNseUrl(config.NseEquitiesFuturesApi, equity, logger), cancellationToken: cancellationToken);

    private Task<BsonValue?> GetEquityOptionChainAsync(string equity, CancellationToken cancellationToken) =>
        nseClient.GetDataAsync(EquityQuotes.BuildNseUrl(config.NseEquitiesOptionsApi, equity, logger), cancellationToken: cancellationToken);

    private Task<BsonValue?> GetCurrencyFutureAsync(CancellationToken cancellationToken) =>
        nseClient.GetDataAsync(config.NseCurrencyFuturesListApi2, cancellationToken: cancellationToken);

    private Task<BsonValue?> GetCurrencyOptionChainAsync(string symbol, CancellationToken cancellationToken) =>
        nseClient.GetDataAsync(EquityQuotes.BuildNseUrl(config.NseCurrencyOptionsApi, symbol, logger), cancellationToken: cancellationToken);

    private async Task<BsonValue> RefreshBasketAsync(BsonValue strategy, BsonValue? action, CancellationToken cancellationToken)
    {
        var trades = JsonBody.Get(strategy, "trades") as BsonArray;
        var symbols = new List<string>();
        var invalid = new List<string>();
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
                else
                {
                    invalid.Add(symbol);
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

        var quotes = await equityQuotes.GetEquityQuotesAsync(symbols, cancellationToken: cancellationToken);
        var priceMap = new Dictionary<string, BsonValue>(StringComparer.Ordinal);
        var missing = new List<string>(invalid);
        foreach (var item in quotes)
        {
            var q = item.AsBsonDocument;
            var sym = q["symbol"].AsString;
            var lp = JsonBody.Get(q, "lastPrice");
            if (Js.Truthy(lp))
            {
                priceMap[sym] = lp!;
            }
            else
            {
                missing.Add(sym);
            }
        }

        strategy = BindBasketEquityData(strategy, priceMap, action);
        if (missing.Count > 0)
        {
            strategy.AsBsonDocument["quoteError"] = $"No NSE price for {missing.Count} of {symbols.Count + invalid.Count} stocks: {string.Join(", ", missing)}. Their existing prices were kept.";
        }
        return strategy;
    }

    public static BsonValue BindBasketEquityData(BsonValue strategy, IReadOnlyDictionary<string, BsonValue> priceMap, BsonValue? action)
    {
        foreach (var trade in RequireTradesArray(strategy))
        {
            var tradeDoc = AsTradeDocumentOrThrowOnNull(trade, "symbol");
            if (tradeDoc is null)
            {
                continue;
            }
            var sym = Symbols.Normalize(JsonBody.Get(tradeDoc, "symbol"));
            if (!priceMap.TryGetValue(sym, out var lastPrice) || !Js.Truthy(lastPrice))
            {
                continue;
            }
            ApplyTradePrice(tradeDoc, lastPrice, action, strictAction: false);
        }
        return strategy;
    }

    public bool BindIndexFutureData(BsonValue strategy, BsonValue? inputData, BsonValue? action, string symbol)
    {
        var expiryRaw = JsonBody.Get(strategy, "expiry");
        var expiryText = Js.Truthy(expiryRaw) ? Js.ToString(expiryRaw) : "";
        var expiry = IsoDatePattern().IsMatch(expiryText) ? FormatDate(new BsonString(expiryText)) : null;

        BsonDocument? quote = null;
        if (expiry is not null && Js.Truthy(inputData) && JsonBody.Get(inputData!, "data") is BsonArray dataArr)
        {
            var upperSymbol = Js.ToUpperCase(symbol);
            var lowerExpiry = expiry.ToLowerInvariant();
            foreach (var item in dataArr)
            {
                if (item is null || item.IsBsonNull || item.IsBsonUndefined)
                {
                    throw new InvalidOperationException("Cannot read properties of null (reading 'instrumentType')");
                }
                if (JsonBody.Get(item, "instrumentType") is not { IsString: true } it || it.AsString != "FUTIDX")
                {
                    continue;
                }
                var underlying = JsonBody.Get(item, "underlying");
                if (Js.ToUpperCase(Js.Truthy(underlying) ? Js.ToString(underlying) : "") != upperSymbol)
                {
                    continue;
                }
                var expiryDate = JsonBody.Get(item, "expiryDate");
                if ((Js.Truthy(expiryDate) ? Js.ToString(expiryDate) : "").ToLowerInvariant() != lowerExpiry)
                {
                    continue;
                }
                var lp = JsonBody.Get(item, "lastPrice");
                if (lp is null || lp.IsBsonNull || lp.IsBsonUndefined)
                {
                    continue;
                }
                var num = Js.ToNumber(lp);
                if (double.IsFinite(num) && num > 0)
                {
                    quote = item.AsBsonDocument;
                    break;
                }
            }
        }

        if (quote is null)
        {
            return false;
        }

        var price = Js.Number(Js.ToNumber(quote["lastPrice"]));
        foreach (var trade in RequireTradesArray(strategy))
        {
            var tradeDoc = AsTradeDocumentOrThrowOnNull(trade, "tradetype");
            if (tradeDoc is null)
            {
                continue;
            }
            if (JsonBody.Get(tradeDoc, "tradetype") is not { IsString: true } tt || tt.AsString != "Future")
            {
                continue;
            }
            ApplyTradePrice(tradeDoc, price, action, strictAction: true);
        }
        return true;
    }

    public BsonValue BindEquityData(BsonValue strategy, BsonValue? inputData, BsonValue? action)
    {
        if (!Js.Truthy(inputData))
        {
            logger.LogWarning("bindEquityData skipped: no NSE payload");
            return strategy;
        }
        var selected = inputData is BsonDocument doc && doc.TryGetValue("priceInfo", out var pi) && !pi.IsBsonNull && !pi.IsBsonUndefined
            ? pi
            : null;
        foreach (var trade in RequireTradesArray(strategy))
        {
            if (Js.Truthy(selected))
            {
                var tradeDoc = AsTradeDocumentOrThrowOnNull(trade, "lasttradedprice");
                if (tradeDoc is null)
                {
                    continue;
                }
                var lastPrice = selected is BsonDocument piDoc && piDoc.TryGetValue("lastPrice", out var lp) ? lp : BsonUndefined.Value;
                ApplyTradePrice(tradeDoc, lastPrice, action, strictAction: false);
            }
            else
            {
                var tradeDoc = AsTradeDocumentOrThrowOnNull(trade, "_id");
                logger.LogDebug("bindEquityData: priceInfo missing for trade {TradeId}", tradeDoc is null ? null : JsonBody.Get(tradeDoc, "_id"));
            }
        }
        return strategy;
    }

    public BsonValue BindCurrencyData(BsonValue strategy, BsonValue? inputData, BsonValue? action, string symbol)
    {
        var dataVal = Js.Truthy(inputData) ? JsonBody.Get(inputData!, "data") : null;
        if (!Js.Truthy(dataVal))
        {
            logger.LogWarning("bindCurrencyData skipped: no NSE payload symbol={Symbol}", symbol);
            return strategy;
        }
        if (dataVal is not BsonArray dataArr)
        {
            throw new InvalidOperationException("inputData.data.find is not a function");
        }

        var unit = InrSuffixPattern().Replace(Js.ToUpperCase(Js.Trim(symbol)), "");
        BsonValue? matchedRow = null;
        foreach (var item in dataArr)
        {
            if (item is null || item.IsBsonNull || item.IsBsonUndefined)
            {
                throw new InvalidOperationException("Cannot read properties of null (reading 'unit')");
            }
            var itemUnit = JsonBody.Get(item, "unit");
            if (Js.Truthy(itemUnit) && !itemUnit!.IsString)
            {
                throw new InvalidOperationException("(item.unit || \"\").toUpperCase is not a function");
            }
            var itemUnitUpper = Js.Truthy(itemUnit) ? Js.ToUpperCase(itemUnit!.AsString) : "";
            if (itemUnitUpper == unit)
            {
                matchedRow = item;
                break;
            }
        }

        var rateVal = matchedRow is not null ? JsonBody.Get(matchedRow, "rate") : null;
        if (matchedRow is null || rateVal is null || rateVal.IsBsonNull || rateVal.IsBsonUndefined || double.IsNaN(Js.ToNumber(rateVal)))
        {
            logger.LogWarning("NSE currency quote: rate missing symbol={Symbol} unit={Unit}", symbol, unit);
            return strategy;
        }

        var lastPrice = Js.Number(Js.ToNumber(rateVal));
        foreach (var trade in RequireTradesArray(strategy))
        {
            var tradeDoc = AsTradeDocumentOrThrowOnNull(trade, "lasttradedprice");
            if (tradeDoc is null)
            {
                continue;
            }
            ApplyTradePrice(tradeDoc, lastPrice, action, strictAction: false);
        }
        return strategy;
    }

    public BsonValue BindOptionData(BsonValue strategy, BsonValue? inputData, BsonValue? action)
    {
        if (!Js.Truthy(inputData))
        {
            logger.LogWarning(
                "bindOptionData skipped: no NSE payload strategyId={StrategyId} symbol={Symbol}",
                JsonBody.Get(strategy, "_id"),
                JsonBody.Get(strategy, "symbol"));
            return strategy;
        }

        var rows = JsonBody.Get(inputData!, "records") is BsonDocument recDoc && JsonBody.Get(recDoc, "data") is BsonArray arr
            ? arr
            : null;

        foreach (var trade in RequireTradesArray(strategy))
        {
            var tradeDoc = AsTradeDocumentOrThrowOnNull(trade, "tradetype");
            if (tradeDoc is null)
            {
                continue;
            }
            if (JsonBody.Get(tradeDoc, "tradetype") is not { IsString: true } tt || (tt.AsString != "Call" && tt.AsString != "Put"))
            {
                continue;
            }

            var expiry = FormatDate(JsonBody.Get(strategy, "expiry"));
            var strike = JsonBody.Get(tradeDoc, "selectedstrike");
            var legKey = tt.AsString == "Call" ? "CE" : "PE";
            using var parsedLiteral = ParseJmesBacktickLiteral(Js.ToString(strike));

            BsonValue? firstLeg = null;
            if (rows is not null)
            {
                foreach (var row in rows)
                {
                    if (row is not BsonDocument rowDoc)
                    {
                        continue;
                    }
                    var expMatch =
                        (JsonBody.Get(rowDoc, "expiryDate") is { IsString: true } ed1 && ed1.AsString == expiry) ||
                        (JsonBody.Get(rowDoc, "expiryDates") is { IsString: true } ed2 && ed2.AsString == expiry);
                    if (!expMatch)
                    {
                        continue;
                    }
                    if (!MatchesJmesLiteral(JsonBody.Get(rowDoc, "strikePrice"), parsedLiteral.RootElement))
                    {
                        continue;
                    }
                    if (JsonBody.Get(rowDoc, legKey) is { IsBsonNull: false, IsBsonUndefined: false } leg)
                    {
                        firstLeg = leg;
                        break;
                    }
                }
            }

            if (Js.Truthy(firstLeg) && JsonBody.Get(firstLeg!, "lastPrice") is { } lp && Js.Truthy(lp))
            {
                ApplyTradePrice(tradeDoc, lp, action, strictAction: false);
            }
        }
        return strategy;
    }

    public static BsonValue BindExpiriesData(BsonValue strategy, BsonValue? inputData)
    {
        BsonValue expiries = BsonNull.Value;
        if (inputData is BsonDocument doc &&
            JsonBody.Get(doc, "records") is BsonDocument recDoc &&
            JsonBody.Get(recDoc, "expiryDates") is BsonArray arr)
        {
            var list = new BsonArray();
            foreach (var item in arr)
            {
                if (item.IsBsonNull || item.IsBsonUndefined)
                {
                    continue;
                }
                list.Add(new BsonDocument("name", item));
            }
            expiries = list;
        }
        strategy.AsBsonDocument["expiries"] = expiries;
        return strategy;
    }

    internal static JsonDocument ParseJmesBacktickLiteral(string raw)
    {
        var cur = 0;
        while (cur < raw.Length && raw[cur] != '`')
        {
            if (raw[cur] == '\\' && cur + 1 < raw.Length && (raw[cur + 1] == '\\' || raw[cur + 1] == '`'))
            {
                cur += 2;
            }
            else
            {
                cur++;
            }
        }
        if (cur < raw.Length)
        {
            throw new InvalidOperationException("Unexpected token after JMESPath literal");
        }

        var start = 0;
        while (start < raw.Length && raw[start] is ' ' or '\t' or '\n' or '\r')
        {
            start++;
        }
        var literalString = raw[start..];
        var backtickEscape = literalString.IndexOf("\\`", StringComparison.Ordinal);
        if (backtickEscape >= 0)
        {
            literalString = string.Concat(literalString.AsSpan(0, backtickEscape), "`", literalString.AsSpan(backtickEscape + 2));
        }

        if (LooksLikeJmesJson(literalString))
        {
            return JsonDocument.Parse(literalString);
        }
        return JsonDocument.Parse($"\"{literalString}\"");
    }

    private static bool LooksLikeJmesJson(string s)
    {
        if (s.Length == 0)
        {
            return false;
        }
        if (s[0] is '[' or '{' or '"')
        {
            return true;
        }
        if (s is "true" or "false" or "null")
        {
            return true;
        }
        if (s[0] == '-' || char.IsAsciiDigit(s[0]))
        {
            try
            {
                using var _ = JsonDocument.Parse(s);
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
        return false;
    }

    internal static bool MatchesJmesLiteral(BsonValue? fieldValue, JsonElement literal) => literal.ValueKind switch
    {
        JsonValueKind.Number => fieldValue is { IsNumeric: true } && fieldValue.ToDouble() == literal.GetDouble(),
        JsonValueKind.True => fieldValue is { IsBoolean: true } bt && bt.AsBoolean,
        JsonValueKind.False => fieldValue is { IsBoolean: true } bf && !bf.AsBoolean,
        JsonValueKind.Null => fieldValue is null || fieldValue.IsBsonNull || fieldValue.IsBsonUndefined,
        JsonValueKind.String => fieldValue is { IsString: true } s && s.AsString == literal.GetString(),
        _ => false,
    };

    private static BsonArray RequireTradesArray(BsonValue strategy) =>
        JsonBody.Get(strategy, "trades") as BsonArray
        ?? throw new InvalidOperationException("Cannot read properties of undefined (reading 'forEach')");

    private static BsonDocument? AsTradeDocumentOrThrowOnNull(BsonValue? trade, string property)
    {
        if (trade is null || trade.IsBsonNull || trade.IsBsonUndefined)
        {
            throw new InvalidOperationException($"Cannot read properties of null (reading '{property}')");
        }
        return trade as BsonDocument;
    }

    private static void ApplyTradePrice(BsonDocument trade, BsonValue price, BsonValue? action, bool strictAction)
    {
        bool isLtp, isExit, isAll;
        if (strictAction)
        {
            var act = action is { IsString: true } s ? s.AsString : null;
            isLtp = act == "updateltp";
            isExit = act == "updateexit";
            isAll = act == "updateall";
        }
        else
        {
            isLtp = Js.LooseEqualsString(action, "updateltp");
            isExit = Js.LooseEqualsString(action, "updateexit");
            isAll = Js.LooseEqualsString(action, "updateall");
        }

        if (isLtp)
        {
            trade["lasttradedprice"] = price;
        }
        else if (isExit)
        {
            trade["lasttradedprice"] = price;
            if (Js.Truthy(JsonBody.Get(trade, "isexit")))
            {
                trade["price"] = price;
            }
        }
        else if (isAll)
        {
            trade["lasttradedprice"] = price;
            trade["price"] = price;
        }
    }
}
