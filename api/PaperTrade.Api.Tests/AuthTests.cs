using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Endpoints;

namespace PaperTrade.Api.Tests;

public class AuthTests
{
    private static readonly JsonObject Fixture = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "jwt.json")))!.AsObject();
    private static readonly string Secret = Fixture["secret"]!.GetValue<string>();

    public static IEnumerable<object[]> JwtCases() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "jwt.oracle.json")))!.AsArray()
            .Select(c => new object[] { c!["name"]!.GetValue<string>(), c["token"]!.GetValue<string>(), c["valid"]!.GetValue<bool>() });

    [Theory]
    [MemberData(nameof(JwtCases))]
    public async Task Validation_matches_jsonwebtoken(string name, string token, bool valid)
    {
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, NodeJwt.ValidationParameters(Secret));
        Assert.True(valid == result.IsValid, $"{name}: jsonwebtoken {(valid ? "accepts" : "rejects")}, .NET {(result.IsValid ? "accepts" : "rejects")} ({result.Exception?.Message})");
    }

    [Fact]
    public async Task Issued_tokens_match_jsonwebtoken_shape()
    {
        var service = new TokenService(new AppConfig { JwtSecret = Secret });
        var userId = ObjectId.Parse("64b000000000000000000001");
        var user = new BsonDocument { ["_id"] = userId, ["username"] = "u", ["firstName"] = "F", ["email"] = "e@x.test", ["status"] = "active" };
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

        var access = service.IssueAccessToken(user, now);
        var refresh = service.IssueRefreshToken(userId, now);
        var nodeHeader = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "jwt.oracle.json")))!.AsArray()
            .First(c => c!["name"]!.GetValue<string>() == "access")!["token"]!.GetValue<string>().Split('.')[0];

        Assert.Equal(nodeHeader, access.Split('.')[0]);
        Assert.Equal("{\"_id\":\"64b000000000000000000001\",\"username\":\"u\",\"firstName\":\"F\",\"email\":\"e@x.test\",\"iat\":1800000000,\"exp\":1800003600}", Payload(access));
        Assert.Equal("{\"_id\":\"64b000000000000000000001\",\"type\":\"refresh\",\"iat\":1800000000,\"exp\":1800604800}", Payload(refresh));

        var parameters = NodeJwt.ValidationParameters(Secret);
        parameters.ValidateLifetime = false;
        Assert.True((await new JsonWebTokenHandler().ValidateTokenAsync(access, parameters)).IsValid);
        Assert.True((await new JsonWebTokenHandler().ValidateTokenAsync(refresh, parameters)).IsValid);
    }

    [Fact]
    public async Task Empty_secret_rejects_like_jsonwebtoken()
    {
        var token = new TokenService(new AppConfig { JwtSecret = "s" }).IssueRefreshToken(ObjectId.GenerateNewId());
        Assert.False((await new JsonWebTokenHandler().ValidateTokenAsync(token, NodeJwt.ValidationParameters(""))).IsValid);
        Assert.Throws<InvalidOperationException>(() => new TokenService(new AppConfig { JwtSecret = "" }).IssueRefreshToken(ObjectId.GenerateNewId()));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("s")]
    public async Task Short_secrets_validate_like_jsonwebtoken(string secret)
    {
        var token = new TokenService(new AppConfig { JwtSecret = secret }).IssueRefreshToken(ObjectId.GenerateNewId());
        Assert.True((await new JsonWebTokenHandler().ValidateTokenAsync(token, NodeJwt.ValidationParameters(secret))).IsValid);
        Assert.False((await new JsonWebTokenHandler().ValidateTokenAsync(token, NodeJwt.ValidationParameters(secret + "x"))).IsValid);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("Bearer ", null)]
    [InlineData("Bearer abc", "abc")]
    [InlineData("abc", "abc")]
    [InlineData("bearer abc", "bearer abc")]
    [InlineData("Token Bearer abc", "Token abc")]
    [InlineData("Bearer Bearer abc", "Bearer abc")]
    public void Token_is_read_like_node(string? header, string? expected) =>
        Assert.Equal(expected, NodeJwt.ExtractToken(header));

    [Theory]
    [InlineData("/portfolio", true)]
    [InlineData("/portfolio/", true)]
    [InlineData("/Portfolio/Save", true)]
    [InlineData("/portfolio/unknown/deep", true)]
    [InlineData("/strategy/save", true)]
    [InlineData("/trade/delete", true)]
    [InlineData("/splitplan", true)]
    [InlineData("/import/capabilities", true)]
    [InlineData("/portfolios", false)]
    [InlineData("/", false)]
    [InlineData("/data", true)]
    [InlineData("/data/", true)]
    [InlineData("/data/unknown", true)]
    [InlineData("/dataa", false)]
    [InlineData("/auth/b2c/refresh", false)]
    [InlineData("/api-docs", false)]
    [InlineData("/health", false)]
    public void Protected_paths_match_express_mounts(string path, bool expected) =>
        Assert.Equal(expected, NodeJwt.IsProtected(new PathString(path)));

    [Fact]
    public async Task Health_endpoint_returns_ok_without_authentication()
    {
        var config = new AppConfig
        {
            JwtSecret = "health-test-secret",
            DbConnectionString = "mongodb://127.0.0.1:27017/test",
        };
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(config);
        builder.Services.AddSingleton(new MongoContext(config));
        builder.Services.ConfigureHttpJsonOptions(o => JsonDefaults.Configure(o.SerializerOptions));
        builder.Services.AddNodeJwt(config);

        var app = builder.Build();
        app.UseMiddleware<ErrorHandlingMiddleware>();
        app.UseMiddleware<AuthGateMiddleware>();
        app.UseRouting();
        app.MapHealthEndpoints();
        app.UseEndpoints(_ => { });
        var pipeline = ((IApplicationBuilder)app).Build();

        async Task<(int Status, string Body)> SendAsync(string method)
        {
            var ctx = new DefaultHttpContext { RequestServices = app.Services };
            ctx.Request.Method = method;
            ctx.Request.Path = "/health";
            var ms = new MemoryStream();
            ctx.Response.Body = ms;
            await pipeline(ctx);
            return (ctx.Response.StatusCode, Encoding.UTF8.GetString(ms.ToArray()));
        }

        var get = await SendAsync("GET");
        Assert.Equal(200, get.Status);
        Assert.Equal("{\"status\":\"ok\"}", get.Body);

        var head = await SendAsync("HEAD");
        Assert.Equal(200, head.Status);
    }

    private static string Payload(string token) => Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(token.Split('.')[1]));
}
