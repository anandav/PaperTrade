using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data.Json;
using PaperTrade.Api.Data.Schema;
using static PaperTrade.Api.Endpoints.EndpointHelpers;

namespace PaperTrade.Api.Endpoints;

public static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var b2c = app.MapGroup("/auth/b2c");
        b2c.MapMethods("/login", GetMethods, Login);
        b2c.MapMethods("/logout", GetMethods, Logout);
        b2c.MapMethods("/resetpassword", GetMethods, B2cResetPassword);
        b2c.MapMethods("/callback", GetMethods, B2cCallback);
        b2c.MapPost("/refresh", Refresh);

        var ciam = app.MapGroup("/auth/ciam");
        ciam.MapMethods("/callback", GetMethods, CiamCallback);
    }

    private static Task<IResult> Login(HttpContext context, AppConfig config, PaperTrade.Api.Auth.IMsalAuthService authService) =>
        config.IsCiam ? CiamLogin(context, authService) : B2cLogin(context, config, authService);

    private static IResult Logout(AppConfig config, ILoggerFactory loggerFactory) =>
        config.IsCiam
            ? CiamLogout(config, loggerFactory.CreateLogger("PaperTrade.Api.Auth.Ciam"))
            : B2cLogout(config, loggerFactory.CreateLogger("PaperTrade.Api.Auth.B2c"));

    private static async Task<IResult> B2cLogin(HttpContext context, AppConfig config, PaperTrade.Api.Auth.IMsalAuthService authService)
    {
        try
        {
            var url = await authService.GetB2cAuthUrlAsync(config.B2cSigninPolicyName, context.RequestAborted);
            return Results.Redirect(url);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ApiException(StatusCodes.Status500InternalServerError, $"B2C Login Error: {ex.Message}");
        }
    }

    private static async Task<IResult> CiamLogin(HttpContext context, PaperTrade.Api.Auth.IMsalAuthService authService)
    {
        try
        {
            var url = await authService.GetCiamAuthUrlAsync(context.RequestAborted);
            return Results.Redirect(url);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ApiException(StatusCodes.Status500InternalServerError, $"CIAM Login Error: {ex.Message}");
        }
    }

    private static async Task<IResult> B2cResetPassword(
        HttpContext context,
        AppConfig config,
        PaperTrade.Api.Auth.IMsalAuthService authService,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("PaperTrade.Api.Auth.B2c");
        try
        {
            if (string.IsNullOrEmpty(config.B2cPasswordResetPolicyName))
            {
                logger.LogWarning("B2C_PASSWORD_RESET_POLICY_NAME is not configured. Falling back to default sign-in policy, which might fail for password resets.");
            }
            var url = await authService.GetB2cAuthUrlAsync(config.B2cPasswordResetPolicyName, context.RequestAborted);
            return Results.Redirect(url);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "B2C Reset Password Error");
            throw new ApiException(StatusCodes.Status500InternalServerError, $"B2C Reset Password Error: {ex.Message}");
        }
    }

    private static IResult B2cLogout(AppConfig config, ILogger logger)
    {
        try
        {
            var tenantName = config.B2cTenantName ?? "undefined";
            var policyName = config.B2cSigninPolicyName ?? "undefined";
            var logoutUri = Js.EncodeUriComponent(config.ClientUri ?? "undefined");
            var logoutUrl = $"https://{tenantName}.b2clogin.com/{tenantName}.onmicrosoft.com/{policyName}/oauth2/v2.0/logout?post_logout_redirect_uri={logoutUri}";
            logger.LogInformation("Redirecting to B2C Logout: {Url}", logoutUrl);
            return Results.Redirect(logoutUrl);
        }
        catch (Exception ex)
        {
            throw new ApiException(StatusCodes.Status500InternalServerError, $"B2C Logout Error: {ex.Message}");
        }
    }

    private static IResult CiamLogout(AppConfig config, ILogger logger)
    {
        try
        {
            var tenantName = config.CiamTenantName ?? "undefined";
            var logoutUri = Js.EncodeUriComponent(config.ClientUri ?? "undefined");
            var logoutUrl = $"https://{tenantName}.ciamlogin.com/{tenantName}.onmicrosoft.com/oauth2/v2.0/logout?post_logout_redirect_uri={logoutUri}";
            logger.LogInformation("Redirecting to CIAM Logout: {Url}", logoutUrl);
            return Results.Redirect(logoutUrl);
        }
        catch (Exception ex)
        {
            throw new ApiException(StatusCodes.Status500InternalServerError, $"CIAM Logout Error: {ex.Message}");
        }
    }

    private static async Task<IResult> B2cCallback(
        HttpContext context,
        AppConfig config,
        PaperTrade.Api.Auth.IMsalAuthService authService,
        PaperTrade.Api.Auth.IAuthUserStore userStore,
        PaperTrade.Api.Auth.TokenService tokenService,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("PaperTrade.Api.Auth.B2c");
        var req = context.Request;
        var errorParam = FirstTruthyQueryParam(req, "error_description") ?? FirstTruthyQueryParam(req, "error");
        if (errorParam is var (errorText, isErrorArray) && !string.IsNullOrEmpty(errorText))
        {
            logger.LogInformation("B2C Callback Error: {Error}", errorText);
            if (!isErrorArray && errorText.Contains("AADB2C90118", StringComparison.Ordinal))
            {
                return Results.Redirect("/auth/b2c/resetpassword");
            }
            if (!isErrorArray && errorText.Contains("AADB2C90091", StringComparison.Ordinal))
            {
                return Results.Redirect($"{config.ClientUri ?? "undefined"}");
            }
            return Results.Redirect($"{config.ClientUri ?? "undefined"}?error_description={Js.EncodeUriComponent(errorText)}");
        }

        try
        {
            var ct = context.RequestAborted;
            var policy = FirstTruthyQuery(req, "tfp") ?? FirstTruthyQuery(req, "p") ?? config.B2cSigninPolicyName;
            var code = RawQueryOrNull(req, "code");
            var response = await authService.RedeemB2cCodeAsync(code, policy, ct);
            if (response is null || string.IsNullOrEmpty(response.HomeAccountId))
            {
                throw new ApiException(StatusCodes.Status400BadRequest, "Invalid B2C response or missing account information.");
            }
            if (response.IdTokenClaims is not { ValueKind: JsonValueKind.Object } claims)
            {
                throw new InvalidOperationException("Cannot read properties of undefined (reading 'given_name')");
            }

            var homeAccountId = response.HomeAccountId;
            var firstName = TruthyClaimString(claims, "given_name") ?? TruthyClaimString(claims, "name") ?? "";
            var lastName = TruthyClaimString(claims, "family_name") ?? "";
            var claimEmail = FirstTruthyEmail(claims) ?? TruthyClaimString(claims, "email");
            var claimName = TruthyClaimString(claims, "name");

            var stored = await userStore.FindBySsoIdAsync(homeAccountId, ct);
            BsonDocument user;
            if (stored is null)
            {
                var input = new BsonDocument
                {
                    ["ssoId"] = homeAccountId,
                    ["email"] = claimEmail ?? $"{homeAccountId}@papertrade.com",
                    ["username"] = claimName ?? $"{homeAccountId}-user",
                    ["firstName"] = firstName,
                    ["lastName"] = lastName,
                };
                user = await userStore.InsertAsync(input, ct);
            }
            else
            {
                var now = Now();
                var doc = TrackedDocument.FromStored(stored, Schemas.User);
                doc.Set("firstName", firstName, now);
                doc.Set("lastName", lastName, now);
                var existingEmail = doc.Doc.TryGetValue("email", out var ce) && Js.Truthy(ce) ? Js.ToString(ce) : null;
                if (claimEmail is not null || existingEmail is not null)
                {
                    doc.Set("email", claimEmail ?? existingEmail!, now);
                }
                user = await userStore.SaveAsync(doc, ct);
            }

            return RedirectWithTokens(config, tokenService, user);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "B2C Final Callback Error");
            throw new ApiException(StatusCodes.Status500InternalServerError, $"B2C Callback Error: {ex.Message}");
        }
    }

    private static async Task<IResult> CiamCallback(
        HttpContext context,
        AppConfig config,
        PaperTrade.Api.Auth.IMsalAuthService authService,
        PaperTrade.Api.Auth.IGraphProfileClient graphClient,
        PaperTrade.Api.Auth.IAuthUserStore userStore,
        PaperTrade.Api.Auth.TokenService tokenService,
        ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("PaperTrade.Api.Auth.Ciam");
        var req = context.Request;
        var errorDescription = FirstTruthyQuery(req, "error_description") ?? FirstTruthyQuery(req, "error");
        if (!string.IsNullOrEmpty(errorDescription))
        {
            logger.LogInformation("CIAM Callback Error: {Error}", errorDescription);
            return Results.Redirect($"{config.ClientUri ?? "undefined"}?error_description={Js.EncodeUriComponent(errorDescription)}");
        }

        try
        {
            var ct = context.RequestAborted;
            var code = RawQueryOrNull(req, "code");
            var response = await authService.RedeemCiamCodeAsync(code, ct);
            if (response is null || string.IsNullOrEmpty(response.HomeAccountId))
            {
                throw new ApiException(StatusCodes.Status400BadRequest, "Invalid CIAM response or missing account information.");
            }
            if (response.IdTokenClaims is not { ValueKind: JsonValueKind.Object } claims)
            {
                throw new InvalidOperationException("Cannot read properties of undefined (reading 'given_name')");
            }

            var homeAccountId = response.HomeAccountId;
            var firstName = TruthyClaimString(claims, "given_name") ?? "";
            var lastName = TruthyClaimString(claims, "family_name") ?? "";
            try
            {
                var profile = await graphClient.SyncProfileAsync(response.AccessToken, ct);
                if (!string.IsNullOrEmpty(profile.GivenName))
                {
                    firstName = profile.GivenName;
                }
                if (!string.IsNullOrEmpty(profile.Surname))
                {
                    lastName = profile.Surname;
                }
            }
            catch (Exception graphEx) when (graphEx is not OperationCanceledException)
            {
                logger.LogError("CIAM Graph profile sync failed: {Message}", graphEx.Message);
            }

            var email = FirstTruthyEmail(claims) ?? TruthyClaimString(claims, "email") ?? $"{homeAccountId}@papertrade.com";
            var lookupEmail = Js.Trim(email);

            var stored = await userStore.FindBySsoIdAsync(homeAccountId, ct)
                ?? await userStore.FindByEmailAsync(lookupEmail, ct);

            BsonDocument? user = null;
            var isNewlyCreated = false;
            if (stored is null)
            {
                try
                {
                    var input = new BsonDocument
                    {
                        ["ssoId"] = homeAccountId,
                        ["email"] = email,
                        ["username"] = $"{homeAccountId}-user",
                        ["firstName"] = firstName,
                        ["lastName"] = lastName,
                    };
                    user = await userStore.InsertAsync(input, ct);
                    isNewlyCreated = true;
                }
                catch (PaperTrade.Api.Auth.DuplicateUserKeyException)
                {
                    stored = await userStore.FindBySsoIdAsync(homeAccountId, ct)
                        ?? await userStore.FindByEmailAsync(lookupEmail, ct);
                    if (stored is null)
                    {
                        throw;
                    }
                }
            }

            if (!isNewlyCreated)
            {
                var now = Now();
                var doc = TrackedDocument.FromStored(stored!, Schemas.User);
                doc.Set("ssoId", homeAccountId, now);
                doc.Set("firstName", firstName, now);
                doc.Set("lastName", lastName, now);
                doc.Set("email", email, now);
                user = await userStore.SaveAsync(doc, ct);
            }

            return RedirectWithTokens(config, tokenService, user!);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "CIAM Final Callback Error");
            throw new ApiException(StatusCodes.Status500InternalServerError, $"CIAM Callback Error: {ex.Message}");
        }
    }

    private static async Task<IResult> Refresh(
        HttpContext context,
        AppConfig config,
        PaperTrade.Api.Auth.IAuthUserStore userStore,
        PaperTrade.Api.Auth.TokenService tokenService)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        try
        {
            var rtVal = JsonBody.Get(body, "refreshToken");
            if (!Js.Truthy(rtVal))
            {
                throw new ApiException(StatusCodes.Status400BadRequest, "Refresh token is required.");
            }
            if (!rtVal!.IsString)
            {
                throw new ApiException(StatusCodes.Status401Unauthorized, "Invalid or expired refresh token.");
            }

            var validation = await new JsonWebTokenHandler().ValidateTokenAsync(
                rtVal.AsString,
                PaperTrade.Api.Auth.NodeJwt.ValidationParameters(config.JwtSecret));
            if (!validation.IsValid || validation.SecurityToken is not JsonWebToken jwt)
            {
                throw new ApiException(StatusCodes.Status401Unauthorized, "Invalid or expired refresh token.");
            }

            BsonDocument decoded;
            using (var doc = JsonDocument.Parse(Base64UrlEncoder.Decode(jwt.EncodedPayload)))
            {
                decoded = BsonJson.FromJsonObject(doc.RootElement);
            }

            var typeVal = JsonBody.Get(decoded, "type");
            var idVal = JsonBody.Get(decoded, "_id");
            if (typeVal is not { IsString: true } ts || ts.AsString != "refresh" || !Js.Truthy(idVal))
            {
                throw new ApiException(StatusCodes.Status401Unauthorized, "Invalid refresh token.");
            }

            var oid = MongooseCast.CastId(idVal!, "_id");
            var stored = await userStore.FindByIdAsync(oid, context.RequestAborted);
            var user = stored is null ? null : Hydrator.Hydrate(stored, Schemas.User);
            if (user is null || (user.TryGetValue("status", out var status) && status.IsString && status.AsString == "inactive"))
            {
                throw new ApiException(StatusCodes.Status401Unauthorized, "User not found or inactive.");
            }

            var token = tokenService.IssueAccessToken(user);
            var nextRefreshToken = tokenService.IssueRefreshToken(user["_id"].AsObjectId);
            return Json(new BsonDocument
            {
                ["token"] = token,
                ["refreshToken"] = nextRefreshToken,
            });
        }
        catch (ApiException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ApiException(StatusCodes.Status500InternalServerError, $"Refresh token error: {ex.Message}");
        }
    }

    private static IResult RedirectWithTokens(AppConfig config, PaperTrade.Api.Auth.TokenService tokenService, BsonDocument user)
    {
        var token = tokenService.IssueAccessToken(user);
        var refreshToken = tokenService.IssueRefreshToken(user["_id"].AsObjectId);
        var query = $"token={Uri.EscapeDataString(token)}&refreshToken={Uri.EscapeDataString(refreshToken)}";
        return Results.Redirect($"{config.ClientUri ?? "undefined"}/?{query}");
    }

    private static (string Value, bool IsArray)? FirstTruthyQueryParam(HttpRequest req, string name)
    {
        if (!req.Query.TryGetValue(name, out var values) || values.Count == 0)
        {
            return null;
        }
        if (values.Count > 1)
        {
            return (string.Join(",", values.ToArray()), true);
        }
        return string.IsNullOrEmpty(values[0]) ? null : (values[0]!, false);
    }

    private static string? FirstTruthyQuery(HttpRequest req, string name) =>
        FirstTruthyQueryParam(req, name)?.Value;

    private static string? RawQueryOrNull(HttpRequest req, string name) =>
        req.Query.TryGetValue(name, out var values) && values.Count > 0 ? values[0] : null;

    private static string? TruthyClaimString(JsonElement claims, string name)
    {
        if (!claims.TryGetProperty(name, out var prop))
        {
            return null;
        }
        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString() is { Length: > 0 } s ? s : null,
            JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => null,
            JsonValueKind.Number => prop.TryGetDouble(out var d) && d == 0 ? null : prop.GetRawText(),
            _ => prop.GetRawText(),
        };
    }

    private static string? FirstTruthyEmail(JsonElement claims)
    {
        if (!claims.TryGetProperty("emails", out var emails) || emails.ValueKind != JsonValueKind.Array)
        {
            return null;
        }
        foreach (var item in emails.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } s)
            {
                return s;
            }
            break;
        }
        return null;
    }
}
