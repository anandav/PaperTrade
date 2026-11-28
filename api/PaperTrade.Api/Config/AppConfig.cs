namespace PaperTrade.Api.Config;

public sealed class AppConfig
{
    public int Port { get; set; } = 9090;
    public bool EnableDataApi { get; set; }
    public bool EnableDemo { get; set; }
    public string AuthProvider { get; set; } = "b2c";
    public string? DbConnectionString { get; set; }
    public string? JwtSecret { get; set; }
    public string NodeEnv { get; set; } = "development";
    public string? ClientUri { get; set; }
    public int CacheDuration { get; set; } = 60;
    public int SplitPlanMaxItems { get; set; } = 32;
    public int BasketMaxSymbols { get; set; } = 200;
    public string? MasterDataDbConnectionString { get; set; }
    public string? MasterDataDbName { get; set; }
    public bool EnableDocImport { get; set; }
    public bool EnableDocIntel { get; set; }
    public string? AzureOpenAIEndpoint { get; set; }
    public string AzureOpenAIDeployment { get; set; } = "gpt-5.4-mini";
    public string? AzureDocIntelEndpoint { get; set; }
    public int DocImportMaxMb { get; set; } = 5;
    public string LogLevel { get; set; } = "info";

    public string? NseIndicesListApi { get; set; }
    public string? NseIndicesFuturesApi { get; set; }
    public string? NseIndicesOptionsApi { get; set; }
    public string? NseMktLots { get; set; }
    public string? NseEquitiesApi { get; set; }
    public string? NseEquitiesFuturesListApi { get; set; }
    public string? NseEquitiesFuturesApi { get; set; }
    public string? NseEquitiesOptionsApi { get; set; }
    public string? NseEquitiesMetaInfoApi { get; set; }
    public string? NseCurrencyFuturesListApi { get; set; }
    public string? NseCurrencyFuturesListApi2 { get; set; }
    public string? NseCurrencyOptionsApi { get; set; }

    public string? CboeListApi { get; set; }
    public string? CboeEquitiesApi { get; set; }

    public string? B2cTenantId { get; set; }
    public string? B2cClientId { get; set; }
    public string? B2cPolicyName { get; set; }
    public string? B2cIdentityMetadata { get; set; }
    public string? B2cSigninPolicyName { get; set; }
    public string? B2cPasswordResetPolicyName { get; set; }
    public string? B2cTenantName { get; set; }
    public string? B2cClientSecret { get; set; }
    public string? B2cRedirectUri { get; set; }

    public string? CiamTenantId { get; set; }
    public string? CiamTenantName { get; set; }
    public string? CiamClientId { get; set; }
    public string? CiamClientSecret { get; set; }
    public string? CiamRedirectUri { get; set; }

    public bool IsProduction => NodeEnv == "production";
    public bool IsCiam => AuthProvider == "ciam";
}
