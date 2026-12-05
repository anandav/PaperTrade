using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Json;
using PaperTrade.Api.DataProviders;
using PaperTrade.Api.Endpoints;

namespace PaperTrade.Api.Tests;

public class MasterDataTests
{
    private static readonly JsonObject DataInput = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "data.json")))!.AsObject();
    private static readonly JsonObject DataOracle = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "data.oracle.json")))!.AsObject();

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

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

    private static string SerializeCanonical(BsonValue value) =>
        OracleJson.Canonical(JsonNode.Parse(BsonJson.Serialize(value)));

    private static BsonDocument MinimalSeed() => new()
    {
        ["generatedon"] = "2026-11-15T11:45:31Z",
        ["datasets"] = new BsonDocument
        {
            ["indices"] = new BsonArray { new BsonDocument { ["symbol"] = "NIFTY 50", ["name"] = "NIFTY 50" } },
            ["fo_stocks"] = new BsonArray { "INFY", "TCS" },
            ["currency"] = new BsonArray { new BsonDocument { ["symbol"] = "USDINR", ["unit"] = "USD" } },
            ["lotsizes"] = new BsonArray(),
            ["equities"] = new BsonArray { new BsonDocument { ["symbol"] = "INFY" } },
        },
    };

    public static IEnumerable<object[]> LotSizeCases()
    {
        var inputs = DataInput["lotSizeCases"]!.AsArray();
        var oracle = DataOracle["lotSizeCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!["result"]!.ToJsonString()];
        }
    }

    public static IEnumerable<object[]> TradeTypeCases()
    {
        var inputs = DataInput["tradeTypeCases"]!.AsArray();
        var oracle = DataOracle["tradeTypeCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!["strategy"]!.ToJsonString(), oracle[i]!["result"]!.ToJsonString()];
        }
    }

    public static IEnumerable<object[]> RouterCases()
    {
        var inputs = DataInput["routerCases"]!.AsArray();
        var oracle = DataOracle["routerCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!["body"]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    [Theory]
    [MemberData(nameof(LotSizeCases))]
    public async Task Lot_size_matches_node_oracle(string name, string inputJson, string expectedJson)
    {
        var service = new MasterDataService(new MasterDataContext(new AppConfig()), NullLogger<MasterDataService>.Instance);
        await service.StartAsync(CancellationToken.None);

        var input = JsonNode.Parse(inputJson)!.AsObject();
        BsonValue? symbol = input.ContainsKey("symbol") ? ParseBson(input["symbol"]) : null;
        BsonValue? expiry = input.ContainsKey("expiry") ? ParseBson(input["expiry"]) : null;

        var actual = service.GetLotSizeValue(symbol, expiry);
        Assert.True(
            OracleJson.Canonical(JsonNode.Parse(expectedJson)) == SerializeCanonical(actual),
            $"{name}: expected {expectedJson}, got {BsonJson.Serialize(actual)}");
    }

    private static NseProvider CreateNseProvider(MasterDataService master, AppConfig config)
    {
        var cache = new TtlCache(config);
        var client = new NseClient(cache, (_, _, _) => Task.FromResult<BsonValue?>(null), NullLogger<NseClient>.Instance);
        var quotes = new EquityQuotes(client, config, NullLogger<EquityQuotes>.Instance);
        return new NseProvider(master, client, quotes, config, NullLogger<NseProvider>.Instance);
    }

    [Fact]
    public async Task Custom_seed_build_symbols_matches_node_oracle()
    {
        var customSeed = ParseBson(DataInput["customSeed"]).AsBsonDocument;
        var master = new MasterDataService(false, null, customSeed, NullLogger<MasterDataService>.Instance, TimeProvider.System);
        await master.StartAsync(CancellationToken.None);
        var nse = CreateNseProvider(master, new AppConfig());

        var actual = nse.BuildSymbols();
        Assert.Equal(OracleJson.Canonical(DataOracle["customSeedSymbols"]), SerializeCanonical(actual));
    }

    [Theory]
    [MemberData(nameof(TradeTypeCases))]
    public void Trade_types_match_jmespath_oracle(string name, string strategyJson, string expectedJson)
    {
        var strategy = ParseBson(JsonNode.Parse(strategyJson));
        var actual = NseProvider.GetTradeTypes(strategy);
        Assert.True(
            OracleJson.Canonical(JsonNode.Parse(expectedJson)) == SerializeCanonical(actual),
            $"{name}: expected {expectedJson}, got {BsonJson.Serialize(actual)}");
    }

    [Theory]
    [MemberData(nameof(RouterCases))]
    public async Task Data_router_matches_node_oracle(string name, string bodyJson, string oracleJson)
    {
        var config = new AppConfig { BasketMaxSymbols = DataInput["basketMaxSymbols"]!.GetValue<int>() };
        var master = new MasterDataService(new MasterDataContext(config), NullLogger<MasterDataService>.Instance);
        await master.StartAsync(CancellationToken.None);
        var nse = CreateNseProvider(master, config);
        var cboe = new CboeProvider((_, _) => Task.FromResult<string?>(null), config, NullLogger<CboeProvider>.Instance, TimeProvider.System);

        var body = ParseBson(JsonNode.Parse(bodyJson));
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();

        if (oracle["error"] is JsonValue errVal)
        {
            var ex = await Assert.ThrowsAnyAsync<Exception>(() => DataEndpoints.HandleBodyAsync(body, nse, cboe, CancellationToken.None));
            Assert.False(ex is ApiException, $"{name}: expected unhandled 500 exception like Node ({errVal.GetValue<string>()}), got ApiException {ex.Message}");
            return;
        }

        var actual = await DataEndpoints.HandleBodyAsync(body, nse, cboe, CancellationToken.None);
        Assert.True(
            OracleJson.Canonical(oracle["result"]) == SerializeCanonical(actual),
            $"{name}: response mismatch");
    }

    [Fact]
    public async Task Store_load_supports_ttl_refresh_and_failure_backoff()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var calls = 0;
        var shouldFail = false;
        var lotValue = 50;

        Task<List<BsonDocument>> Loader(string[] ids, CancellationToken ct)
        {
            calls++;
            if (shouldFail)
            {
                throw new InvalidOperationException("transient error");
            }
            return Task.FromResult(new List<BsonDocument>
            {
                new()
                {
                    ["_id"] = "NSE:indices",
                    ["kind"] = "indices",
                    ["data"] = new BsonArray { new BsonDocument { ["symbol"] = "NIFTY 50", ["name"] = "NIFTY 50" } },
                    ["fetchedon"] = "2026-11-29T10:00:00Z",
                },
                new()
                {
                    ["_id"] = "NSE:fo_stocks",
                    ["kind"] = "fo_stocks",
                    ["data"] = new BsonArray { "INFY" },
                    ["fetchedon"] = "2026-11-29T10:00:00Z",
                    ["version"] = 2,
                },
                new()
                {
                    ["_id"] = "NSE:lotsizes",
                    ["kind"] = "lotsizes",
                    ["data"] = new BsonArray { new BsonDocument { ["symbol"] = "INFY", ["lotsize"] = lotValue } },
                    ["fetchedon"] = "2026-11-29T10:00:00Z",
                },
                new()
                {
                    ["_id"] = "NSE:currency",
                    ["kind"] = "currency",
                    ["data"] = new BsonArray { new BsonDocument { ["symbol"] = "USDINR", ["unit"] = "USD" } },
                    ["fetchedon"] = "2026-11-29T10:00:00Z",
                },
                new()
                {
                    ["_id"] = "NSE:equities",
                    ["kind"] = "equities",
                    ["data"] = new BsonArray { new BsonDocument { ["symbol"] = "INFY" } },
                    ["fetchedon"] = "2026-11-29T10:00:00Z",
                },
            });
        }

        var service = new MasterDataService(true, Loader, MinimalSeed(), NullLogger<MasterDataService>.Instance, clock);
        await service.StartAsync(CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Equal("store", service.GetDataset("fo_stocks").Source);
        Assert.Equal(50, service.GetLotSize("INFY"));

        clock.Advance(TimeSpan.FromHours(5));
        Assert.Equal(50, service.GetLotSize("INFY"));
        Assert.Equal(1, calls);

        lotValue = 75;
        clock.Advance(TimeSpan.FromHours(2));
        var refreshTask = service.RefreshInBackground();
        Assert.NotNull(refreshTask);
        await refreshTask;
        Assert.Equal(2, calls);
        Assert.Equal(75, service.GetLotSize("INFY"));

        shouldFail = true;
        clock.Advance(TimeSpan.FromHours(7));
        refreshTask = service.RefreshInBackground();
        Assert.NotNull(refreshTask);
        await refreshTask;
        Assert.Equal(3, calls);
        Assert.Equal(75, service.GetLotSize("INFY"));

        shouldFail = false;
        lotValue = 100;
        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Null(service.RefreshInBackground());
        Assert.Equal(3, calls);

        clock.Advance(TimeSpan.FromMinutes(2));
        refreshTask = service.RefreshInBackground();
        Assert.NotNull(refreshTask);
        await refreshTask;
        Assert.Equal(4, calls);
        Assert.Equal(100, service.GetLotSize("INFY"));
    }

    [Fact]
    public async Task Store_load_ignores_empty_dataset_and_falls_back_to_seed()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var calls = 0;

        Task<List<BsonDocument>> Loader(string[] ids, CancellationToken ct)
        {
            calls++;
            return Task.FromResult(new List<BsonDocument>
            {
                new()
                {
                    ["_id"] = "NSE:indices",
                    ["kind"] = "indices",
                    ["data"] = new BsonArray(),
                },
                new()
                {
                    ["_id"] = "NSE:fo_stocks",
                    ["kind"] = "fo_stocks",
                    ["data"] = new BsonArray { "INFY" },
                },
            });
        }

        var service = new MasterDataService(true, Loader, MinimalSeed(), NullLogger<MasterDataService>.Instance, clock);
        await service.StartAsync(CancellationToken.None);

        Assert.Equal(1, calls);
        Assert.Equal("seed", service.GetDataset("indices").Source);
        Assert.Equal("store", service.GetDataset("fo_stocks").Source);

        clock.Advance(TimeSpan.FromMinutes(11));
        var refreshTask = service.RefreshInBackground();
        Assert.NotNull(refreshTask);
        await refreshTask;
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Master_data_database_name_matches_node_trimming()
    {
        Assert.Equal("papertrade_master", MasterDataContext.ResolveDatabaseName(new AppConfig { MasterDataDbName = null }));
        Assert.Equal("papertrade_master", MasterDataContext.ResolveDatabaseName(new AppConfig { MasterDataDbName = "" }));
        Assert.Equal("", MasterDataContext.ResolveDatabaseName(new AppConfig { MasterDataDbName = "   " }));
        Assert.Equal("custom_db", MasterDataContext.ResolveDatabaseName(new AppConfig { MasterDataDbName = " custom_db " }));
    }

    [Fact]
    public async Task Cboe_provider_extracts_data_array_and_caches_for_24_hours()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var calls = 0;
        string? response = """{"data":[{"symbol":"SPX"},null,{"symbol":"VIX"}]}""";

        var cboe = new CboeProvider(
            (url, ct) =>
            {
                calls++;
                return Task.FromResult<string?>(response);
            },
            new AppConfig { CboeListApi = "https://cboe.test/symbols.json" },
            NullLogger<CboeProvider>.Instance,
            clock);

        var first = await cboe.GetInitAsync(CancellationToken.None);
        var arr = Assert.IsType<BsonArray>(first);
        Assert.Equal(2, arr.Count);
        Assert.Equal("SPX", arr[0]["symbol"].AsString);
        Assert.Equal("VIX", arr[1]["symbol"].AsString);
        Assert.Equal(1, calls);

        clock.Advance(TimeSpan.FromHours(23));
        var cached = await cboe.GetInitAsync(CancellationToken.None);
        Assert.Same(arr, cached);
        Assert.Equal(1, calls);

        clock.Advance(TimeSpan.FromHours(2));
        await cboe.GetInitAsync(CancellationToken.None);
        Assert.Equal(2, calls);

        var emptyUrlCboe = new CboeProvider(
            (_, _) => Task.FromResult<string?>(null),
            new AppConfig { CboeListApi = null },
            NullLogger<CboeProvider>.Instance,
            clock);
        Assert.True((await emptyUrlCboe.GetInitAsync(CancellationToken.None)).IsBsonNull);

        var badJsonCboe = new CboeProvider(
            (_, _) => Task.FromResult<string?>("{bad"),
            new AppConfig { CboeListApi = "https://cboe.test/symbols.json" },
            NullLogger<CboeProvider>.Instance,
            clock);
        Assert.True((await badJsonCboe.GetInitAsync(CancellationToken.None)).IsBsonNull);
    }

    private static (RequestDelegate Pipeline, IServiceProvider Services) BuildDataPipeline(AppConfig config)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton<MasterDataContext>();
        builder.Services.AddSingleton(_ => new MasterDataService(false, null, MinimalSeed(), NullLogger<MasterDataService>.Instance, TimeProvider.System));
        builder.Services.AddSingleton<TtlCache>();
        builder.Services.AddSingleton(sp => new NseClient(sp.GetRequiredService<TtlCache>(), (_, _, _) => Task.FromResult<BsonValue?>(null), NullLogger<NseClient>.Instance));
        builder.Services.AddSingleton<EquityQuotes>();
        builder.Services.AddSingleton<NseProvider>();
        builder.Services.AddSingleton(_ => new CboeProvider((_, _) => Task.FromResult<string?>(null), config, NullLogger<CboeProvider>.Instance, TimeProvider.System));
        builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));

        var app = builder.Build();
        app.UseMiddleware<ErrorHandlingMiddleware>();
        app.UseDataDisabledGate(config);
        app.UseRouting();
        app.Use((context, next) =>
        {
            if (context.GetEndpoint()?.DisplayName == "405 HTTP Method Not Supported")
            {
                context.SetEndpoint(null);
            }
            return next(context);
        });
        if (config.EnableDataApi)
        {
            app.MapDataEndpoints();
        }
        app.UseEndpoints(_ => { });
        app.Run(_ => throw new ApiException(StatusCodes.Status404NotFound, "Not Found"));

        return (((IApplicationBuilder)app).Build(), app.Services);
    }

    private static async Task<(int Status, JsonNode Body)> SendAsync(
        (RequestDelegate Pipeline, IServiceProvider Services) host,
        string method,
        string path,
        string? rawBody = null)
    {
        var context = new DefaultHttpContext { RequestServices = host.Services };
        context.Request.Method = method;
        context.Request.Path = path;
        if (rawBody is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(rawBody);
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
        }
        var responseStream = new MemoryStream();
        context.Response.Body = responseStream;

        await host.Pipeline(context);

        responseStream.Position = 0;
        using var reader = new StreamReader(responseStream, Encoding.UTF8);
        var text = await reader.ReadToEndAsync();
        return (context.Response.StatusCode, JsonNode.Parse(text)!);
    }

    [Fact]
    public async Task Http_pipeline_routes_data_with_and_without_slash_and_enforces_disabled_gate()
    {
        var enabled = BuildDataPipeline(new AppConfig { EnableDataApi = true });

        var (s1, b1) = await SendAsync(enabled, "POST", "/data", """{"portfolio":{"exchange":"NSE"},"action":"init"}""");
        var (s2, b2) = await SendAsync(enabled, "POST", "/data/", """{"portfolio":{"exchange":"NSE"},"action":"init"}""");
        Assert.Equal(200, s1);
        Assert.Equal(200, s2);
        Assert.Equal(OracleJson.Canonical(b1), OracleJson.Canonical(b2));
        Assert.Equal(6, b1["Symbols"]!.AsArray().Count);

        var (sGet, bGet) = await SendAsync(enabled, "GET", "/data");
        Assert.Equal(404, sGet);
        Assert.Equal("Not Found", bGet["message"]!.GetValue<string>());

        var (sSub, bSub) = await SendAsync(enabled, "POST", "/data/unknown", "{}");
        Assert.Equal(404, sSub);
        Assert.Equal("Not Found", bSub["message"]!.GetValue<string>());

        var (sBadJson, bBadJson) = await SendAsync(enabled, "POST", "/data", "{bad json");
        Assert.Equal(500, sBadJson);
        Assert.Equal("Internal Server Error", bBadJson["message"]!.GetValue<string>());

        var disabled = BuildDataPipeline(new AppConfig { EnableDataApi = false });
        foreach (var (method, path, payload) in new (string, string, string?)[]
        {
            ("POST", "/data", """{"portfolio":{},"action":"init"}"""),
            ("POST", "/data/", """{"portfolio":{},"action":"init"}"""),
            ("GET", "/data", null),
            ("POST", "/data/sub", "{}"),
        })
        {
            var (status, body) = await SendAsync(disabled, method, path, payload);
            Assert.Equal(404, status);
            Assert.Equal("""{"error":"Data endpoint is disabled"}""", OracleJson.Canonical(body));
        }
    }

    [Theory]
    [InlineData("POST", "/data", true)]
    [InlineData("POST", "/data/", true)]
    [InlineData("GET", "/data", true)]
    [InlineData("POST", "/data/unknown", true)]
    [InlineData("POST", "/data", false)]
    public async Task Data_endpoints_require_valid_jwt(string method, string path, bool enableDataApi)
    {
        var config = new AppConfig
        {
            JwtSecret = "data-auth-secret",
            DbConnectionString = "mongodb://127.0.0.1:27017/test",
            EnableDataApi = enableDataApi,
        };
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton(new MongoContext(config));
        builder.Services.AddSingleton<MasterDataContext>();
        builder.Services.AddSingleton(_ => new MasterDataService(false, null, MinimalSeed(), NullLogger<MasterDataService>.Instance, TimeProvider.System));
        builder.Services.AddSingleton<TtlCache>();
        builder.Services.AddSingleton(sp => new NseClient(sp.GetRequiredService<TtlCache>(), (_, _, _) => Task.FromResult<BsonValue?>(null), NullLogger<NseClient>.Instance));
        builder.Services.AddSingleton<EquityQuotes>();
        builder.Services.AddSingleton<NseProvider>();
        builder.Services.AddSingleton(_ => new CboeProvider((_, _) => Task.FromResult<string?>(null), config, NullLogger<CboeProvider>.Instance, TimeProvider.System));
        builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));
        builder.Services.AddNodeJwt(config);

        var app = builder.Build();
        app.UseMiddleware<ErrorHandlingMiddleware>();
        app.UseMiddleware<AuthGateMiddleware>();
        app.UseDataDisabledGate(config);
        app.UseRouting();
        if (config.EnableDataApi)
        {
            app.MapDataEndpoints();
        }
        app.UseEndpoints(_ => { });
        app.Run(_ => throw new ApiException(StatusCodes.Status404NotFound, "Not Found"));
        var pipeline = ((IApplicationBuilder)app).Build();

        async Task<(int Status, string Body)> SendWithAuthAsync(string? authHeader)
        {
            var ctx = new DefaultHttpContext { RequestServices = app.Services };
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            if (authHeader is not null)
            {
                ctx.Request.Headers.Authorization = authHeader;
            }
            var ms = new MemoryStream();
            ctx.Response.Body = ms;
            await pipeline(ctx);
            ms.Position = 0;
            return (ctx.Response.StatusCode, Encoding.UTF8.GetString(ms.ToArray()));
        }

        var missing = await SendWithAuthAsync(null);
        Assert.Equal(401, missing.Status);
        Assert.Equal("{\"error\":\"Please authenticate.\"}", missing.Body);

        var invalid = await SendWithAuthAsync("Bearer not-a-valid-jwt");
        Assert.Equal(401, invalid.Status);
        Assert.Equal("{\"error\":\"Please authenticate.\"}", invalid.Body);

        var refresh = new TokenService(config).IssueRefreshToken(ObjectId.GenerateNewId());
        var refreshAttempt = await SendWithAuthAsync($"Bearer {refresh}");
        Assert.Equal(401, refreshAttempt.Status);
        Assert.Equal("{\"error\":\"Please authenticate.\"}", refreshAttempt.Body);
    }
}
