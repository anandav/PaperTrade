using MongoDB.Bson;

namespace PaperTrade.Api.Data.Schema;

public static class Schemas
{
    private static Field Str(string name) => new(name, FieldType.String);
    private static Field Num(string name) => new(name, FieldType.Number);
    private static Field Bool(string name) => new(name, FieldType.Boolean);
    private static Field Oid(string name) => new(name, FieldType.ObjectId);
    private static Field Mixed(string name) => new(name, FieldType.Mixed);
    private static Field Date(string name, DateDefault dateDefault) => new(name, FieldType.Date) { DateDefault = dateDefault };

    public static readonly DocumentSchema User = new(
        "User",
        Str("email") with { Required = true, Trim = true },
        Str("username") with { Required = true, Trim = true },
        Str("password") with { RequiredUnless = "ssoId" },
        Str("ssoId"),
        Str("firstName") with { Trim = true },
        Str("lastName") with { Trim = true },
        Str("status") with { Enum = ["active", "inactive"], Default = "active" });

    public static readonly DocumentSchema Portfolio = new(
        "Portfolio",
        Str("name"),
        Str("exchange"),
        Num("openingbalance"),
        Str("description"),
        Num("order"),
        Bool("isactive") with { Default = true },
        Oid("userId") with { Required = true },
        Date("createdon", DateDefault.LoadTime),
        Date("modifiedon", DateDefault.LoadTime));

    public static readonly DocumentSchema Trade = new(
        "Trade",
        Str("symbol"),
        Num("lotsize"),
        Mixed("buyorsell"),
        Mixed("tradetype"),
        Num("quantity"),
        Num("selectedstrike"),
        Num("price"),
        Num("lasttradedprice"),
        Bool("isexit") with { Default = false },
        Oid("partnerid"),
        Str("note"),
        Str("group"),
        Num("order"),
        Str("color"),
        Date("createdon", DateDefault.LoadTime),
        Date("modifiedon", DateDefault.LoadTime),
        Num("strikepricemin") with { Default = 0 },
        Num("strikepricemax") with { Default = 0 },
        Num("strikepricestep") with { Default = 0 });

    public static readonly DocumentSchema Strategy = new(
        "Strategy",
        Str("name"),
        Str("description"),
        Str("symbol"),
        Str("symboltype"),
        Num("lotsize"),
        Str("expiry"),
        Num("strikepricestep"),
        Bool("ismultiplesymbol") with { Default = false },
        Bool("hidechart") with { Default = true },
        Bool("isarchive") with { Default = false },
        Bool("isactive") with { Default = true },
        Date("createdon", DateDefault.LoadTime),
        Date("modifiedon", DateDefault.LoadTime),
        Oid("userId") with { Required = true },
        new Field("trades", FieldType.DocumentArray) { Items = Trade },
        Oid("portfolio"));

    public static readonly DocumentSchema SplitPlanItem = new(
        "SplitPlanItem",
        Str("symbol") with { Required = true },
        Num("price") with { Default = 0 },
        Num("lasttradedprice") with { Default = 0 },
        Num("holdqty") with { Default = 0 },
        Num("avgprice") with { Default = 0 },
        Bool("included") with { Default = true });

    public static readonly DocumentSchema SplitPlan = new(
        "SplitPlan",
        Str("name"),
        Num("amount") with { Default = 0 },
        Bool("useleftover") with { Default = true },
        Str("allocationmode") with { Enum = ["equal", "profit_desc", "profit_asc"], Default = "equal" },
        new Field("items", FieldType.DocumentArray) { Items = SplitPlanItem },
        Bool("isactive") with { Default = true },
        Oid("userId") with { Required = true },
        Date("createdon", DateDefault.Now),
        Date("modifiedon", DateDefault.Now));

    public static readonly DateTime LoadTime = TruncateToMilliseconds(DateTime.UtcNow);

    public static DateTime TruncateToMilliseconds(DateTime value) =>
        new(value.Ticks - value.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);

    internal static BsonValue DefaultFor(Field field, DateTime now, bool forWrite) => field.Type switch
    {
        FieldType.DocumentArray => new BsonArray(),
        FieldType.Date when field.DateDefault == DateDefault.None => BsonNull.Value,
        FieldType.Date => new BsonDateTime(forWrite || field.DateDefault == DateDefault.Now ? now : LoadTime),
        _ => field.Default ?? BsonNull.Value,
    };

    internal static bool HasDefault(Field field) =>
        field.Type == FieldType.DocumentArray || field.Default is not null || field.DateDefault != DateDefault.None;
}
