using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data.Json;
using PaperTrade.Api.Data.Schema;
using PaperTrade.Api.Endpoints;

namespace PaperTrade.Api.Tests;

public class AuthEndpointsTests
{
    private static readonly JsonObject AuthSpec = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "authroutes.json")))!.AsObject();
    private static readonly JsonArray AuthOracle = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "authroutes.oracle.json")))!.AsArray();

    private sealed class InMemoryUserStore(List<BsonDocument> initial, BsonDocument? simulate11000User) : IAuthUserStore
    {
        public List<BsonDocument> Store { get; } = initial;
        public HashSet<string> GeneratedIds { get; } = new(StringComparer.Ordinal);

        public Task<BsonDocument?> FindBySsoIdAsync(string ssoId, CancellationToken cancellationToken)
        {
            var match = Store.FirstOrDefault(u => u.TryGetValue("ssoId", out var v) && v.IsString && v.AsString == ssoId);
            return Task.FromResult(match?.DeepClone().AsBsonDocument);
        }

        public Task<BsonDocument?> FindByEmailAsync(string email, CancellationToken cancellationToken)
        {
            var match = Store.FirstOrDefault(u => u.TryGetValue("email", out var v) && v.IsString && v.AsString == email);
            return Task.FromResult(match?.DeepClone().AsBsonDocument);
        }

        public Task<BsonDocument?> FindByIdAsync(ObjectId id, CancellationToken cancellationToken)
        {
            var match = Store.FirstOrDefault(u => u["_id"].AsObjectId == id);
            return Task.FromResult(match?.DeepClone().AsBsonDocument);
        }

        public Task<BsonDocument> InsertAsync(BsonDocument input, CancellationToken cancellationToken)
        {
            if (simulate11000User is not null)
            {
                var ssoId = simulate11000User["ssoId"].AsString;
                if (!Store.Any(u => u.TryGetValue("ssoId", out var v) && v.IsString && v.AsString == ssoId))
                {
                    Store.Add(simulate11000User.DeepClone().AsBsonDocument);
                }
                throw new DuplicateUserKeyException();
            }
            var doc = WriteCaster.ForInsert(input, Schemas.User);
            doc["__v"] = 0;
            GeneratedIds.Add(doc["_id"].AsObjectId.ToString());
            Store.Add(doc.DeepClone().AsBsonDocument);
            return Task.FromResult(doc);
        }

        public Task<BsonDocument> SaveAsync(TrackedDocument doc, CancellationToken cancellationToken)
        {
            var delta = doc.BuildDelta();
            if (delta is not null)
            {
                var target = Store.FirstOrDefault(u => u["_id"].Equals(delta.Where["_id"]));
                if (target is not null && delta.Update.TryGetValue("$set", out var setVal) && setVal is BsonDocument setDoc)
                {
                    foreach (var el in setDoc)
                    {
                        target[el.Name] = el.Value;
                    }
                }
                doc.ApplyVersion(delta);
            }
            return Task.FromResult(doc.Doc);
        }
    }

    private sealed class StubMsalService(AppConfig config, JsonObject testCase, JsonArray recordedCalls) : IMsalAuthService
    {
        private string B2cAuthority(string? policy) =>
            $"https://{config.B2cTenantName}.b2clogin.com/{config.B2cTenantName}.onmicrosoft.com/{(!string.IsNullOrEmpty(policy) ? policy : config.B2cSigninPolicyName)}";

        private string CiamAuthority =>
            $"https://{config.CiamTenantName}.ciamlogin.com/{config.CiamTenantName}.onmicrosoft.com/v2.0";

        public Task<string> GetB2cAuthUrlAsync(string? policyName, CancellationToken cancellationToken)
        {
            recordedCalls.Add(new JsonObject
            {
                ["provider"] = "b2c",
                ["op"] = "getAuthCodeUrl",
                ["params"] = new JsonObject
                {
                    ["scopes"] = new JsonArray("openid", "profile", "email"),
                    ["redirectUri"] = config.B2cRedirectUri,
                    ["authority"] = B2cAuthority(policyName),
                },
            });
            if (testCase["msalError"] is JsonValue err)
            {
                throw new InvalidOperationException(err.GetValue<string>());
            }
            return Task.FromResult(testCase["msalAuthUrl"]!.GetValue<string>());
        }

        public Task<string> GetCiamAuthUrlAsync(CancellationToken cancellationToken)
        {
            recordedCalls.Add(new JsonObject
            {
                ["provider"] = "ciam",
                ["op"] = "getAuthCodeUrl",
                ["params"] = new JsonObject
                {
                    ["scopes"] = new JsonArray("openid", "profile", "email", "https://graph.microsoft.com/User.ReadWrite"),
                    ["redirectUri"] = config.CiamRedirectUri,
                    ["authority"] = CiamAuthority,
                },
            });
            if (testCase["msalError"] is JsonValue err)
            {
                throw new InvalidOperationException(err.GetValue<string>());
            }
            return Task.FromResult(testCase["msalAuthUrl"]!.GetValue<string>());
        }

        public Task<OAuthCodeResult?> RedeemB2cCodeAsync(string? code, string? policyName, CancellationToken cancellationToken)
        {
            var p = new JsonObject
            {
                ["scopes"] = new JsonArray("openid", "profile", "email"),
                ["redirectUri"] = config.B2cRedirectUri,
                ["authority"] = B2cAuthority(policyName),
            };
            if (code is not null)
            {
                p.Insert(0, "code", code);
            }
            recordedCalls.Add(new JsonObject { ["provider"] = "b2c", ["op"] = "acquireTokenByCode", ["params"] = p });
            return Task.FromResult(BuildTokenResult());
        }

        public Task<OAuthCodeResult?> RedeemCiamCodeAsync(string? code, CancellationToken cancellationToken)
        {
            var p = new JsonObject
            {
                ["scopes"] = new JsonArray("openid", "profile", "email", "https://graph.microsoft.com/User.ReadWrite"),
                ["redirectUri"] = config.CiamRedirectUri,
                ["authority"] = CiamAuthority,
            };
            if (code is not null)
            {
                p.Insert(0, "code", code);
            }
            recordedCalls.Add(new JsonObject { ["provider"] = "ciam", ["op"] = "acquireTokenByCode", ["params"] = p });
            return Task.FromResult(BuildTokenResult());
        }

        private OAuthCodeResult? BuildTokenResult()
        {
            if (testCase["msalError"] is JsonValue err)
            {
                throw new InvalidOperationException(err.GetValue<string>());
            }
            if (testCase["msalTokenResult"] is not JsonObject tr)
            {
                return null;
            }
            var homeAccountId = tr["account"] is JsonObject acc ? acc["homeAccountId"]?.GetValue<string>() : null;
            var accessToken = tr["accessToken"]?.GetValue<string>() ?? "";
            JsonElement? claims = null;
            if (tr["idTokenClaims"] is JsonNode claimsNode)
            {
                using var doc = JsonDocument.Parse(claimsNode.ToJsonString());
                claims = doc.RootElement.Clone();
            }
            return new OAuthCodeResult(homeAccountId, accessToken, claims);
        }
    }

    private sealed class MockMsalHttpFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IMsalHttpClientFactory
    {
        private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> fn) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(fn(request));
        }

        public HttpClient GetHttpClient() => new(new Handler(responder));
    }

    private static AppConfig BuildConfig(JsonObject? overrides)
    {
        var b = AuthSpec["baseConfig"]!.AsObject();
        string? Str(string key) =>
            overrides is not null && overrides.ContainsKey(key)
                ? overrides[key]?.GetValue<string>()
                : b[key]?.GetValue<string>();

        return new AppConfig
        {
            NodeEnv = "production",
            JwtSecret = AuthSpec["jwtSecret"]!.GetValue<string>(),
            AuthProvider = (Str("authProvider") ?? "b2c").ToLowerInvariant(),
            ClientUri = Str("clientUri"),
            B2cTenantName = Str("b2cTenantName"),
            B2cClientId = Str("b2cClientId"),
            B2cClientSecret = Str("b2cClientSecret"),
            B2cSigninPolicyName = Str("b2cSigninPolicyName"),
            B2cPasswordResetPolicyName = Str("b2cPasswordResetPolicyName"),
            B2cRedirectUri = Str("b2cRedirectUri"),
            CiamTenantName = Str("ciamTenantName"),
            CiamClientId = Str("ciamClientId"),
            CiamClientSecret = Str("ciamClientSecret"),
            CiamRedirectUri = Str("ciamRedirectUri"),
        };
    }

    private static BsonDocument ParseUserDoc(JsonObject obj)
    {
        using var doc = JsonDocument.Parse(obj.ToJsonString());
        var bson = BsonJson.FromJsonObject(doc.RootElement);
        bson["_id"] = ObjectId.Parse(obj["_id"]!.GetValue<string>());
        return bson;
    }

    private static JsonObject SummarizeJwt(string token)
    {
        var parts = token.Split('.');
        var payload = JsonNode.Parse(Base64UrlEncoder.Decode(parts[1]))!.AsObject();
        var iat = payload["iat"]!.GetValue<long>();
        var exp = payload["exp"]!.GetValue<long>();
        payload.Remove("iat");
        payload.Remove("exp");
        return new JsonObject
        {
            ["claims"] = payload,
            ["lifetime"] = exp - iat,
        };
    }

    private static JsonNode? NormalizeRedirect(string? location, HashSet<string> generatedIds)
    {
        if (string.IsNullOrEmpty(location))
        {
            return null;
        }
        var idx = location.IndexOf("?token=", StringComparison.Ordinal);
        if (idx < 0)
        {
            return new JsonObject { ["raw"] = location, ["tokens"] = null };
        }
        var prefix = location[..idx];
        var parsed = QueryHelpers.ParseQuery(location[idx..]);
        var keys = new JsonArray();
        foreach (var pair in location[(idx + 1)..].Split('&'))
        {
            keys.Add(pair.Split('=')[0]);
        }
        var access = SummarizeJwt(parsed["token"].ToString());
        var refresh = SummarizeJwt(parsed["refreshToken"].ToString());
        if (access["claims"]!["_id"]?.GetValue<string>() is { } aid && generatedIds.Contains(aid))
        {
            access["claims"]!["_id"] = "<new-uid>";
        }
        if (refresh["claims"]!["_id"]?.GetValue<string>() is { } rid && generatedIds.Contains(rid))
        {
            refresh["claims"]!["_id"] = "<new-uid>";
        }
        return new JsonObject
        {
            ["prefix"] = prefix,
            ["keys"] = keys,
            ["tokens"] = new JsonObject { ["access"] = access, ["refresh"] = refresh },
        };
    }

    private static string MintHs256(JsonObject payload, string secret, int expiresInSeconds)
    {
        var header = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var claims = payload.DeepClone().AsObject();
        claims["iat"] = now;
        claims["exp"] = now + expiresInSeconds;
        var input = $"{Base64UrlEncoder.Encode(header)}.{Base64UrlEncoder.Encode(claims.ToJsonString())}";
        var sig = System.Security.Cryptography.HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(input));
        return $"{input}.{Base64UrlEncoder.Encode(sig)}";
    }

    public static IEnumerable<object[]> AuthRouteCases()
    {
        var inputs = AuthSpec["cases"]!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), AuthOracle[i]!.ToJsonString()];
        }
    }

    [Theory]
    [MemberData(nameof(AuthRouteCases))]
    public async Task Auth_routes_match_node_oracle(string name, string caseJson, string oracleJson)
    {
        var testCase = JsonNode.Parse(caseJson)!.AsObject();
        var oracle = JsonNode.Parse(oracleJson)!.AsObject();
        var config = BuildConfig(testCase["configOverride"] as JsonObject);

        var initialUsers = (testCase["initialUsers"] as JsonArray)?.Select(u => ParseUserDoc(u!.AsObject())).ToList() ?? [];
        var sim11000 = testCase["simulate11000User"] is JsonObject s ? ParseUserDoc(s) : null;
        var userStore = new InMemoryUserStore(initialUsers, sim11000);
        var msalCalls = new JsonArray();
        var graphCalls = new JsonArray();

        var graphClient = new GraphProfileClient(async (req, _) =>
        {
            var auth = req.Headers.Authorization?.ToString();
            if (req.Method == HttpMethod.Get)
            {
                var uri = req.RequestUri!;
                var selectParam = QueryHelpers.ParseQuery(uri.Query).TryGetValue("$select", out var sv) ? sv.ToString() : null;
                graphCalls.Add(new JsonObject
                {
                    ["method"] = "GET",
                    ["url"] = $"{uri.Scheme}://{uri.Host}{uri.AbsolutePath}",
                    ["params"] = selectParam is null ? null : new JsonObject { ["$select"] = selectParam },
                    ["auth"] = auth,
                });
                if (testCase["graphError"] is JsonValue gErr)
                {
                    return (503, gErr.GetValue<string>());
                }
                return (200, (testCase["graphMe"] ?? new JsonObject()).ToJsonString());
            }

            var patchBody = await req.Content!.ReadAsStringAsync();
            graphCalls.Add(new JsonObject
            {
                ["method"] = req.Method.Method,
                ["url"] = req.RequestUri!.ToString(),
                ["body"] = JsonNode.Parse(patchBody),
                ["auth"] = auth,
            });
            return (204, "");
        });

        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton<TokenService>();
        builder.Services.AddSingleton<IMsalAuthService>(new StubMsalService(config, testCase, msalCalls));
        builder.Services.AddSingleton<IGraphProfileClient>(graphClient);
        builder.Services.AddSingleton<IAuthUserStore>(userStore);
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
        app.MapAuthEndpoints();
        app.UseEndpoints(_ => { });
        app.Run(_ => throw new ApiException(StatusCodes.Status404NotFound, "Not Found"));
        var pipeline = ((IApplicationBuilder)app).Build();

        var fullPath = testCase["path"]!.GetValue<string>();
        var qIdx = fullPath.IndexOf('?', StringComparison.Ordinal);
        var pathPart = qIdx < 0 ? fullPath : fullPath[..qIdx];
        var queryPart = qIdx < 0 ? "" : fullPath[qIdx..];

        var context = new DefaultHttpContext { RequestServices = app.Services };
        context.Request.Method = testCase["method"]!.GetValue<string>();
        context.Request.Path = pathPart;
        context.Request.QueryString = new QueryString(queryPart);

        if (context.Request.Method == "POST")
        {
            string rawJson;
            if (testCase["mintToken"] is JsonObject mint)
            {
                var token = MintHs256(mint["payload"]!.AsObject(), config.JwtSecret!, mint["expiresIn"]!.GetValue<int>());
                rawJson = new JsonObject { ["refreshToken"] = token }.ToJsonString();
            }
            else
            {
                rawJson = (testCase["body"] ?? new JsonObject()).ToJsonString();
            }
            var bytes = Encoding.UTF8.GetBytes(rawJson);
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
        }

        var outStream = new MemoryStream();
        context.Response.Body = outStream;
        await pipeline(context);

        Assert.True(oracle["status"]!.GetValue<int>() == context.Response.StatusCode, $"{name}: status expected {oracle["status"]}, got {context.Response.StatusCode}");

        var actualRedirect = NormalizeRedirect(context.Response.Headers.Location.FirstOrDefault(), userStore.GeneratedIds);
        Assert.True(
            OracleJson.Canonical(oracle["redirect"]) == OracleJson.Canonical(actualRedirect),
            $"{name}: redirect mismatch.\nExpected: {oracle["redirect"]?.ToJsonString() ?? "null"}\nActual:   {actualRedirect?.ToJsonString() ?? "null"}");

        outStream.Position = 0;
        var bodyText = Encoding.UTF8.GetString(outStream.ToArray());
        JsonNode? actualBody = string.IsNullOrEmpty(bodyText) ? null : JsonNode.Parse(bodyText);
        if (actualBody is JsonObject bodyObj && bodyObj["token"] is not null && bodyObj["refreshToken"] is not null)
        {
            actualBody = new JsonObject
            {
                ["token"] = SummarizeJwt(bodyObj["token"]!.GetValue<string>()),
                ["refreshToken"] = SummarizeJwt(bodyObj["refreshToken"]!.GetValue<string>()),
            };
        }
        if (oracle["status"]!.GetValue<int>() == 500 && oracle["body"] is JsonObject expErr && actualBody is JsonObject actErr &&
            expErr["message"]?.GetValue<string>().StartsWith("Refresh token error:", StringComparison.Ordinal) == true)
        {
            Assert.StartsWith("Refresh token error:", actErr["message"]!.GetValue<string>());
        }
        else
        {
            Assert.True(
                OracleJson.Canonical(oracle["body"]) == OracleJson.Canonical(actualBody),
                $"{name}: body mismatch.\nExpected: {oracle["body"]?.ToJsonString() ?? "null"}\nActual:   {actualBody?.ToJsonString() ?? "null"}");
        }

        Assert.True(
            OracleJson.Canonical(oracle["msalCalls"]) == OracleJson.Canonical(msalCalls),
            $"{name}: MSAL calls mismatch.\nExpected: {oracle["msalCalls"]!.ToJsonString()}\nActual:   {msalCalls.ToJsonString()}");

        Assert.True(
            OracleJson.Canonical(oracle["graphCalls"]) == OracleJson.Canonical(graphCalls),
            $"{name}: Graph calls mismatch.\nExpected: {oracle["graphCalls"]!.ToJsonString()}\nActual:   {graphCalls.ToJsonString()}");

        var usersAfter = new JsonArray();
        foreach (var u in userStore.Store)
        {
            var node = JsonNode.Parse(BsonJson.Serialize(u))!.AsObject();
            var idStr = u["_id"].AsObjectId.ToString();
            node["_id"] = userStore.GeneratedIds.Contains(idStr) ? "<new-uid>" : idStr;
            usersAfter.Add(node);
        }
        Assert.True(
            OracleJson.Canonical(oracle["usersAfter"]) == OracleJson.Canonical(usersAfter),
            $"{name}: stored users mismatch.\nExpected: {oracle["usersAfter"]!.ToJsonString()}\nActual:   {usersAfter.ToJsonString()}");
    }

    [Fact]
    public async Task Msal_auth_service_builds_b2c_and_ciam_authorize_urls_without_account_prompt()
    {
        var config = BuildConfig(null);
        var b2cDiscoveryHits = 0;
        var factory = new MockMsalHttpFactory(req =>
        {
            var url = req.RequestUri!.ToString();
            string json;
            if (url.Contains("b2clogin.com", StringComparison.Ordinal))
            {
                b2cDiscoveryHits++;
                json = """
                {
                  "authorization_endpoint": "https://contoso.b2clogin.com/contoso.onmicrosoft.com/B2C_1_susi/oauth2/v2.0/authorize",
                  "token_endpoint": "https://contoso.b2clogin.com/contoso.onmicrosoft.com/B2C_1_susi/oauth2/v2.0/token",
                  "issuer": "https://contoso.b2clogin.com/11111111-1111-1111-1111-111111111111/v2.0/"
                }
                """;
            }
            else
            {
                json = """
                {
                  "authorization_endpoint": "https://contosociam.ciamlogin.com/22222222-2222-2222-2222-222222222222/oauth2/v2.0/authorize",
                  "token_endpoint": "https://contosociam.ciamlogin.com/22222222-2222-2222-2222-222222222222/oauth2/v2.0/token",
                  "issuer": "https://contosociam.ciamlogin.com/22222222-2222-2222-2222-222222222222/v2.0"
                }
                """;
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
        });

        var service = new MsalAuthService(config, factory);

        var b2cUrl = new Uri(await service.GetB2cAuthUrlAsync(config.B2cSigninPolicyName, CancellationToken.None));
        Assert.Equal("contoso.b2clogin.com", b2cUrl.Host);
        var b2cQuery = QueryHelpers.ParseQuery(b2cUrl.Query);
        Assert.Equal(config.B2cClientId, b2cQuery["client_id"].ToString());
        Assert.Equal(config.B2cRedirectUri, b2cQuery["redirect_uri"].ToString());
        Assert.Equal("code", b2cQuery["response_type"].ToString());
        Assert.Contains("openid", b2cQuery["scope"].ToString());
        Assert.Contains("profile", b2cQuery["scope"].ToString());
        Assert.Contains("email", b2cQuery["scope"].ToString());
        Assert.False(b2cQuery.ContainsKey("prompt"));
        _ = await service.GetB2cAuthUrlAsync(config.B2cSigninPolicyName, CancellationToken.None);
        Assert.Equal(1, b2cDiscoveryHits);

        var ciamUrl = new Uri(await service.GetCiamAuthUrlAsync(CancellationToken.None));
        Assert.Equal("contosociam.ciamlogin.com", ciamUrl.Host);
        var ciamQuery = QueryHelpers.ParseQuery(ciamUrl.Query);
        Assert.Equal(config.CiamClientId, ciamQuery["client_id"].ToString());
        Assert.Equal(config.CiamRedirectUri, ciamQuery["redirect_uri"].ToString());
        Assert.Equal("code", ciamQuery["response_type"].ToString());
        Assert.Contains("https://graph.microsoft.com/User.ReadWrite", ciamQuery["scope"].ToString());
        Assert.False(ciamQuery.ContainsKey("prompt"));
    }

    [Fact]
    public async Task Auth_wrong_methods_and_malformed_refresh_json_match_express()
    {
        var config = BuildConfig(null);
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton<TokenService>();
        builder.Services.AddSingleton<IMsalAuthService>(new StubMsalService(config, new JsonObject(), []));
        builder.Services.AddSingleton<IGraphProfileClient>(new GraphProfileClient((_, _) => Task.FromResult((200, "{}"))));
        builder.Services.AddSingleton<IAuthUserStore>(new InMemoryUserStore([], null));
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
        app.MapAuthEndpoints();
        app.UseEndpoints(_ => { });
        app.Run(_ => throw new ApiException(StatusCodes.Status404NotFound, "Not Found"));
        var pipeline = ((IApplicationBuilder)app).Build();

        async Task<int> SendAsync(string method, string path, string? rawJson = null)
        {
            var ctx = new DefaultHttpContext { RequestServices = app.Services };
            ctx.Request.Method = method;
            ctx.Request.Path = path;
            if (rawJson is not null)
            {
                var bytes = Encoding.UTF8.GetBytes(rawJson);
                ctx.Request.ContentType = "application/json";
                ctx.Request.ContentLength = bytes.Length;
                ctx.Request.Body = new MemoryStream(bytes);
            }
            ctx.Response.Body = new MemoryStream();
            await pipeline(ctx);
            return ctx.Response.StatusCode;
        }

        Assert.Equal(404, await SendAsync("POST", "/auth/b2c/login", "{}"));
        Assert.Equal(404, await SendAsync("GET", "/auth/b2c/refresh"));
        Assert.Equal(404, await SendAsync("GET", "/auth/ciam/unknown"));
        Assert.Equal(500, await SendAsync("POST", "/auth/b2c/refresh", "{bad json"));
    }
}
