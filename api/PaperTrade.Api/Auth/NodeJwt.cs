using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Auth;

public static class NodeJwt
{
    public const string Scheme = JwtBearerDefaults.AuthenticationScheme;

    private static readonly string[] ProtectedPrefixes = ["/strategy", "/portfolio", "/trade", "/splitplan", "/import", "/data"];

    public static IServiceCollection AddNodeJwt(this IServiceCollection services, AppConfig config)
    {
        services.AddAuthentication(Scheme).AddJwtBearer(Scheme, options =>
        {
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = false;
            options.TokenValidationParameters = ValidationParameters(config.JwtSecret);
            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    var header = context.Request.Headers.Authorization;
                    context.Token = ExtractToken(header.Count == 0 ? null : header[0]);
                    if (context.Token is null)
                    {
                        context.NoResult();
                    }
                    return Task.CompletedTask;
                },
            };
        });
        services.AddSingleton<TokenService>();
        return services;
    }

    public static TokenValidationParameters ValidationParameters(string? secret)
    {
        var key = Encoding.UTF8.GetBytes(secret ?? "");
        return new TokenValidationParameters
        {
            ValidateIssuer = false,
            ValidateAudience = false,
            ValidateLifetime = true,
            RequireExpirationTime = false,
            ClockSkew = TimeSpan.Zero,
            ValidateIssuerSigningKey = false,
            RequireSignedTokens = true,
            SignatureValidator = (token, _) => ValidateHmac(token, key),
        };
    }

    private static JsonWebToken ValidateHmac(string token, byte[] key)
    {
        if (key.Length == 0)
        {
            throw new SecurityTokenSignatureKeyNotFoundException("secret or public key must be provided");
        }
        var jwt = new JsonWebToken(token);
        byte[] expected;
        var input = Encoding.ASCII.GetBytes($"{jwt.EncodedHeader}.{jwt.EncodedPayload}");
        switch (jwt.Alg)
        {
            case SecurityAlgorithms.HmacSha256:
                expected = HMACSHA256.HashData(key, input);
                break;
            case SecurityAlgorithms.HmacSha384:
                expected = HMACSHA384.HashData(key, input);
                break;
            case SecurityAlgorithms.HmacSha512:
                expected = HMACSHA512.HashData(key, input);
                break;
            default:
                throw new SecurityTokenInvalidAlgorithmException($"invalid algorithm {jwt.Alg}");
        }
        byte[] actual;
        try
        {
            actual = Base64UrlEncoder.DecodeBytes(jwt.EncodedSignature);
        }
        catch (FormatException)
        {
            throw new SecurityTokenInvalidSignatureException("invalid signature");
        }
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            throw new SecurityTokenInvalidSignatureException("invalid signature");
        }
        return jwt;
    }

    public static string? ExtractToken(string? header)
    {
        if (header is null)
        {
            return null;
        }
        var index = header.IndexOf("Bearer ", StringComparison.Ordinal);
        var token = index < 0 ? header : header.Remove(index, "Bearer ".Length);
        return token.Length == 0 ? null : token;
    }

    public static bool IsProtected(PathString path)
    {
        foreach (var prefix in ProtectedPrefixes)
        {
            if (path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    public static ObjectId UserId(this HttpContext context) =>
        context.Items[typeof(CurrentUser)] is CurrentUser user ? user.Id : throw new InvalidOperationException("No authenticated user");
}

public sealed record CurrentUser(ObjectId Id, BsonDocument Document);

public sealed class AuthGateMiddleware(RequestDelegate next, MongoContext db, ILogger<AuthGateMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (NodeJwt.IsProtected(context.Request.Path))
        {
            var user = await AuthenticateAsync(context);
            if (user is null)
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await context.Response.WriteAsJsonAsync(new Dictionary<string, string> { ["error"] = "Please authenticate." });
                return;
            }
            context.Items[typeof(CurrentUser)] = user;
        }
        await next(context);
    }

    private async Task<CurrentUser?> AuthenticateAsync(HttpContext context)
    {
        try
        {
            var result = await context.AuthenticateAsync(NodeJwt.Scheme);
            if (!result.Succeeded || result.Principal is null)
            {
                return null;
            }
            if (result.Principal.FindFirst("type")?.Value == "refresh")
            {
                return null;
            }
            var claim = result.Principal.FindFirst("_id")?.Value;
            if (claim is null || !MongooseCast.TryCast(new BsonString(claim), FieldType.ObjectId, out var cast) || cast is not BsonObjectId id)
            {
                return null;
            }
            var stored = await db.Users.Find(Filters.Id(id.Value)).FirstOrDefaultAsync(context.RequestAborted);
            if (stored is null)
            {
                return null;
            }
            var user = Hydrator.Hydrate(stored, Schemas.User);
            if (user.TryGetValue("status", out var status) && status.IsString && status.AsString == "inactive")
            {
                return null;
            }
            return new CurrentUser(id.Value, user);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Authentication failed");
            return null;
        }
    }
}
