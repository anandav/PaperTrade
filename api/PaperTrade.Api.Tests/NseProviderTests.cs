using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Json;
using PaperTrade.Api.DataProviders;
using PaperTrade.Api.Endpoints;

namespace PaperTrade.Api.Tests;

public class NseProviderTests
{
    private static readonly JsonObject NseInput = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "nse.json")))!.AsObject();
    private static readonly JsonObject NseOracle = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "nse.oracle.json")))!.AsObject();

    private sealed class FakeTimeProvider(DateTimeOffset start, TimeZoneInfo? localZone = null) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override TimeZoneInfo LocalTimeZone => localZone ?? TimeZoneInfo.Utc;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan delta) => now = now.Add(delta);
    }

    private static BsonValue ParseBson(JsonNode? node)
    {
        if (node is null)
        {
            return BsonNull.Value;
        }
        using var doc = JsonDocument.Parse(node.ToJsonString());
        return BsonJson.FromJson(doc.RootElement);
    }

    private static string SerializeCanonical(BsonValue? value) =>
        OracleJson.Canonical(value is null ? null : JsonNode.Parse(BsonJson.Serialize(value)));

    private static AppConfig BuildSpecConfig()
    {
        var cfg = NseInput["config"]!.AsObject();
        return new AppConfig
        {
            EnableDataApi = true,
            CacheDuration = 60,
            BasketMaxSymbols = cfg["basketMaxSymbols"]!.GetValue<int>(),
            NseEquitiesApi = cfg["nseEquitiesApi"]!.GetValue<string>(),
            NseEquitiesFuturesApi = cfg["nseEquitiesFuturesApi"]!.GetValue<string>(),
            NseEquitiesOptionsApi = cfg["nseEquitiesOptionsApi"]!.GetValue<string>(),
            NseIndicesOptionsApi = cfg["nseIndicesOptionsApi"]!.GetValue<string>(),
            NseCurrencyFuturesListApi2 = cfg["nseCurrencyFuturesListApi2"]!.GetValue<string>(),
            NseCurrencyOptionsApi = cfg["nseCurrencyOptionsApi"]!.GetValue<string>(),
        };
    }

    public static IEnumerable<object[]> CookieCases()
    {
        var inputs = NseInput["cookieCases"]!.AsArray();
        var oracle = NseOracle["cookieCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    public static IEnumerable<object[]> FormatDateCases()
    {
        var oracle = NseOracle["formatDateCases"]!.AsArray();
        foreach (var item in oracle)
        {
            yield return [item!["input"]!.GetValue<string>(), item["result"]!.GetValue<string>()];
        }
    }

    public static IEnumerable<object[]> EncodeUriCases()
    {
        var oracle = NseOracle["encodeUriCases"]!.AsArray();
        foreach (var item in oracle)
        {
            yield return [item!["input"]!.GetValue<string>(), item["result"]!.GetValue<string>()];
        }
    }

    public static IEnumerable<object[]> NormalizeEquityCases()
    {
        var inputs = NseInput["normalizeEquityCases"]!.AsArray();
        var oracle = NseOracle["normalizeEquityCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    public static IEnumerable<object[]> GetCases()
    {
        var inputs = NseInput["getCases"]!.AsArray();
        var oracle = NseOracle["getCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    [Theory]
    [MemberData(nameof(CookieCases))]
    public void Cookie_parsing_and_merging_match_node_oracle(string name, string inputJson, string oracleJson)
    {
        var input = JsonNode.Parse(inputJson)!.AsObject();
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();

        var existing = input["existing"]?.GetValue<string>();
        var setCookies = input["setCookie"] is JsonArray arr
            ? arr.Select(x => x!.GetValue<string>()).ToArray()
            : null;

        Assert.True(oracle["parsed"]!.GetValue<string>() == NseClient.ParseSetCookieHeader(setCookies), $"{name}: parseSetCookieHeader mismatch");
        Assert.True(oracle["merged"]!.GetValue<string>() == NseClient.MergeCookies(existing, setCookies), $"{name}: mergeCookies mismatch");
    }

    [Theory]
    [MemberData(nameof(FormatDateCases))]
    public async Task Format_date_matches_node_oracle(string input, string expected)
    {
        var config = BuildSpecConfig();
        var master = new MasterDataService(new MasterDataContext(config), NullLogger<MasterDataService>.Instance);
        await master.StartAsync(CancellationToken.None);
        var cache = new TtlCache(config);
        var client = new NseClient(cache, (_, _, _) => Task.FromResult<BsonValue?>(null), NullLogger<NseClient>.Instance);
        var quotes = new EquityQuotes(client, config, NullLogger<EquityQuotes>.Instance);
        var nse = new NseProvider(master, client, quotes, config, NullLogger<NseProvider>.Instance);

        Assert.Equal(expected, nse.FormatDate(new BsonString(input)));
    }

    [Theory]
    [MemberData(nameof(EncodeUriCases))]
    public void Encode_uri_component_matches_node_oracle(string input, string expected)
    {
        Assert.Equal(expected, Js.EncodeUriComponent(input));
    }

    [Theory]
    [MemberData(nameof(NormalizeEquityCases))]
    public void Normalize_equity_quote_matches_node_oracle(string name, string inputJson, string oracleJson)
    {
        var input = JsonNode.Parse(inputJson)!.AsObject();
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();
        var symbol = input["symbol"]!.GetValue<string>();
        var raw = input["raw"] is null ? null : ParseBson(input["raw"]);

        var actual = EquityQuotes.NormalizeEquityQuote(raw, symbol, NullLogger.Instance);
        Assert.True(
            OracleJson.Canonical(oracle["result"]) == SerializeCanonical(actual),
            $"{name}: expected {oracle["result"]?.ToJsonString() ?? "null"}, got {(actual is null ? "null" : BsonJson.Serialize(actual))}");
    }

    [Fact]
    public async Task Equity_quotes_batching_and_errors_match_node_oracle()
    {
        var config = BuildSpecConfig();
        var mockMap = NseInput["equityQuoteMock"]!.AsObject();
        var symbols = NseInput["equityQuoteSymbols"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray();

        var cache = new TtlCache(config);
        var client = new NseClient(
            cache,
            (url, _, _) =>
            {
                var idx = url.IndexOf("symbol=", StringComparison.Ordinal);
                var sym = Uri.UnescapeDataString(url[(idx + "symbol=".Length)..]);
                var entry = mockMap[sym];
                if (entry is JsonValue val && val.TryGetValue<string>(out var s) && s == "__THROW__")
                {
                    throw new HttpRequestException("simulated network failure");
                }
                return Task.FromResult<BsonValue?>(entry is null ? null : ParseBson(entry));
            },
            NullLogger<NseClient>.Instance);
        var equityQuotes = new EquityQuotes(client, config, NullLogger<EquityQuotes>.Instance);

        var actual = await equityQuotes.GetEquityQuotesAsync(symbols, concurrency: 2);
        Assert.Equal(OracleJson.Canonical(NseOracle["equityQuotesResult"]), SerializeCanonical(actual));
    }

    [Theory]
    [MemberData(nameof(GetCases))]
    public async Task Nse_get_live_actions_match_node_oracle(string name, string caseJson, string oracleJson)
    {
        var config = BuildSpecConfig();
        var master = new MasterDataService(new MasterDataContext(config), NullLogger<MasterDataService>.Instance);
        await master.StartAsync(CancellationToken.None);

        var payloads = NseInput["payloads"]!.AsObject();
        var recordedCalls = new JsonArray();
        var cache = new TtlCache(config);
        var client = new NseClient(
            cache,
            (url, options, _) =>
            {
                JsonNode? optsNode = null;
                if (options is not null && (options.Referer is not null || options.WarmPath is not null))
                {
                    var obj = new JsonObject();
                    if (options.Referer is not null)
                    {
                        obj["referer"] = options.Referer;
                    }
                    if (options.WarmPath is not null)
                    {
                        obj["warmPath"] = options.WarmPath;
                    }
                    optsNode = obj;
                }
                recordedCalls.Add(new JsonObject { ["url"] = url, ["options"] = optsNode });
                var match = payloads.TryGetPropertyValue(url, out var p) ? p : null;
                return Task.FromResult<BsonValue?>(match is null ? null : ParseBson(match));
            },
            NullLogger<NseClient>.Instance);
        var equityQuotes = new EquityQuotes(client, config, NullLogger<EquityQuotes>.Instance);
        var nse = new NseProvider(master, client, equityQuotes, config, NullLogger<NseProvider>.Instance);

        var testCase = JsonNode.Parse(caseJson)!.AsObject();
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();
        var strategy = ParseBson(testCase["strategy"]);
        var action = ParseBson(testCase["action"]);

        if (oracle["error"] is JsonValue errVal)
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => nse.GetNonInitAsync(strategy, action));
            Assert.False(ex is ApiException, $"{name}: expected unhandled 500 exception like Node ({errVal.GetValue<string>()}), got ApiException {ex.Message}");
            Assert.True(
                OracleJson.Canonical(oracle["calls"]) == OracleJson.Canonical(recordedCalls),
                $"{name}: URL/options calls mismatch before error.");
            return;
        }

        var actual = await nse.GetNonInitAsync(strategy, action);
        Assert.True(
            OracleJson.Canonical(oracle["calls"]) == OracleJson.Canonical(recordedCalls),
            $"{name}: URL/options calls mismatch.\nExpected: {oracle["calls"]!.ToJsonString()}\nActual:   {recordedCalls.ToJsonString()}");
        Assert.True(
            OracleJson.Canonical(oracle["result"]) == SerializeCanonical(actual),
            $"{name}: result mismatch.\nExpected: {oracle["result"]!.ToJsonString()}\nActual:   {BsonJson.Serialize(actual)}");
    }

    [Fact]
    public async Task Decision_D12_empty_expiry_falls_back_to_last_thursday_of_local_month()
    {
        var config = BuildSpecConfig();
        var ist = TimeZoneInfo.CreateCustomTimeZone("IST", TimeSpan.FromHours(5.5), "IST", "IST");
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 30, 20, 0, 0, TimeSpan.Zero), ist);
        var master = new MasterDataService(new MasterDataContext(config), NullLogger<MasterDataService>.Instance);
        await master.StartAsync(CancellationToken.None);

        string? requestedUrl = null;
        var cache = new TtlCache(config, clock);
        var client = new NseClient(
            cache,
            (url, _, _) =>
            {
                requestedUrl = url;
                return Task.FromResult<BsonValue?>(null);
            },
            NullLogger<NseClient>.Instance);
        var quotes = new EquityQuotes(client, config, NullLogger<EquityQuotes>.Instance);
        var nse = new NseProvider(master, client, quotes, config, NullLogger<NseProvider>.Instance, clock);

        var strategy = new BsonDocument
        {
            ["symbol"] = "NIFTY",
            ["symboltype"] = "Indices",
            ["expiry"] = "",
            ["trades"] = new BsonArray
            {
                new BsonDocument { ["tradetype"] = "Call", ["selectedstrike"] = 25000, ["isexit"] = false, ["price"] = 10, ["lasttradedprice"] = 0 },
            },
        };

        await nse.GetNonInitAsync(strategy, new BsonString("updateltp"));
        Assert.EndsWith("expiry=31-Dec-2026", requestedUrl);
    }

    [Fact]
    public async Task Ttl_cache_dedupes_inflight_skips_null_and_expires_on_ttl()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var cache = new TtlCache(new AppConfig { CacheDuration = 60 }, clock);
        var calls = 0;

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<BsonValue?> SlowFetch()
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
            return new BsonDocument("v", calls);
        }

        var t1 = cache.GetOrFetchAsync("k1", SlowFetch);
        var t2 = cache.GetOrFetchAsync("k1", SlowFetch);
        gate.SetResult();
        var r1 = await t1;
        var r2 = await t2;
        Assert.Equal(1, calls);
        Assert.Equal(1, r1!["v"].AsInt32);
        Assert.Equal(1, r2!["v"].AsInt32);

        clock.Advance(TimeSpan.FromSeconds(59));
        var r3 = await cache.GetOrFetchAsync("k1", () =>
        {
            calls++;
            return Task.FromResult<BsonValue?>(new BsonDocument("v", 99));
        });
        Assert.Equal(1, calls);
        Assert.Equal(1, r3!["v"].AsInt32);

        clock.Advance(TimeSpan.FromSeconds(2));
        var r4 = await cache.GetOrFetchAsync("k1", () =>
        {
            calls++;
            return Task.FromResult<BsonValue?>(new BsonDocument("v", 2));
        });
        Assert.Equal(2, calls);
        Assert.Equal(2, r4!["v"].AsInt32);

        var nullCalls = 0;
        Assert.Null(await cache.GetOrFetchAsync("knull", () =>
        {
            nullCalls++;
            return Task.FromResult<BsonValue?>(null);
        }));
        var afterNull = await cache.GetOrFetchAsync("knull", () =>
        {
            nullCalls++;
            return Task.FromResult<BsonValue?>(new BsonDocument("ok", true));
        });
        Assert.Equal(2, nullCalls);
        Assert.True(afterNull!["ok"].AsBoolean);
    }

    [Fact]
    public async Task Nse_client_http_flow_and_header_order_match_node_oracle()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var cache = new TtlCache(new AppConfig { CacheDuration = 60 }, clock);
        var recordedRequests = new JsonArray();
        var delays = new List<TimeSpan>();
        var apiAttempt = 0;
        var reqCounter = 0;

        using var client = new NseClient(
            cache,
            (req, _) =>
            {
                reqCounter++;
                var url = req.RequestUri!.ToString();
                var headersArr = new JsonArray();
                foreach (var h in req.Headers.NonValidated)
                {
                    headersArr.Add(new JsonArray(h.Key, h.Value.ToString()));
                }
                recordedRequests.Add(new JsonObject { ["url"] = url, ["headers"] = headersArr });

                if (url == NseClient.NseHome)
                {
                    return Task.FromResult(new NseHttpResponse(200, [$"nsit=home{reqCounter}; Path=/; HttpOnly", "ak=1; Secure"], "<html></html>"));
                }
                if (url.Contains("/get-quotes/equity", StringComparison.Ordinal))
                {
                    return Task.FromResult(new NseHttpResponse(200, ["ak=2; Path=/", "warm=ok; Path=/"], "<html></html>"));
                }

                apiAttempt++;
                if (apiAttempt == 1)
                {
                    return Task.FromResult(new NseHttpResponse(403, [], "Forbidden"));
                }
                if (apiAttempt == 2)
                {
                    return Task.FromResult(new NseHttpResponse(503, [], "Unavailable"));
                }
                return Task.FromResult(new NseHttpResponse(200, ["api=done; Path=/"], """{"priceInfo":{"lastPrice":1500}}"""));
            },
            NullLogger<NseClient>.Instance,
            clock,
            (d, _) =>
            {
                delays.Add(d);
                return Task.CompletedTask;
            });

        Assert.Null(await client.GetDataAsync(""));
        Assert.Null(await client.GetDataAsync("https://www.nseindia.com/api/quote?symbol="));
        Assert.Null(await client.GetDataAsync("https://www.nseindia.com/api/quote?symbol=%20"));
        Assert.Empty(recordedRequests);

        var opts = new NseRequestOptions(
            Referer: "https://www.nseindia.com/get-quotes/equity?symbol=INFY",
            WarmPath: "/get-quotes/equity?symbol=INFY");

        var r1 = await client.GetDataAsync("https://www.nseindia.com/api/quote?symbol=INFY", opts);
        var r2 = await client.GetDataAsync("https://www.nseindia.com/api/quote?symbol=INFY", opts);
        clock.Advance(TimeSpan.FromMinutes(2));
        var r3 = await client.GetDataAsync("https://www.nseindia.com/api/quote?symbol=TCS");

        Assert.Equal([TimeSpan.FromMilliseconds(750), TimeSpan.FromMilliseconds(1500)], delays);
        var oracleFlow = NseOracle["httpFlow"]!.AsObject();
        Assert.Equal(OracleJson.Canonical(oracleFlow["first"]), SerializeCanonical(r1));
        Assert.Equal(OracleJson.Canonical(oracleFlow["cachedHit"]), SerializeCanonical(r2));
        Assert.Equal(OracleJson.Canonical(oracleFlow["secondSymbol"]), SerializeCanonical(r3));
        Assert.Equal(OracleJson.Canonical(oracleFlow["requests"]), OracleJson.Canonical(recordedRequests));
    }

    [Fact]
    public async Task Cancelling_one_caller_does_not_abort_shared_inflight_nse_fetch()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var cache = new TtlCache(new AppConfig { CacheDuration = 60 }, clock);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fetchCount = 0;

        using var client = new NseClient(
            cache,
            async (_, _, ct) =>
            {
                Interlocked.Increment(ref fetchCount);
                Assert.False(ct.CanBeCanceled);
                started.TrySetResult();
                await release.Task;
                return new BsonDocument("lastPrice", 1550);
            },
            NullLogger<NseClient>.Instance);

        using var caller1Cts = new CancellationTokenSource();
        using var caller2Cts = new CancellationTokenSource();

        var caller1 = client.GetDataAsync("https://www.nseindia.com/api/quote?symbol=INFY", cancellationToken: caller1Cts.Token);
        await started.Task;
        var caller2 = client.GetDataAsync("https://www.nseindia.com/api/quote?symbol=INFY", cancellationToken: caller2Cts.Token);

        caller1Cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => caller1);

        release.SetResult();
        var r2 = await caller2;
        Assert.NotNull(r2);
        Assert.Equal(1550, r2!["lastPrice"].AsInt32);
        Assert.Equal(1, fetchCount);

        var r3 = await client.GetDataAsync("https://www.nseindia.com/api/quote?symbol=INFY");
        Assert.Equal(1550, r3!["lastPrice"].AsInt32);
        Assert.Equal(1, fetchCount);
    }

    [Fact]
    public async Task Splitplan_quotes_and_data_live_endpoints_work_through_http_pipeline()
    {
        var config = BuildSpecConfig();
        var payloads = NseInput["payloads"]!.AsObject();

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton(_ => new MongoContext(new AppConfig { DbConnectionString = "mongodb://localhost:27017/test" }));
        builder.Services.AddSingleton<MasterDataContext>();
        builder.Services.AddSingleton(_ => new MasterDataService(new MasterDataContext(config), NullLogger<MasterDataService>.Instance));
        builder.Services.AddSingleton<TtlCache>();
        builder.Services.AddSingleton(sp => new NseClient(
            sp.GetRequiredService<TtlCache>(),
            (url, _, _) => Task.FromResult<BsonValue?>(payloads.TryGetPropertyValue(url, out var p) && p is not null ? ParseBson(p) : null),
            NullLogger<NseClient>.Instance));
        builder.Services.AddSingleton<EquityQuotes>();
        builder.Services.AddSingleton<NseProvider>();
        builder.Services.AddSingleton(_ => new CboeProvider((_, _) => Task.FromResult<string?>(null), config, NullLogger<CboeProvider>.Instance, TimeProvider.System));
        builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));

        var app = builder.Build();
        app.UseMiddleware<ErrorHandlingMiddleware>();
        app.UseRouting();
        app.MapDataEndpoints();
        app.MapSplitPlanEndpoints();
        app.UseEndpoints(_ => { });
        var pipeline = ((IApplicationBuilder)app).Build();

        async Task<(int Status, JsonNode Body)> PostAsync(string path, string jsonBody)
        {
            var ctx = new DefaultHttpContext { RequestServices = app.Services };
            ctx.Request.Method = "POST";
            ctx.Request.Path = path;
            var bytes = Encoding.UTF8.GetBytes(jsonBody);
            ctx.Request.ContentType = "application/json";
            ctx.Request.ContentLength = bytes.Length;
            ctx.Request.Body = new MemoryStream(bytes);
            var outStream = new MemoryStream();
            ctx.Response.Body = outStream;
            await pipeline(ctx);
            outStream.Position = 0;
            using var reader = new StreamReader(outStream, Encoding.UTF8);
            return (ctx.Response.StatusCode, JsonNode.Parse(await reader.ReadToEndAsync())!);
        }

        var (qStatus, qBody) = await PostAsync("/splitplan/quotes", """{"symbols":[" infy ","TCS","INFY","NOTAREALSYM","bad sym!"]}""");
        Assert.Equal(200, qStatus);
        var quotes = qBody["quotes"]!.AsArray();
        Assert.Equal(3, quotes.Count);
        Assert.Equal("INFY", quotes[0]!["symbol"]!.GetValue<string>());
        Assert.Equal(1540.25, quotes[0]!["lastPrice"]!.GetValue<double>());
        Assert.Equal("Infosys Limited", quotes[0]!["companyName"]!.GetValue<string>());
        Assert.Equal("TCS", quotes[1]!["symbol"]!.GetValue<string>());
        Assert.Equal(3850, quotes[1]!["lastPrice"]!.GetValue<double>());
        Assert.Equal("NOTAREALSYM", quotes[2]!["symbol"]!.GetValue<string>());
        Assert.Null(quotes[2]!["lastPrice"]);
        Assert.Equal("No NSE price found for this symbol.", quotes[2]!["error"]!.GetValue<string>());
        Assert.NotNull(qBody["fetchedon"]?.GetValue<string>());

        var (dStatus, dBody) = await PostAsync(
            "/data/",
            """{"portfolio":{"exchange":"NSE"},"action":"updateltp","strategy":{"symbol":"NIFTY","symboltype":"Indices","expiry":"2026-11-26","trades":[{"symbol":"NIFTY","tradetype":"Future","isexit":false,"price":25000,"lasttradedprice":0}]}}""");
        Assert.Equal(200, dStatus);
        Assert.Equal(25145.6, dBody["trades"]![0]!["lasttradedprice"]!.GetValue<double>());
    }
}
