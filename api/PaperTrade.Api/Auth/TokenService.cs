using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data.Json;

namespace PaperTrade.Api.Auth;

public sealed class TokenService(AppConfig config)
{
    public static readonly TimeSpan AccessLifetime = TimeSpan.FromHours(1);
    public static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(7);

    private const string Header = "{\"alg\":\"HS256\",\"typ\":\"JWT\"}";

    public string IssueAccessToken(BsonDocument user, DateTimeOffset? now = null)
    {
        var claims = new BsonDocument();
        foreach (var name in new[] { "_id", "username", "firstName", "lastName", "email" })
        {
            if (user.TryGetValue(name, out var value) && !value.IsBsonUndefined)
            {
                claims[name] = value;
            }
        }
        return Sign(claims, AccessLifetime, now ?? DateTimeOffset.UtcNow);
    }

    public string IssueRefreshToken(ObjectId userId, DateTimeOffset? now = null) =>
        Sign(new BsonDocument { ["_id"] = userId, ["type"] = "refresh" }, RefreshLifetime, now ?? DateTimeOffset.UtcNow);

    private string Sign(BsonDocument claims, TimeSpan lifetime, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(config.JwtSecret))
        {
            throw new InvalidOperationException("secretOrPrivateKey must have a value");
        }
        var iat = now.ToUnixTimeSeconds();
        claims["iat"] = iat;
        claims["exp"] = iat + (long)lifetime.TotalSeconds;
        var signingInput = $"{Base64UrlEncoder.Encode(Header)}.{Base64UrlEncoder.Encode(BsonJson.Serialize(claims))}";
        var signature = HMACSHA256.HashData(Encoding.UTF8.GetBytes(config.JwtSecret), Encoding.UTF8.GetBytes(signingInput));
        return $"{signingInput}.{Base64UrlEncoder.Encode(signature)}";
    }
}
