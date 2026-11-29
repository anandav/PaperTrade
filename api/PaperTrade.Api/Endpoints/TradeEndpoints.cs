using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Schema;
using static PaperTrade.Api.Endpoints.EndpointHelpers;

namespace PaperTrade.Api.Endpoints;

public static class TradeEndpoints
{
    private static readonly string[] TradeFields =
    [
        "symbol", "lotsize", "buyorsell", "tradetype", "quantity", "selectedstrike", "price", "lasttradedprice", "isexit",
        "partnerid", "note", "group", "strikepricemin", "strikepricemax", "strikepricestep", "order", "color",
    ];

    public static void MapTradeEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/trade");
        group.MapPost("/save", Save);
        group.MapPost("/delete", Delete);
    }

    public static BsonDocument BuildTrade(BsonValue body, DateTime now)
    {
        var input = new BsonDocument();
        foreach (var name in TradeFields)
        {
            if (JsonBody.Get(body, name) is { } value)
            {
                input[name] = value;
            }
        }
        input["createdon"] = now;
        input["modifiedon"] = now;
        return WriteCaster.ForInsertLenient(input, Schemas.Trade, now);
    }

    private static async Task<IResult> Save(HttpContext context, MongoContext db, AppConfig config, CommonRepository repository)
    {
        DenyInDemo(config, "Cant edit trade on demo mode.");
        var body = await JsonBody.ReadAsync(context.Request);
        var userId = context.UserId();
        var ct = context.RequestAborted;
        var now = Now();
        var trade = BuildTrade(body, now);
        var id = JsonBody.Get(body, "_id");
        var sid = JsonBody.Get(body, "sid");

        if (Js.Truthy(id))
        {
            var tradeId = MongooseCast.CastId(id!, "trades._id");
            trade["_id"] = tradeId;
            var f = Builders<BsonDocument>.Filter;
            var filter = f.And(f.Eq("trades._id", tradeId), Filters.Owner(userId), Filters.Active);
            var update = new BsonDocument("$set", new BsonDocument("trades.$", trade));
            var result = await db.Strategies.UpdateOneAsync(filter, update, cancellationToken: ct);
            if (result.MatchedCount == 0)
            {
                throw new ApiException(StatusCodes.Status404NotFound, "Trade not found or unauthorized.");
            }
            var strategy = await repository.GetTradeByIdAsync(id!, userId, ct);
            return Json(strategy is null ? BsonNull.Value : strategy);
        }

        if (Js.Truthy(sid))
        {
            var stored = await FindOwnedActiveAsync(db.Strategies, sid!, userId, ct)
                ?? throw new ApiException(StatusCodes.Status404NotFound, "Strategy not found or unauthorized.");
            var doc = TrackedDocument.FromStored(stored, Schemas.Strategy);
            doc.Push("trades", trade);
            return Json(await doc.SaveAsync(db.Strategies, ct));
        }

        throw new ApiException(StatusCodes.Status400BadRequest, "Strategy ID (sid) or Trade ID (_id) is required.");
    }

    private static async Task<IResult> Delete(HttpContext context, MongoContext db, AppConfig config)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        var tid = JsonBody.Get(body, "tid");
        if (!Js.Truthy(tid))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Trade ID (tid) is required.");
        }
        DenyInDemo(config, "Cant delete trade on demo mode.");

        var tradeId = MongooseCast.CastId(tid!, "trades._id");
        var f = Builders<BsonDocument>.Filter;
        var filter = f.And(f.Eq("trades._id", tradeId), Filters.Owner(context.UserId()), Filters.Active);
        var update = new BsonDocument("$pull", new BsonDocument("trades", new BsonDocument("_id", tradeId)));
        var result = await db.Strategies.UpdateOneAsync(filter, update, cancellationToken: context.RequestAborted);
        if (result.MatchedCount == 0)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Trade not found or unauthorized.");
        }
        return Message("Trade deleted successfully.");
    }
}
