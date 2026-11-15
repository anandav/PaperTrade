namespace MasterData.Functions;

public sealed class MasterDataSettings
{
    public required string ConnectionString { get; init; }
    public required string DatabaseName { get; init; }
    public required string IndicesUrl { get; init; }
    public required string FoStocksUrl { get; init; }
    public required string CurrencyUrl { get; init; }
    public required string LotSizesUrl { get; init; }
    public required string EquityListUrl { get; init; }

    public bool IsCosmos => ConnectionString.Contains(".cosmos.azure.com", StringComparison.OrdinalIgnoreCase);

    public static MasterDataSettings FromEnvironment()
    {
        return new MasterDataSettings
        {
            ConnectionString = Read("MASTERDATA_DBCONNECTIONSTRING", required: true),
            DatabaseName = Read("MASTERDATA_DBNAME", fallback: "papertrade_master"),
            IndicesUrl = Read("NSE_INDICES_LIST_API", fallback: "https://www.nseindia.com/api/allIndices"),
            FoStocksUrl = Read("NSE_EQUITIES_FUTURES_LIST_API", fallback: "https://www.nseindia.com/api/master-quote"),
            CurrencyUrl = Read("NSE_CURRENCY_FUTURES_LIST_API2", fallback: "https://www.nseindia.com/api/refrates?index=currencyspotrates"),
            LotSizesUrl = Read("NSE_MKT_LOTS", fallback: "https://nsearchives.nseindia.com/content/fo/fo_mktlots.csv"),
            EquityListUrl = Read("NSE_EQUITY_LIST_CSV", fallback: "https://nsearchives.nseindia.com/content/equities/EQUITY_L.csv"),
        };
    }

    private static string Read(string name, string fallback = "", bool required = false)
    {
        var value = (Environment.GetEnvironmentVariable(name) ?? string.Empty).Trim();
        if (value.Length > 0)
        {
            return value;
        }
        if (required)
        {
            throw new InvalidOperationException($"App setting {name} is not set.");
        }
        return fallback;
    }
}
