using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Schema;
using PaperTrade.Api.DataProviders;
using static PaperTrade.Api.Endpoints.EndpointHelpers;

namespace PaperTrade.Api.Endpoints;

public static class SplitPlanEndpoints
{
    public const int MaxQuotes = 50;
    public const int QuoteBatch = 4;

    private static readonly string[] AllocationModes = ["equal", "profit_desc", "profit_asc"];

    public static void MapSplitPlanEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/splitplan");
        group.MapMethods("/", GetMethods, List);
        group.MapPost("/save", Save);
        group.MapPost("/delete", Delete);
        group.MapPost("/quotes", Quotes);
    }

    public static BsonArray SanitizeItems(BsonValue? items, int limit)
    {
        var result = new BsonArray();
        if (items is not BsonArray array)
        {
            return result;
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array)
        {
            var symbol = Symbols.Normalize(Js.Truthy(item) ? JsonBody.Get(item, "symbol") : item);
            if (!Symbols.Pattern().IsMatch(symbol) || !seen.Add(symbol))
            {
                continue;
            }
            result.Add(new BsonDocument
            {
                ["symbol"] = symbol,
                ["price"] = Js.Number(Symbols.PositiveOrZero(JsonBody.Get(item, "price"))),
                ["lasttradedprice"] = Js.Number(Symbols.PositiveOrZero(JsonBody.Get(item, "lasttradedprice"))),
                ["holdqty"] = Js.Number(Math.Floor(Symbols.PositiveOrZero(JsonBody.Get(item, "holdqty")))),
                ["avgprice"] = Js.Number(Symbols.PositiveOrZero(JsonBody.Get(item, "avgprice"))),
                ["included"] = !(JsonBody.Get(item, "included") is { IsBoolean: true } included && !included.AsBoolean),
            });
        }
        if (result.Count > limit)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, $"A plan can have at most {limit} stocks.");
        }
        return result;
    }

    public static string CleanName(BsonValue? name)
    {
        var text = Js.Trim(Js.Truthy(name) ? Js.ToString(name) : "");
        if (text.Length > 80)
        {
            text = text[..80];
        }
        return text.Length == 0 ? "Untitled plan" : text;
    }

    private static Task<List<BsonDocument>> ListPlansAsync(MongoContext db, ObjectId userId, CancellationToken ct) =>
        FindHydratedAsync(
            db.SplitPlans,
            Schemas.SplitPlan,
            Builders<BsonDocument>.Filter.And(Filters.Owner(userId), Filters.Active),
            Builders<BsonDocument>.Sort.Descending("modifiedon"),
            ct);

    private static async Task<IResult> List(HttpContext context, MongoContext db) =>
        Json(ToArray(await ListPlansAsync(db, context.UserId(), context.RequestAborted)));

    private static async Task<IResult> Save(HttpContext context, MongoContext db, AppConfig config)
    {
        DenyInDemo(config, "Cant save split plan on demo mode.");
        var body = await JsonBody.ReadAsync(context.Request);
        var userId = context.UserId();
        var ct = context.RequestAborted;

        var cleanName = CleanName(JsonBody.Get(body, "name"));
        var cleanAmount = Js.ToNumber(JsonBody.Get(body, "amount"));
        if (!double.IsFinite(cleanAmount) || cleanAmount < 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Amount must be a positive number.");
        }
        var cleanItems = SanitizeItems(JsonBody.Get(body, "items"), Symbols.SplitPlanMaxItems(config));
        var useLeftover = !(JsonBody.Get(body, "useleftover") is { IsBoolean: true } leftover && !leftover.AsBoolean);
        var mode = JsonBody.Get(body, "allocationmode");
        var allocationMode = mode is { IsString: true } && AllocationModes.Contains(mode.AsString) ? mode.AsString : "equal";

        var id = JsonBody.Get(body, "_id");
        var now = Now();
        BsonDocument saved;
        if (Js.Truthy(id))
        {
            var stored = await FindOwnedActiveAsync(db.SplitPlans, id!, userId, ct)
                ?? throw new ApiException(StatusCodes.Status404NotFound, "Split plan not found or unauthorized.");
            var doc = TrackedDocument.FromStored(stored, Schemas.SplitPlan);
            doc.Set("name", cleanName, now);
            doc.Set("amount", Js.Number(cleanAmount), now);
            doc.Set("useleftover", useLeftover, now);
            doc.Set("allocationmode", allocationMode, now);
            doc.Set("items", cleanItems, now);
            doc.Set("modifiedon", new BsonDateTime(now), now);
            saved = await doc.SaveAsync(db.SplitPlans, ct);
        }
        else
        {
            var input = new BsonDocument
            {
                ["userId"] = userId,
                ["isactive"] = true,
                ["createdon"] = now,
                ["name"] = cleanName,
                ["amount"] = Js.Number(cleanAmount),
                ["useleftover"] = useLeftover,
                ["allocationmode"] = allocationMode,
                ["items"] = cleanItems,
                ["modifiedon"] = now,
            };
            saved = await CommonRepository.InsertAsync(db.SplitPlans, Schemas.SplitPlan, input, ct);
        }

        var plans = await ListPlansAsync(db, userId, ct);
        return Json(new BsonDocument { ["plan"] = saved, ["plans"] = ToArray(plans) });
    }

    private static async Task<IResult> Delete(HttpContext context, MongoContext db, AppConfig config)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        var pid = Js.Or(JsonBody.Get(body, "_id"), JsonBody.Get(body, "id"));
        if (!Js.Truthy(pid))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Split plan ID (_id) is required.");
        }
        DenyInDemo(config, "Cant delete split plan on demo mode.");

        var userId = context.UserId();
        var ct = context.RequestAborted;
        var stored = await FindOwnedActiveAsync(db.SplitPlans, pid!, userId, ct)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "Split plan not found or unauthorized.");
        var now = Now();
        var doc = TrackedDocument.FromStored(stored, Schemas.SplitPlan);
        doc.Set("isactive", false, now);
        doc.Set("modifiedon", new BsonDateTime(now), now);
        await doc.SaveAsync(db.SplitPlans, ct);

        return Json(new BsonDocument("plans", ToArray(await ListPlansAsync(db, userId, ct))));
    }

    private static async Task<IResult> Quotes(HttpContext context, AppConfig config, EquityQuotes equityQuotes)
    {
        if (!config.EnableDataApi)
        {
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Live prices are turned off on this server. Enter prices by hand.");
        }
        var body = await JsonBody.ReadAsync(context.Request);
        var raw = JsonBody.Get(body, "symbols") as BsonArray ?? [];
        var symbols = raw.Select(Symbols.Normalize).Distinct(StringComparer.Ordinal).Where(s => Symbols.Pattern().IsMatch(s)).ToList();
        if (symbols.Count == 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Send at least one valid NSE symbol.");
        }
        if (symbols.Count > MaxQuotes)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, $"Ask for at most {MaxQuotes} symbols at a time.");
        }
        var quotes = await equityQuotes.GetEquityQuotesAsync(symbols, QuoteBatch, context.RequestAborted);
        return Json(new BsonDocument
        {
            ["quotes"] = quotes,
            ["fetchedon"] = new BsonDateTime(Now()),
        });
    }
}
