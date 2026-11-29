using System.Text.RegularExpressions;
using MongoDB.Bson;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Common;

public static partial class Symbols
{
    public const int DefaultSplitPlanMaxItems = 32;
    public const int DefaultBasketMaxSymbols = 200;

    [GeneratedRegex(@"^[A-Z0-9&_.-]{1,20}\z")]
    public static partial Regex Pattern();

    [GeneratedRegex(@"^(NSE|BSE):")]
    private static partial Regex ExchangePrefix();

    [GeneratedRegex(@"\.(NS|BO)\z")]
    private static partial Regex ExchangeSuffix();

    [GeneratedRegex(@"-(EQ|BE|BZ|SM|ST)\z")]
    private static partial Regex SeriesSuffix();

    public static string Normalize(BsonValue? value)
    {
        var text = Js.Truthy(value) ? Js.ToString(value) : "";
        text = Js.ToUpperCase(Js.Trim(text));
        text = ExchangePrefix().Replace(text, "", 1);
        text = ExchangeSuffix().Replace(text, "", 1);
        return SeriesSuffix().Replace(text, "", 1);
    }

    public static double PositiveOrZero(BsonValue? value)
    {
        var n = Js.ToNumber(value);
        return double.IsFinite(n) && n > 0 ? n : 0;
    }

    public static int SplitPlanMaxItems(AppConfig config) =>
        config.SplitPlanMaxItems > 0 ? config.SplitPlanMaxItems : DefaultSplitPlanMaxItems;

    public static int BasketMaxSymbols(AppConfig config) =>
        config.BasketMaxSymbols > 0 ? config.BasketMaxSymbols : DefaultBasketMaxSymbols;
}
