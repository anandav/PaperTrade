using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Identity.Client;
using Microsoft.IdentityModel.Tokens;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Auth;

public sealed record OAuthCodeResult(
    string? HomeAccountId,
    string AccessToken,
    JsonElement? IdTokenClaims);

public interface IMsalAuthService
{
    Task<string> GetB2cAuthUrlAsync(string? policyName, CancellationToken cancellationToken);
    Task<string> GetCiamAuthUrlAsync(CancellationToken cancellationToken);
    Task<OAuthCodeResult?> RedeemB2cCodeAsync(string? code, string? policyName, CancellationToken cancellationToken);
    Task<OAuthCodeResult?> RedeemCiamCodeAsync(string? code, CancellationToken cancellationToken);
}

public sealed class MsalAuthService(AppConfig config, IMsalHttpClientFactory? msalHttpFactory = null) : IMsalAuthService
{
    public static readonly string[] B2cScopes = ["openid", "profile", "email"];
    public static readonly string[] CiamScopes = ["openid", "profile", "email", "https://graph.microsoft.com/User.ReadWrite"];

    private readonly ConcurrentDictionary<string, IConfidentialClientApplication> apps = new(StringComparer.OrdinalIgnoreCase);

    public string GetB2cAuthority(string? policyName)
    {
        var policy = !string.IsNullOrEmpty(policyName) ? policyName : config.B2cSigninPolicyName;
        return $"https://{config.B2cTenantName}.b2clogin.com/{config.B2cTenantName}.onmicrosoft.com/{policy}/v2.0";
    }

    public string GetCiamAuthority() =>
        $"https://{config.CiamTenantName}.ciamlogin.com/{config.CiamTenantName}.onmicrosoft.com";

    private IConfidentialClientApplication GetOrCreateB2cApp(string? policyName)
    {
        var authority = GetB2cAuthority(policyName);
        return apps.GetOrAdd($"b2c:{authority}", _ =>
        {
            var builder = ConfidentialClientApplicationBuilder
                .Create(config.B2cClientId)
                .WithClientSecret(config.B2cClientSecret)
                .WithRedirectUri(config.B2cRedirectUri)
                .WithOidcAuthority(authority);
            if (msalHttpFactory is not null)
            {
                builder = builder.WithHttpClientFactory(msalHttpFactory);
            }
            return builder.Build();
        });
    }

    private IConfidentialClientApplication GetOrCreateCiamApp()
    {
        var authority = GetCiamAuthority();
        return apps.GetOrAdd($"ciam:{authority}", _ =>
        {
            var builder = ConfidentialClientApplicationBuilder
                .Create(config.CiamClientId)
                .WithClientSecret(config.CiamClientSecret)
                .WithRedirectUri(config.CiamRedirectUri)
                .WithAuthority(authority);
            if (msalHttpFactory is not null)
            {
                builder = builder.WithHttpClientFactory(msalHttpFactory);
            }
            return builder.Build();
        });
    }

    public async Task<string> GetB2cAuthUrlAsync(string? policyName, CancellationToken cancellationToken)
    {
        var app = GetOrCreateB2cApp(policyName);
        var uri = await app
            .GetAuthorizationRequestUrl(B2cScopes)
            .WithPrompt(Prompt.NoPrompt)
            .ExecuteAsync(cancellationToken);
        return uri.AbsoluteUri;
    }

    public async Task<string> GetCiamAuthUrlAsync(CancellationToken cancellationToken)
    {
        var app = GetOrCreateCiamApp();
        var uri = await app
            .GetAuthorizationRequestUrl(CiamScopes)
            .WithPrompt(Prompt.NoPrompt)
            .ExecuteAsync(cancellationToken);
        return uri.AbsoluteUri;
    }

    public async Task<OAuthCodeResult?> RedeemB2cCodeAsync(string? code, string? policyName, CancellationToken cancellationToken)
    {
        var app = GetOrCreateB2cApp(policyName);
        var result = await app.AcquireTokenByAuthorizationCode(B2cScopes, code ?? "").ExecuteAsync(cancellationToken);
        return ToCodeResult(result);
    }

    public async Task<OAuthCodeResult?> RedeemCiamCodeAsync(string? code, CancellationToken cancellationToken)
    {
        var app = GetOrCreateCiamApp();
        var result = await app.AcquireTokenByAuthorizationCode(CiamScopes, code ?? "").ExecuteAsync(cancellationToken);
        return ToCodeResult(result);
    }

    public static OAuthCodeResult? ToCodeResult(AuthenticationResult? result)
    {
        if (result is null)
        {
            return null;
        }
        var homeAccountId = result.Account?.HomeAccountId?.Identifier;
        JsonElement? claims = null;
        if (!string.IsNullOrEmpty(result.IdToken))
        {
            var parts = result.IdToken.Split('.');
            if (parts.Length >= 2)
            {
                var json = Base64UrlEncoder.Decode(parts[1]);
                using var doc = JsonDocument.Parse(json);
                claims = doc.RootElement.Clone();
            }
        }
        return new OAuthCodeResult(homeAccountId, result.AccessToken ?? "", claims);
    }
}
