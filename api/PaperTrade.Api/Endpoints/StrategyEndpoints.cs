using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Schema;
using static PaperTrade.Api.Endpoints.EndpointHelpers;

namespace PaperTrade.Api.Endpoints;

public static partial class StrategyEndpoints
{
    private static readonly string[] DataFields =
        ["name", "description", "symbol", "symboltype", "lotsize", "expiry", "strikepricestep", "isarchive", "hidechart", "ismultiplesymbol", "portfolio"];

    [System.Text.RegularExpressions.GeneratedRegex("^[0-9a-fA-F]{24}\\z")]
    private static partial System.Text.RegularExpressions.Regex HexObjectId();

    public static void MapStrategyEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/strategy");
        group.MapPost("/findusingportfolioid", FindUsingPortfolioId);
        group.MapPost("/save", Save);
        group.MapPost("/delete", Delete);
    }

    private static async Task<IResult> FindUsingPortfolioId(HttpContext context, MongoContext db)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        var fieldName = JsonBody.Get(body, "fieldName");
        var fieldValue = JsonBody.Get(body, "fieldValue");
        var userId = context.UserId();
        var ct = context.RequestAborted;

        if (Js.Truthy(fieldName) && Js.Truthy(fieldValue))
        {
            var text = Js.ToString(fieldValue);
            if (!HexObjectId().IsMatch(text))
            {
                throw new InvalidOperationException("input must be a 24 character hex string, 12 byte Uint8Array, or an integer");
            }
            var match = new BsonDocument
            {
                [Js.ToString(fieldName)] = ObjectId.Parse(text),
            };
            match["userId"] = userId;
            match["isactive"] = new BsonDocument("$ne", false);
            var pipeline = new[]
            {
                new BsonDocument("$match", match),
                new BsonDocument("$sort", new BsonDocument { ["createdon"] = -1, ["trades.order"] = -1 }),
            };
            var raw = await db.Strategies.Aggregate<BsonDocument>(pipeline, cancellationToken: ct).ToListAsync(ct);
            return Json(ToArray(raw));
        }

        var filter = Builders<BsonDocument>.Filter.And(Filters.Owner(userId), Filters.Active);
        var result = await FindHydratedAsync(db.Strategies, Schemas.Strategy, filter, null, ct);
        return Json(ToArray(result));
    }

    private static async Task<IResult> Save(HttpContext context, MongoContext db, AppConfig config)
    {
        DenyInDemo(config, "Cant edit strategy on demo mode.");
        var body = await JsonBody.ReadAsync(context.Request);
        var userId = context.UserId();
        var ct = context.RequestAborted;
        var now = Now();

        var data = new BsonDocument();
        foreach (var name in DataFields)
        {
            if (JsonBody.Get(body, name) is { } value)
            {
                data[name] = value;
            }
        }
        data["modifiedon"] = now;
        if (JsonBody.Get(body, "trades") is BsonArray trades)
        {
            data["trades"] = new BsonArray(trades.Select(WithTradeId));
        }

        var id = JsonBody.Get(body, "_id");
        if (Js.Truthy(id))
        {
            var filter = Filters.OwnedActive(MongooseCast.CastId(id!, "_id"), userId);
            var set = WriteCaster.ForSet(data, Schemas.Strategy, now);
            var result = await db.Strategies.UpdateOneAsync(filter, new BsonDocument("$set", set), cancellationToken: ct);
            if (result.MatchedCount == 0)
            {
                throw new ApiException(StatusCodes.Status404NotFound, "Strategy not found or unauthorized.");
            }
            var response = data.DeepClone().AsBsonDocument;
            response["_id"] = id;
            response["userId"] = userId;
            return Json(response);
        }

        data["createdon"] = now;
        data["userId"] = userId;
        data["isactive"] = true;
        var saved = await CommonRepository.InsertAsync(db.Strategies, Schemas.Strategy, data, ct);
        return Json(saved, StatusCodes.Status201Created);
    }

    private static BsonValue WithTradeId(BsonValue trade)
    {
        if (Js.Truthy(trade) && Js.Truthy(JsonBody.Get(trade, "_id")))
        {
            return trade;
        }
        var copy = new BsonDocument();
        switch (trade)
        {
            case BsonDocument doc:
                copy.AddRange(doc.DeepClone().AsBsonDocument);
                break;
            case BsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    copy[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = array[i];
                }
                break;
            case BsonString text:
                for (var i = 0; i < text.Value.Length; i++)
                {
                    copy[i.ToString(System.Globalization.CultureInfo.InvariantCulture)] = text.Value[i].ToString();
                }
                break;
        }
        copy["_id"] = ObjectId.GenerateNewId();
        return copy;
    }

    private static async Task<IResult> Delete(HttpContext context, MongoContext db, AppConfig config)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        var id = JsonBody.Get(body, "_id");
        if (!Js.Truthy(id))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Strategy ID (_id) is required.");
        }
        DenyInDemo(config, "Cant delete strategy on demo mode.");

        var filter = Filters.OwnedActive(MongooseCast.CastId(id!, "_id"), context.UserId());
        var update = Builders<BsonDocument>.Update.Set("isactive", false).Set("modifiedon", Now());
        var result = await db.Strategies.UpdateOneAsync(filter, update, cancellationToken: context.RequestAborted);
        if (result.MatchedCount == 0)
        {
            throw new ApiException(StatusCodes.Status404NotFound, "Strategy not found or unauthorized.");
        }
        return Message("Strategy deactivated successfully.");
    }
}
