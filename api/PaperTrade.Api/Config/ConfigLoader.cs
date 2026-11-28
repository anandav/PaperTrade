using Azure;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

namespace PaperTrade.Api.Config;

public sealed class ConfigLoader(ILogger logger)
{
    private sealed record Setting(string Key, string Secret, string Env);

    private static readonly Setting[] Settings =
    [
        new("dbConnectionString", "DBCONNECTIONSTRING", "DBCONNECTIONSTRING"),
        new("jwtSecret", "JWTSECRET", "JWT_SECRET"),
        new("enableDataApi", "ENABLEDATAAPI", "ENABLE_DATAAPI"),
        new("enableDemo", "ENABLEDEMO", "ENABLE_DEMO"),
        new("authProvider", "AUTHPROVIDER", "AUTH_PROVIDER"),
        new("cacheDuration", "CACHEDURATION", "CACHE_DURATION"),
        new("splitPlanMaxItems", "SPLITPLANMAXITEMS", "SPLITPLAN_MAX_ITEMS"),
        new("basketMaxSymbols", "BASKETMAXSYMBOLS", "BASKET_MAX_SYMBOLS"),
        new("masterDataDbConnectionString", "MASTERDATADBCONNECTIONSTRING", "MASTERDATA_DBCONNECTIONSTRING"),
        new("masterDataDbName", "MASTERDATADBNAME", "MASTERDATA_DBNAME"),
        new("enableDocImport", "ENABLEDOCIMPORT", "ENABLE_DOCIMPORT"),
        new("enableDocIntel", "ENABLEDOCINTEL", "ENABLE_DOCINTEL"),
        new("azureOpenAIEndpoint", "AZUREOPENAIENDPOINT", "AZURE_OPENAI_ENDPOINT"),
        new("azureOpenAIDeployment", "AZUREOPENAIDEPLOYMENT", "AZURE_OPENAI_DEPLOYMENT"),
        new("azureDocIntelEndpoint", "AZUREDOCINTELENDPOINT", "AZURE_DOCINTEL_ENDPOINT"),
        new("docImportMaxMb", "DOCIMPORTMAXMB", "DOCIMPORT_MAX_MB"),
        new("logLevel", "LOGLEVEL", "LOG_LEVEL"),
        new("port", "PORT", "PORT"),
        new("clientUri", "CLIENTURI", "CLIENT_URI"),
        new("nseIndicesListApi", "NSEINDICESLISTAPI", "NSE_INDICES_LIST_API"),
        new("nseIndicesFuturesApi", "NSEINDICESFUTURESAPI", "NSE_INDICES_FUTURES_API"),
        new("nseIndicesOptionsApi", "NSEINDICESOPTIONSAPI", "NSE_INDICES_OPTIONS_API"),
        new("nseMktLots", "NSEMKTLOTS", "NSE_MKT_LOTS"),
        new("nseEquitiesApi", "NSEEQUITIESAPI", "NSE_EQUITIES_API"),
        new("nseEquitiesFuturesListApi", "NSEEQUITIESFUTURESLISTAPI", "NSE_EQUITIES_FUTURES_LIST_API"),
        new("nseEquitiesFuturesApi", "NSEEQUITIESFUTURESAPI", "NSE_EQUITIES_FUTURES_API"),
        new("nseEquitiesOptionsApi", "NSEEQUITIESOPTIONSAPI", "NSE_EQUITIES_OPTIONS_API"),
        new("nseEquitiesMetaInfoApi", "NSEEQUITIESMETAINFOAPI", "NSE_EQUITIES_META_INFO_API"),
        new("nseCurrencyFuturesListApi", "NSECURRENCYFUTURESLISTAPI", "NSE_CURRENCY_FUTURES_LIST_API"),
        new("nseCurrencyFuturesListApi2", "NSECURRENCYFUTURESLISTAPI2", "NSE_CURRENCY_FUTURES_LIST_API2"),
        new("nseCurrencyOptionsApi", "NSECURRENCYOPTIONSAPI", "NSE_CURRENCY_OPTIONS_API"),
        new("cboeListApi", "CBOELISTAPI", "CBOE_LIST_API"),
        new("cboeEquitiesApi", "CBOEEQUITIESAPI", "CBOE_EQUITIES_API"),
        new("b2cTenantId", "B2CTENANTID", "B2C_TENANT_ID"),
        new("b2cClientId", "B2CCLIENTID", "B2C_CLIENT_ID"),
        new("b2cPolicyName", "B2CPOLICYNAME", "B2C_POLICY_NAME"),
        new("b2cIdentityMetadata", "B2CIDENTITYMETADATA", "B2C_IDENTITY_METADATA"),
        new("b2cSigninPolicyName", "B2CSIGNINPOLICYNAME", "B2C_SIGNIN_POLICY_NAME"),
        new("b2cPasswordResetPolicyName", "B2CPASSWORDRESETPOLICYNAME", "B2C_PASSWORD_RESET_POLICY_NAME"),
        new("b2cTenantName", "B2CTENANTNAME", "B2C_TENANT_NAME"),
        new("b2cClientSecret", "B2CCLIENTSECRET", "B2C_CLIENT_SECRET"),
        new("b2cRedirectUri", "B2CREDIRECTURI", "B2C_REDIRECT_URI"),
        new("ciamTenantId", "CIAMTENANTID", "CIAM_TENANT_ID"),
        new("ciamTenantName", "CIAMTENANTNAME", "CIAM_TENANT_NAME"),
        new("ciamClientId", "CIAMCLIENTID", "CIAM_CLIENT_ID"),
        new("ciamClientSecret", "CIAMCLIENTSECRET", "CIAM_CLIENT_SECRET"),
        new("ciamRedirectUri", "CIAMREDIRECTURI", "CIAM_REDIRECT_URI"),
    ];

    public bool IsKeyVaultEnabled { get; private set; }

    public async Task<AppConfig> InitializeAsync(CancellationToken cancellationToken = default)
    {
        var keyVaultUrl = Environment.GetEnvironmentVariable("AZURE_KEY_VAULT_URL");
        var isProduction = Environment.GetEnvironmentVariable("NODE_ENV") == "production";

        if (!string.IsNullOrEmpty(keyVaultUrl) && isProduction)
        {
            logger.LogInformation("Using Azure Key Vault for configuration");
            IsKeyVaultEnabled = true;
            SecretClient client;
            try
            {
                client = new SecretClient(new Uri(keyVaultUrl), new DefaultAzureCredential());
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Failed to initialize Azure Key Vault");
                throw new InvalidOperationException("Key Vault initialization failed", ex);
            }
            var raw = await LoadFromKeyVaultAsync(client, cancellationToken);
            return Build(raw, fromKeyVault: true);
        }

        logger.LogInformation("Using .env file for configuration");
        return Build(LoadFromEnv(), fromKeyVault: false);
    }

    private async Task<Dictionary<string, string?>> LoadFromKeyVaultAsync(SecretClient client, CancellationToken cancellationToken)
    {
        var tasks = Settings.Select(async setting =>
        {
            try
            {
                var secret = await client.GetSecretAsync(setting.Secret, cancellationToken: cancellationToken);
                return (setting.Key, Value: (string?)secret.Value.Value);
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                logger.LogWarning("Secret {Secret} not found in Key Vault", setting.Secret);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError("Error fetching secret {Secret}: {Message}", setting.Secret, ex.Message);
            }
            return (setting.Key, Value: (string?)null);
        });
        var results = await Task.WhenAll(tasks);
        return results.ToDictionary(r => r.Key, r => r.Value);
    }

    private static Dictionary<string, string?> LoadFromEnv() =>
        Settings.ToDictionary(s => s.Key, s => Environment.GetEnvironmentVariable(s.Env));

    private static AppConfig Build(Dictionary<string, string?> raw, bool fromKeyVault)
    {
        string? Get(string key) => raw.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) ? v : null;

        var config = new AppConfig
        {
            Port = ParseInt(Get("port")) ?? 9090,
            EnableDataApi = IsTrue(Get("enableDataApi")),
            EnableDemo = IsTrue(Get("enableDemo")),
            AuthProvider = (Get("authProvider") ?? "b2c").ToLowerInvariant(),
            DbConnectionString = Get("dbConnectionString"),
            JwtSecret = Get("jwtSecret"),
            CacheDuration = ParseInt(Get("cacheDuration")) ?? 60,
            SplitPlanMaxItems = ParseInt(Get("splitPlanMaxItems")) ?? 32,
            BasketMaxSymbols = ParseInt(Get("basketMaxSymbols")) ?? 200,
            MasterDataDbConnectionString = Get("masterDataDbConnectionString"),
            EnableDocImport = IsTrue(Get("enableDocImport")),
            EnableDocIntel = IsTrue(Get("enableDocIntel")),
            AzureOpenAIEndpoint = Get("azureOpenAIEndpoint"),
            AzureOpenAIDeployment = Get("azureOpenAIDeployment") ?? "gpt-5.4-mini",
            AzureDocIntelEndpoint = Get("azureDocIntelEndpoint"),
            DocImportMaxMb = ParseInt(Get("docImportMaxMb")) ?? 5,
            NseIndicesListApi = Get("nseIndicesListApi"),
            NseIndicesFuturesApi = Get("nseIndicesFuturesApi"),
            NseIndicesOptionsApi = Get("nseIndicesOptionsApi"),
            NseMktLots = Get("nseMktLots"),
            NseEquitiesApi = Get("nseEquitiesApi"),
            NseEquitiesFuturesListApi = Get("nseEquitiesFuturesListApi"),
            NseEquitiesFuturesApi = Get("nseEquitiesFuturesApi"),
            NseEquitiesOptionsApi = Get("nseEquitiesOptionsApi"),
            NseEquitiesMetaInfoApi = Get("nseEquitiesMetaInfoApi"),
            NseCurrencyFuturesListApi = Get("nseCurrencyFuturesListApi"),
            NseCurrencyFuturesListApi2 = Get("nseCurrencyFuturesListApi2"),
            NseCurrencyOptionsApi = Get("nseCurrencyOptionsApi"),
            CboeListApi = Get("cboeListApi"),
            CboeEquitiesApi = Get("cboeEquitiesApi"),
            B2cTenantId = Get("b2cTenantId"),
            B2cClientId = Get("b2cClientId"),
            B2cPolicyName = Get("b2cPolicyName"),
            B2cIdentityMetadata = Get("b2cIdentityMetadata"),
            B2cSigninPolicyName = Get("b2cSigninPolicyName"),
            B2cPasswordResetPolicyName = Get("b2cPasswordResetPolicyName"),
            B2cTenantName = Get("b2cTenantName"),
            B2cClientSecret = Get("b2cClientSecret"),
            B2cRedirectUri = Get("b2cRedirectUri"),
            CiamTenantId = Get("ciamTenantId"),
            CiamTenantName = Get("ciamTenantName"),
            CiamClientId = Get("ciamClientId"),
            CiamClientSecret = Get("ciamClientSecret"),
            CiamRedirectUri = Get("ciamRedirectUri"),
        };

        if (fromKeyVault)
        {
            config.NodeEnv = "production";
            config.ClientUri = Get("clientUri");
            config.MasterDataDbName = Get("masterDataDbName");
            config.LogLevel = (Get("logLevel") ?? NonEmptyEnv("LOG_LEVEL") ?? "info").ToLowerInvariant();
        }
        else
        {
            config.NodeEnv = NonEmptyEnv("NODE_ENV") ?? "development";
            config.ClientUri = Get("clientUri") ?? "http://localhost:8080";
            config.MasterDataDbName = Get("masterDataDbName") ?? "papertrade_master";
            config.LogLevel = (Get("logLevel") ?? "info").ToLowerInvariant();
        }

        return config;
    }

    private static string? NonEmptyEnv(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static bool IsTrue(string? value) => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    public static int? ParseInt(string? value)
    {
        if (value is null)
        {
            return null;
        }
        var span = value.AsSpan().TrimStart();
        var end = 0;
        if (end < span.Length && (span[end] == '-' || span[end] == '+'))
        {
            end++;
        }
        var digitsStart = end;
        while (end < span.Length && char.IsAsciiDigit(span[end]))
        {
            end++;
        }
        if (end == digitsStart)
        {
            return null;
        }
        return int.TryParse(span[..end], out var result) ? result : null;
    }
}
