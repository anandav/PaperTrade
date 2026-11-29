using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.DataProviders;

public sealed class EquityQuotes(NseClient nseClient, AppConfig config, ILogger<EquityQuotes> logger)
{
    public const int DefaultConcurrency = 4;

    public static string? BuildNseUrl(string? template, string? equity, ILogger logger)
    {
        if (string.IsNullOrEmpty(template))
        {
            logger.LogError("NSE URL template missing from config");
            return null;
        }
        var trimmed = equity is null ? "" : Js.Trim(equity);
        if (trimmed.Length == 0)
        {
            logger.LogError("NSE URL build skipped: empty symbol parameter template={Template}", template);
            return null;
        }
        var encoded = Js.EncodeUriComponent(Js.ToUpperCase(trimmed));
        var idx = template.IndexOf("PARAMETER", StringComparison.Ordinal);
        return idx < 0 ? template : string.Concat(template.AsSpan(0, idx), encoded, template.AsSpan(idx + "PARAMETER".Length));
    }

    public static BsonValue? NormalizeEquityQuote(BsonValue? data, string symbol, ILogger logger)
    {
        if (!Js.Truthy(data))
        {
            return null;
        }
        if (data is not BsonDocument dataDoc)
        {
            return data;
        }

        var existingPriceInfo = JsonBody.Get(dataDoc, "priceInfo");
        if (Js.Truthy(existingPriceInfo) && JsonBody.Get(existingPriceInfo!, "lastPrice") is { IsBsonNull: false, IsBsonUndefined: false })
        {
            return dataDoc;
        }

        var row = JsonBody.Get(dataDoc, "equityResponse") is BsonArray eqArr && eqArr.Count > 0
            ? eqArr[0]
            : null;
        if (!Js.Truthy(row))
        {
            logger.LogWarning("NSE equity quote: unexpected payload shape symbol={Symbol} keys=[{Keys}]", symbol, string.Join(", ", dataDoc.Names));
            return dataDoc;
        }

        var orderBook = JsonBody.Get(row!, "orderBook");
        var tradeInfo = JsonBody.Get(row!, "tradeInfo");
        var metaData = JsonBody.Get(row!, "metaData");
        var rowPriceInfo = JsonBody.Get(row!, "priceInfo");

        var lastPriceRaw = CoalesceNullish(
            JsonBody.Get(orderBook ?? BsonNull.Value, "lastPrice"),
            JsonBody.Get(tradeInfo ?? BsonNull.Value, "lastPrice"),
            JsonBody.Get(metaData ?? BsonNull.Value, "closePrice"),
            JsonBody.Get(metaData ?? BsonNull.Value, "previousClose"),
            JsonBody.Get(rowPriceInfo ?? BsonNull.Value, "lastPrice"));

        if (lastPriceRaw is null || double.IsNaN(Js.ToNumber(lastPriceRaw)))
        {
            logger.LogWarning(
                "NSE equity quote: lastPrice missing in NextApi payload symbol={Symbol} hasOrderBook={HasOb} hasTradeInfo={HasTi}",
                symbol,
                Js.Truthy(orderBook),
                Js.Truthy(tradeInfo));
        }
        else
        {
            logger.LogInformation(
                "NSE equity quote ok symbol={Symbol} lastPrice={LastPrice} company={Company}",
                symbol,
                Js.ToNumber(lastPriceRaw),
                JsonBody.Get(metaData ?? BsonNull.Value, "companyName"));
        }

        var priceInfo = new BsonDocument();
        if (rowPriceInfo is BsonDocument rowPriceDoc)
        {
            foreach (var element in rowPriceDoc)
            {
                priceInfo[element.Name] = element.Value;
            }
        }
        priceInfo["lastPrice"] = lastPriceRaw is not null ? Js.Number(Js.ToNumber(lastPriceRaw)) : BsonNull.Value;
        priceInfo["open"] = GetOrUndefined(metaData, "open");
        priceInfo["previousClose"] = GetOrUndefined(metaData, "previousClose");
        priceInfo["close"] = GetOrUndefined(metaData, "closePrice");
        priceInfo["dayHigh"] = GetOrUndefined(metaData, "dayHigh");
        priceInfo["dayLow"] = GetOrUndefined(metaData, "dayLow");

        var normalized = new BsonDocument();
        foreach (var element in dataDoc)
        {
            normalized[element.Name] = element.Value;
        }
        normalized["priceInfo"] = priceInfo;
        normalized["info"] = Js.Truthy(metaData) ? metaData! : new BsonDocument("symbol", symbol);
        return normalized;
    }

    private static BsonValue? CoalesceNullish(params BsonValue?[] values)
    {
        foreach (var v in values)
        {
            if (v is not null && !v.IsBsonNull && !v.IsBsonUndefined)
            {
                return v;
            }
        }
        return null;
    }

    private static BsonValue GetOrUndefined(BsonValue? container, string key) =>
        container is BsonDocument doc && doc.TryGetValue(key, out var val) ? val : BsonUndefined.Value;

    public async Task<BsonValue?> GetEquityDetailAsync(string? equity, CancellationToken cancellationToken = default)
    {
        var symbol = Js.ToUpperCase(Js.Trim(equity ?? ""));
        if (symbol.Length == 0)
        {
            logger.LogError("GetEquitiyDetail skipped: empty equity symbol");
            return null;
        }
        var url = BuildNseUrl(config.NseEquitiesApi, symbol, logger);
        var encoded = Js.EncodeUriComponent(symbol);
        var raw = await nseClient.GetDataAsync(
            url,
            new NseRequestOptions(
                Referer: $"https://www.nseindia.com/get-quotes/equity?symbol={encoded}",
                WarmPath: $"/get-quotes/equity?symbol={encoded}"),
            cancellationToken);
        return NormalizeEquityQuote(raw, symbol, logger);
    }

    public async Task<BsonArray> GetEquityQuotesAsync(
        IReadOnlyList<string> symbols,
        int concurrency = DefaultConcurrency,
        CancellationToken cancellationToken = default)
    {
        var batchSize = concurrency > 0 ? concurrency : DefaultConcurrency;
        var quotes = new BsonArray();
        for (var i = 0; i < symbols.Count; i += batchSize)
        {
            var count = Math.Min(batchSize, symbols.Count - i);
            var tasks = new Task<BsonDocument>[count];
            for (var j = 0; j < count; j++)
            {
                tasks[j] = FetchQuoteAsync(symbols[i + j], cancellationToken);
            }
            var batch = await Task.WhenAll(tasks);
            foreach (var item in batch)
            {
                quotes.Add(item);
            }
        }
        return quotes;
    }

    private async Task<BsonDocument> FetchQuoteAsync(string symbol, CancellationToken cancellationToken)
    {
        try
        {
            var data = await GetEquityDetailAsync(symbol, cancellationToken);
            var priceInfo = Js.Truthy(data) ? JsonBody.Get(data!, "priceInfo") : null;
            var lastPrice = Js.Truthy(priceInfo) ? Js.ToNumber(JsonBody.Get(priceInfo!, "lastPrice")) : double.NaN;
            if (!double.IsFinite(lastPrice) || lastPrice <= 0)
            {
                return new BsonDocument
                {
                    ["symbol"] = symbol,
                    ["lastPrice"] = BsonNull.Value,
                    ["error"] = "No NSE price found for this symbol.",
                };
            }
            var info = JsonBody.Get(data!, "info");
            var cn = Js.Truthy(info) ? JsonBody.Get(info!, "companyName") : null;
            return new BsonDocument
            {
                ["symbol"] = symbol,
                ["lastPrice"] = Js.Number(lastPrice),
                ["companyName"] = Js.Truthy(cn) ? cn! : new BsonString(""),
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Equity quote failed symbol={Symbol} message={Message}", symbol, ex.Message);
            return new BsonDocument
            {
                ["symbol"] = symbol,
                ["lastPrice"] = BsonNull.Value,
                ["error"] = "Could not reach NSE for this symbol.",
            };
        }
    }
}
