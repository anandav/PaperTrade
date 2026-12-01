using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Endpoints;
using PaperTrade.Api.Import;

namespace PaperTrade.Api.Tests;

public class ImportEndpointsTests
{
    private static readonly JsonObject ImportSpec = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "import.json")))!.AsObject();
    private static readonly JsonObject ImportOracle = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "import.oracle.json")))!.AsObject();

    private sealed class ListLoggerProvider(List<string> lines) : ILoggerProvider
    {
        private sealed class ListLogger(List<string> lines) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
                lines.Add($"{formatter(state, exception)} {exception}");
        }

        public ILogger CreateLogger(string categoryName) => new ListLogger(lines);
        public void Dispose() { }
    }

    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset now = start;

        public override DateTimeOffset GetUtcNow() => now;

        public void Advance(TimeSpan delta) => now = now.Add(delta);
    }

    private sealed class StubTokenProvider(string token = "cog-token-123") : ICognitiveTokenProvider
    {
        public Task<string> GetTokenAsync(CancellationToken ct = default) => Task.FromResult(token);
    }

    private sealed class StubHttpClientFactory(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : IHttpClientFactory
    {
        private sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> fn) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                fn(request, cancellationToken);
        }

        public HttpClient CreateClient(string name) => new(new DelegateHandler(handler));
    }

    private sealed class StubDocIntelClient(string responseText, JsonArray recordedCalls) : IDocIntelClient
    {
        public Task<string> AnalyzeLayoutAsync(byte[] bytes, CancellationToken ct = default)
        {
            recordedCalls.Add(new JsonObject
            {
                ["length"] = bytes.Length,
                ["sha256"] = Convert.ToHexStringLower(SHA256.HashData(bytes)),
            });
            return Task.FromResult(responseText);
        }
    }

    private sealed class StubAiClient(JsonElement responseElement, JsonArray recordedCalls) : IAiClient
    {
        public Task<JsonElement> ExtractAsync(AiExtractRequest request, CancellationToken ct = default)
        {
            recordedCalls.Add(new JsonObject
            {
                ["schema"] = JsonNode.Parse(request.Schema.GetRawText()),
                ["schemaName"] = request.SchemaName,
                ["instructions"] = request.Instructions,
                ["text"] = request.Text,
            });
            return Task.FromResult(responseElement.Clone());
        }
    }

    private static AppConfig BuildConfig(JsonObject? cfg)
    {
        if (cfg is null)
        {
            return new AppConfig();
        }
        bool Bool(string key) => cfg[key] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
        string? Str(string key) => cfg[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        int IntOr(string key, int fallback) =>
            cfg[key] is JsonValue v && v.TryGetValue<int>(out var i) ? i : fallback;

        return new AppConfig
        {
            EnableDocImport = Bool("enableDocImport"),
            EnableDocIntel = Bool("enableDocIntel"),
            EnableDemo = Bool("enableDemo"),
            AzureOpenAIEndpoint = Str("azureOpenAIEndpoint"),
            AzureDocIntelEndpoint = Str("azureDocIntelEndpoint"),
            AzureOpenAIDeployment = Str("azureOpenAIDeployment") ?? "gpt-5.4-mini",
            DocImportMaxMb = IntOr("docImportMaxMb", 5),
            SplitPlanMaxItems = IntOr("splitPlanMaxItems", 32),
        };
    }

    private static byte[] ResolveBytes(JsonObject spec)
    {
        if (spec["base64"] is JsonValue b64)
        {
            return Convert.FromBase64String(b64.GetValue<string>());
        }
        if (spec["repeatText"] is JsonValue rep)
        {
            var unit = rep.GetValue<string>();
            var count = spec["repeatCount"]?.GetValue<int>() ?? 1;
            var sb = new StringBuilder(unit.Length * count);
            for (var i = 0; i < count; i++)
            {
                sb.Append(unit);
            }
            return Encoding.UTF8.GetBytes(sb.ToString());
        }
        return Encoding.UTF8.GetBytes(spec["text"]?.GetValue<string>() ?? "");
    }

    private static string ResolveDocIntelResult(JsonObject testCase)
    {
        if (testCase["docIntelRepeat"] is JsonObject rep)
        {
            var unit = rep["text"]!.GetValue<string>();
            var count = rep["count"]!.GetValue<int>();
            var sb = new StringBuilder(unit.Length * count);
            for (var i = 0; i < count; i++)
            {
                sb.Append(unit);
            }
            return sb.ToString();
        }
        return testCase["docIntelResult"]?.GetValue<string>() ?? "";
    }

    private static (string Boundary, byte[] Body) BuildMultipart(JsonObject multipart)
    {
        const string boundary = "----oracleBoundary7";
        using var ms = new MemoryStream();
        if (multipart["fields"] is JsonArray fields)
        {
            foreach (var item in fields)
            {
                var f = item!.AsObject();
                var header = $"--{boundary}\r\nContent-Disposition: form-data; name=\"{f["name"]!.GetValue<string>()}\"\r\n\r\n{f["value"]!.GetValue<string>()}\r\n";
                ms.Write(Encoding.UTF8.GetBytes(header));
            }
        }
        if (multipart["files"] is JsonArray files)
        {
            foreach (var item in files)
            {
                var file = item!.AsObject();
                var fieldName = file["fieldName"]!.GetValue<string>();
                var filename = file["filename"]!.GetValue<string>();
                var contentType = file["contentType"]?.GetValue<string>() ?? "application/octet-stream";
                var header = $"--{boundary}\r\nContent-Disposition: form-data; name=\"{fieldName}\"; filename=\"{filename}\"\r\nContent-Type: {contentType}\r\n\r\n";
                ms.Write(Encoding.UTF8.GetBytes(header));
                ms.Write(ResolveBytes(file));
                ms.Write("\r\n"u8);
            }
        }
        ms.Write(Encoding.UTF8.GetBytes($"--{boundary}--\r\n"));
        return (boundary, ms.ToArray());
    }

    public static IEnumerable<object[]> CapabilitiesCases()
    {
        var inputs = ImportSpec["capabilitiesCases"]!.AsArray();
        var oracle = ImportOracle["capabilitiesCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    public static IEnumerable<object[]> ReadDocumentCases()
    {
        var inputs = ImportSpec["readDocumentCases"]!.AsArray();
        var oracle = ImportOracle["readDocumentCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    public static IEnumerable<object[]> RouterCases()
    {
        var inputs = ImportSpec["routerCases"]!.AsArray();
        var oracle = ImportOracle["routerCases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    [Theory]
    [MemberData(nameof(CapabilitiesCases))]
    public void Capabilities_match_node_oracle(string name, string caseJson, string oracleJson)
    {
        var testCase = JsonNode.Parse(caseJson)!.AsObject();
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();
        var config = BuildConfig(testCase["config"] as JsonObject);

        var actual = ImportCapabilitiesService.GetImportCapabilities(config);
        var actualNode = JsonSerializer.SerializeToNode(actual, JsonDefaults.Options);
        Assert.True(
            OracleJson.Canonical(oracle["result"]) == OracleJson.Canonical(actualNode),
            $"{name}: expected {oracle["result"]!.ToJsonString()}, got {actualNode!.ToJsonString()}");
    }

    [Theory]
    [MemberData(nameof(ReadDocumentCases))]
    public async Task ReadDocument_matches_node_oracle(string name, string caseJson, string oracleJson)
    {
        var testCase = JsonNode.Parse(caseJson)!.AsObject();
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();
        var config = BuildConfig(testCase["config"] as JsonObject);
        var docIntelCalls = new JsonArray();
        var reader = new DocReader(config, new StubDocIntelClient(ResolveDocIntelResult(testCase), docIntelCalls));

        UploadedDocument? file = testCase["file"] is JsonObject f
            ? new UploadedDocument(f["originalname"]?.GetValue<string>(), ResolveBytes(f))
            : null;

        int status;
        string? error = null;
        JsonNode? resultNode = null;
        try
        {
            var result = await reader.ReadDocumentAsync(file);
            status = 200;
            resultNode = new JsonObject
            {
                ["type"] = result.Type,
                ["text"] = result.Text,
                ["warnings"] = new JsonArray(result.Warnings.Select(w => (JsonNode)JsonValue.Create(w)!).ToArray()),
            };
        }
        catch (ApiException ex)
        {
            status = ex.StatusCode;
            error = ex.Message;
        }

        Assert.True(oracle["status"]!.GetValue<int>() == status, $"{name}: status expected {oracle["status"]}, got {status}");
        Assert.Equal(oracle["error"]?.GetValue<string>(), error);
        Assert.True(
            OracleJson.Canonical(oracle["result"]) == OracleJson.Canonical(resultNode),
            $"{name}: result mismatch");
        Assert.True(
            OracleJson.Canonical(oracle["docIntelCalls"]) == OracleJson.Canonical(docIntelCalls),
            $"{name}: docIntelCalls mismatch");
    }

    [Theory]
    [MemberData(nameof(RouterCases))]
    public async Task Import_router_and_builders_match_node_oracle(string name, string caseJson, string oracleJson)
    {
        var testCase = JsonNode.Parse(caseJson)!.AsObject();
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();
        var config = BuildConfig(testCase["config"] as JsonObject);

        var docIntelCalls = new JsonArray();
        var aiCalls = new JsonArray();
        using var aiDoc = JsonDocument.Parse((testCase["aiResult"] ?? new JsonObject()).ToJsonString());

        var logLines = new List<string>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new ListLoggerProvider(logLines));
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton<IDocIntelClient>(new StubDocIntelClient(ResolveDocIntelResult(testCase), docIntelCalls));
        builder.Services.AddSingleton<IDocReader, DocReader>();
        builder.Services.AddSingleton<IAiClient>(new StubAiClient(aiDoc.RootElement, aiCalls));
        builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));

        var app = builder.Build();
        app.UseMiddleware<ErrorHandlingMiddleware>();
        app.UseRouting();
        app.Use((ctx, next) =>
        {
            if (ctx.GetEndpoint()?.DisplayName == "405 HTTP Method Not Supported")
            {
                ctx.SetEndpoint(null);
            }
            return next(ctx);
        });
        app.MapImportEndpoints();
        app.UseEndpoints(_ => { });
        app.Run(_ => throw new ApiException(StatusCodes.Status404NotFound, "Not Found"));
        var pipeline = ((IApplicationBuilder)app).Build();

        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = testCase["method"]!.GetValue<string>();
        context.Request.Path = testCase["path"]!.GetValue<string>();

        if (testCase["multipart"] is JsonObject multipart)
        {
            var (boundary, body) = BuildMultipart(multipart);
            context.Request.ContentType = $"multipart/form-data; boundary={boundary}";
            context.Request.ContentLength = body.Length;
            context.Request.Body = new MemoryStream(body);
        }
        else if (context.Request.Method == "POST")
        {
            var body = "{}"u8.ToArray();
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = body.Length;
            context.Request.Body = new MemoryStream(body);
        }

        var outStream = new MemoryStream();
        context.Response.Body = outStream;
        await pipeline(context);

        Assert.True(
            oracle["status"]!.GetValue<int>() == context.Response.StatusCode,
            $"{name}: status expected {oracle["status"]}, got {context.Response.StatusCode} logs={string.Join(" | ", logLines)}");

        outStream.Position = 0;
        var bodyText = Encoding.UTF8.GetString(outStream.ToArray());
        var actualBody = string.IsNullOrEmpty(bodyText) ? null : JsonNode.Parse(bodyText);

        Assert.True(
            OracleJson.Canonical(oracle["body"]) == OracleJson.Canonical(actualBody),
            $"{name}: body mismatch.\nExpected: {oracle["body"]?.ToJsonString() ?? "null"}\nActual:   {actualBody?.ToJsonString() ?? "null"}");
        Assert.True(
            OracleJson.Canonical(oracle["docIntelCalls"]) == OracleJson.Canonical(docIntelCalls),
            $"{name}: docIntelCalls mismatch");
        Assert.True(
            OracleJson.Canonical(oracle["aiCalls"]) == OracleJson.Canonical(aiCalls),
            $"{name}: aiCalls mismatch");
    }

    [Theory]
    [InlineData("GET", "/import/capabilities")]
    [InlineData("POST", "/import/splitplan")]
    [InlineData("POST", "/import/papertrade")]
    public async Task Import_endpoints_require_valid_jwt(string method, string path)
    {
        var config = new AppConfig
        {
            JwtSecret = "phase7-auth-secret",
            DbConnectionString = "mongodb://127.0.0.1:27017/test",
            EnableDocImport = true,
            AzureOpenAIEndpoint = "https://oai.test/openai/v1",
        };
        var mongo = new MongoContext(config);

        var logLines = new List<string>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddProvider(new ListLoggerProvider(logLines));
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton(mongo);
        builder.Services.AddSingleton<IDocIntelClient>(new StubDocIntelClient("", []));
        builder.Services.AddSingleton<IDocReader, DocReader>();
        builder.Services.AddSingleton<IAiClient>(new StubAiClient(JsonDocument.Parse("{}").RootElement, []));
        builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));
        builder.Services.AddNodeJwt(config);

        var app = builder.Build();
        app.UseMiddleware<ErrorHandlingMiddleware>();
        app.UseMiddleware<AuthGateMiddleware>();
        app.UseRouting();
        app.MapImportEndpoints();
        app.UseEndpoints(_ => { });
        var pipeline = ((IApplicationBuilder)app).Build();

        async Task<(int Status, string Body)> SendAsync(string? authHeader)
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

        var unauthenticated = await SendAsync(null);
        Assert.Equal(401, unauthenticated.Status);
        Assert.Equal("{\"error\":\"Please authenticate.\"}", unauthenticated.Body);

        var invalidJwt = await SendAsync("Bearer not-a-valid-jwt");
        Assert.Equal(401, invalidJwt.Status);

        var refreshJwt = MintRefreshJwt(config.JwtSecret);
        var refreshAttempt = await SendAsync($"Bearer {refreshJwt}");
        Assert.Equal(401, refreshAttempt.Status);
    }

    private static string MintRefreshJwt(string secret)
    {
        var header = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var payload = $"{{\"_id\":\"64b000000000000000000001\",\"type\":\"refresh\",\"iat\":{now},\"exp\":{now + 3600}}}";
        var input = $"{Base64UrlEncoder.Encode(header)}.{Base64UrlEncoder.Encode(payload)}";
        var sig = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(input));
        return $"{input}.{Base64UrlEncoder.Encode(sig)}";
    }

    [Fact]
    public void ImportBuilders_edge_cases_match_node_semantics()
    {
        Assert.Equal(100.01, ImportBuilders.Round2(100.005));
        Assert.Equal(1, ImportBuilders.Round2(1.005));
        Assert.Equal(2.68, ImportBuilders.Round2(2.675));
        Assert.Equal(1, ImportBuilders.StrikeStep("UNKNOWN", "Other"));

        var nullHoldings = ImportBuilders.BuildHoldings(null, new AppConfig());
        Assert.Empty(nullHoldings.Items);
        Assert.Empty(nullHoldings.Skipped);

        var nullStrategies = ImportBuilders.BuildStrategies(null);
        Assert.Empty(nullStrategies.Strategies);
        Assert.Empty(nullStrategies.Skipped);
        Assert.Empty(nullStrategies.Warnings);

        Assert.Empty(ImportBuilders.CleanNotes(null));
    }

    [Fact]
    public async Task DocIntelClient_polls_clamps_retry_after_and_returns_markdown()
    {
        var config = new AppConfig { AzureDocIntelEndpoint = "https://di.test/" };
        var delays = new List<TimeSpan>();
        var requests = new List<(HttpMethod Method, string Url, string? Auth, string? Body)>();
        var pollCount = 0;

        var factory = new StubHttpClientFactory(async (req, ct) =>
        {
            var body = req.Content is null ? null : await req.Content.ReadAsStringAsync(ct);
            requests.Add((req.Method, req.RequestUri!.ToString(), req.Headers.Authorization?.ToString(), body));

            if (req.Method == HttpMethod.Post)
            {
                var res = new HttpResponseMessage(HttpStatusCode.Accepted);
                res.Headers.Add("Operation-Location", "https://di.test/ops/op-1");
                res.Headers.Add("Retry-After", "2");
                return res;
            }

            pollCount++;
            if (pollCount == 1)
            {
                var running = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"status":"running"}""", Encoding.UTF8, "application/json"),
                };
                running.Headers.Add("Retry-After", "12");
                return running;
            }

            if (pollCount == 2)
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"status":"running"}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"status":"succeeded","analyzeResult":{"content":"# Holdings\nINFY 10","pages":[{},{}]}}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });

        var client = new DocIntelClient(
            factory,
            new StubTokenProvider("di-tok"),
            config,
            NullLogger<DocIntelClient>.Instance,
            (span, _) =>
            {
                delays.Add(span);
                return Task.CompletedTask;
            },
            new FakeTimeProvider(DateTimeOffset.UnixEpoch));

        var bytes = "sample-pdf"u8.ToArray();
        var content = await client.AnalyzeLayoutAsync(bytes);

        Assert.Equal("# Holdings\nINFY 10", content);
        Assert.Equal(
            [TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(1)],
            delays);
        Assert.Equal(4, requests.Count);
        Assert.Equal(HttpMethod.Post, requests[0].Method);
        Assert.Equal(
            "https://di.test/documentintelligence/documentModels/prebuilt-layout:analyze?api-version=2024-11-30&outputContentFormat=markdown",
            requests[0].Url);
        Assert.Equal("Bearer di-tok", requests[0].Auth);
        var sentPayload = JsonNode.Parse(requests[0].Body!)!.AsObject();
        Assert.Equal(Convert.ToBase64String(bytes), sentPayload["base64Source"]!.GetValue<string>());
        Assert.All(requests.Skip(1), r =>
        {
            Assert.Equal(HttpMethod.Get, r.Method);
            Assert.Equal("https://di.test/ops/op-1", r.Url);
            Assert.Equal("Bearer di-tok", r.Auth);
        });
    }

    [Fact]
    public async Task DocIntelClient_returns_empty_string_when_content_missing()
    {
        var config = new AppConfig { AzureDocIntelEndpoint = "https://di.test" };
        var factory = new StubHttpClientFactory((req, _) =>
        {
            if (req.Method == HttpMethod.Post)
            {
                var res = new HttpResponseMessage(HttpStatusCode.Accepted);
                res.Headers.Add("Operation-Location", "https://di.test/ops/op-empty");
                return Task.FromResult(res);
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status":"succeeded","analyzeResult":{}}""", Encoding.UTF8, "application/json"),
            });
        });

        var client = new DocIntelClient(
            factory,
            new StubTokenProvider(),
            config,
            NullLogger<DocIntelClient>.Instance,
            (_, _) => Task.CompletedTask,
            new FakeTimeProvider(DateTimeOffset.UnixEpoch));

        Assert.Equal("", await client.AnalyzeLayoutAsync([1, 2, 3]));
    }

    [Theory]
    [InlineData("non_202")]
    [InlineData("missing_operation_location")]
    [InlineData("poll_http_error")]
    [InlineData("poll_failed_status")]
    [InlineData("timeout")]
    public async Task DocIntelClient_maps_failures_to_502(string scenario)
    {
        var config = new AppConfig { AzureDocIntelEndpoint = "https://di.test" };
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);

        var factory = new StubHttpClientFactory((req, _) =>
        {
            if (req.Method == HttpMethod.Post)
            {
                if (scenario == "non_202")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadRequest)
                    {
                        Content = new StringContent("bad request"),
                    });
                }
                var accepted = new HttpResponseMessage(HttpStatusCode.Accepted);
                if (scenario != "missing_operation_location")
                {
                    accepted.Headers.Add("Operation-Location", "https://di.test/ops/1");
                }
                return Task.FromResult(accepted);
            }

            if (scenario == "poll_http_error")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
            }
            if (scenario == "poll_failed_status")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"status":"failed","error":{"code":"Invalid"}}""", Encoding.UTF8, "application/json"),
                });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"status":"running"}""", Encoding.UTF8, "application/json"),
            });
        });

        var client = new DocIntelClient(
            factory,
            new StubTokenProvider(),
            config,
            NullLogger<DocIntelClient>.Instance,
            (_, _) =>
            {
                if (scenario == "timeout")
                {
                    time.Advance(TimeSpan.FromSeconds(35));
                }
                return Task.CompletedTask;
            },
            time);

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.AnalyzeLayoutAsync([1, 2, 3]));
        Assert.Equal(502, ex.StatusCode);
        Assert.Equal("Could not read the document. Try again or upload a CSV.", ex.Message);
    }

    [Fact]
    public async Task AiClient_sends_expected_payload_and_extracts_top_level_and_nested_output_text()
    {
        var config = new AppConfig
        {
            AzureOpenAIEndpoint = "https://oai.test/openai/v1/",
            AzureOpenAIDeployment = "gpt-5.4-mini",
        };
        var capturedBodies = new List<JsonObject>();
        var call = 0;

        var factory = new StubHttpClientFactory(async (req, ct) =>
        {
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("https://oai.test/openai/v1/responses", req.RequestUri!.ToString());
            Assert.Equal("Bearer oai-tok", req.Headers.Authorization?.ToString());

            var sent = JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!.AsObject();
            capturedBodies.Add(sent);

            call++;
            var responseJson = call == 1
                ? """{"status":"completed","output_text":"{\"holdings\":[],\"notes\":[\"top\"]}","usage":{"total_tokens":10}}"""
                : """{"status":"completed","output":[{"type":"reasoning","content":[]},{"type":"message","content":[{"type":"output_text","text":"{\"holdings\":[],"},{"type":"output_text","text":"\"notes\":[\"nested\"]}"}]}]}""";

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseJson, Encoding.UTF8, "application/json"),
            };
        });

        var client = new AiClient(factory, new StubTokenProvider("oai-tok"), config, NullLogger<AiClient>.Instance);
        var request = new AiExtractRequest(
            ImportSchemas.HoldingsSchema,
            "holdings",
            ImportSchemas.HoldingsInstructions,
            "Symbol,Qty\nINFY,10");

        var res1 = await client.ExtractAsync(request);
        var res2 = await client.ExtractAsync(request);

        Assert.Equal("top", res1.GetProperty("notes")[0].GetString());
        Assert.Equal("nested", res2.GetProperty("notes")[0].GetString());

        var payload = capturedBodies[0];
        Assert.Equal("gpt-5.4-mini", payload["model"]!.GetValue<string>());
        Assert.Equal(ImportSchemas.HoldingsInstructions, payload["instructions"]!.GetValue<string>());
        Assert.Equal("user", payload["input"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("input_text", payload["input"]![0]!["content"]![0]!["type"]!.GetValue<string>());
        Assert.Equal("<document>\nSymbol,Qty\nINFY,10\n</document>", payload["input"]![0]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal("low", payload["reasoning"]!["effort"]!.GetValue<string>());
        Assert.Equal("json_schema", payload["text"]!["format"]!["type"]!.GetValue<string>());
        Assert.Equal("holdings", payload["text"]!["format"]!["name"]!.GetValue<string>());
        Assert.True(payload["text"]!["format"]!["strict"]!.GetValue<bool>());
        Assert.Equal(
            OracleJson.Canonical(JsonNode.Parse(ImportSchemas.HoldingsSchema.GetRawText())),
            OracleJson.Canonical(payload["text"]!["format"]!["schema"]));
    }

    [Theory]
    [InlineData(400, """{"error":{"code":"content_filter","message":"blocked"}}""", 400, "The document was blocked by the content safety check. Remove any text that is not holdings or positions data and try again.")]
    [InlineData(400, """{"error":{"code":"other","message":"Triggered Content Management Policy"}}""", 400, "The document was blocked by the content safety check. Remove any text that is not holdings or positions data and try again.")]
    [InlineData(400, """{"error":{"code":"bad_request","message":"invalid model"}}""", 502, "Could not extract data from the document. Try again later.")]
    [InlineData(500, """{"error":{"message":"server error"}}""", 502, "Could not extract data from the document. Try again later.")]
    [InlineData(200, """{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},"output_text":"{}"}""", 502, "The document was too large or unclear to read. Try a smaller file.")]
    [InlineData(200, """{"status":"completed","output_text":""}""", 502, "The document was too large or unclear to read. Try a smaller file.")]
    [InlineData(200, """{"status":"completed","output_text":"{not valid json"}""", 502, "Could not extract data from the document. Try again later.")]
    [InlineData(200, """not-json-at-all""", 502, "Could not extract data from the document. Try again later.")]
    public async Task AiClient_maps_http_and_payload_errors_like_node(
        int httpStatus,
        string responseBody,
        int expectedStatus,
        string expectedMessage)
    {
        var config = new AppConfig
        {
            AzureOpenAIEndpoint = "https://oai.test/openai/v1",
            AzureOpenAIDeployment = "gpt-5.4-mini",
        };
        var factory = new StubHttpClientFactory((_, _) =>
            Task.FromResult(new HttpResponseMessage((HttpStatusCode)httpStatus)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            }));

        var client = new AiClient(factory, new StubTokenProvider(), config, NullLogger<AiClient>.Instance);
        var ex = await Assert.ThrowsAsync<ApiException>(() => client.ExtractAsync(
            new AiExtractRequest(ImportSchemas.HoldingsSchema, "holdings", "inst", "text")));

        Assert.Equal(expectedStatus, ex.StatusCode);
        Assert.Equal(expectedMessage, ex.Message);
    }

    [Fact]
    public async Task AiClient_maps_network_exception_to_502()
    {
        var config = new AppConfig
        {
            AzureOpenAIEndpoint = "https://oai.test/openai/v1",
            AzureOpenAIDeployment = "gpt-5.4-mini",
        };
        var factory = new StubHttpClientFactory((_, _) => throw new HttpRequestException("connection reset"));
        var client = new AiClient(factory, new StubTokenProvider(), config, NullLogger<AiClient>.Instance);

        var ex = await Assert.ThrowsAsync<ApiException>(() => client.ExtractAsync(
            new AiExtractRequest(ImportSchemas.HoldingsSchema, "holdings", "inst", "text")));

        Assert.Equal(502, ex.StatusCode);
        Assert.Equal("Could not extract data from the document. Try again later.", ex.Message);
    }
}
