using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Auth;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Schema;
using static PaperTrade.Api.Endpoints.EndpointHelpers;

namespace PaperTrade.Api.Endpoints;

public static class PortfolioEndpoints
{
    private static readonly string[] FindableFields = ["_id", "name", "exchange"];
    private static readonly string[] EditableFields = ["name", "exchange", "openingbalance", "description"];

    private static SortDefinition<BsonDocument> ByModifiedDesc => Builders<BsonDocument>.Sort.Descending("modifiedon");
    private static SortDefinition<BsonDocument> ByOrderAsc => Builders<BsonDocument>.Sort.Ascending("order");
    private static SortDefinition<BsonDocument> ByOrderDesc => Builders<BsonDocument>.Sort.Descending("order");

    public static void MapPortfolioEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/portfolio");
        group.MapMethods("/", GetMethods, List);
        group.MapPost("/find", Find);
        group.MapPost("/save", Save);
        group.MapPost("/saveall", SaveAll);
        group.MapPost("/delete", Delete);
    }

    private static FilterDefinition<BsonDocument> OwnedActive(ObjectId userId) =>
        Builders<BsonDocument>.Filter.And(Filters.Owner(userId), Filters.Active);

    private static async Task<IResult> List(HttpContext context, MongoContext db)
    {
        var data = await FindHydratedAsync(db.Portfolios, Schemas.Portfolio, OwnedActive(context.UserId()), ByModifiedDesc, context.RequestAborted);
        return Json(ToArray(data));
    }

    private static async Task<IResult> Find(HttpContext context, MongoContext db)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        var fieldName = JsonBody.Get(body, "fieldName");
        var fieldValue = JsonBody.Get(body, "fieldValue");
        var filter = OwnedActive(context.UserId());
        if (Js.Truthy(fieldName) && Js.Truthy(fieldValue) && fieldName!.IsString && fieldValue!.IsString && FindableFields.Contains(fieldName.AsString))
        {
            var name = fieldName.AsString;
            BsonValue value = name == "_id" ? new BsonObjectId(MongooseCast.CastId(fieldValue, "_id")) : fieldValue;
            filter = Builders<BsonDocument>.Filter.And(filter, Builders<BsonDocument>.Filter.Eq(name, value));
        }
        var result = await FindHydratedAsync(db.Portfolios, Schemas.Portfolio, filter, ByOrderDesc, context.RequestAborted);
        return Json(ToArray(result));
    }

    private static async Task<IResult> Save(HttpContext context, MongoContext db, AppConfig config)
    {
        DenyInDemo(config, "Cant edit portfolio on demo mode.");
        var body = await JsonBody.ReadAsync(context.Request);
        var userId = context.UserId();
        var ct = context.RequestAborted;
        var id = JsonBody.Get(body, "_id");
        var now = Now();

        BsonDocument result;
        if (Js.Truthy(id))
        {
            var stored = await FindOwnedActiveAsync(db.Portfolios, id!, userId, ct)
                ?? throw new ApiException(StatusCodes.Status404NotFound, "Portfolio not found or unauthorized.");
            var doc = TrackedDocument.FromStored(stored, Schemas.Portfolio);
            foreach (var name in EditableFields)
            {
                doc.Set(name, JsonBody.Get(body, name), now);
            }
            doc.Set("modifiedon", new BsonDateTime(now), now);
            result = await doc.SaveAsync(db.Portfolios, ct);
        }
        else
        {
            var input = new BsonDocument();
            foreach (var name in EditableFields)
            {
                if (JsonBody.Get(body, name) is { } value)
                {
                    input[name] = value;
                }
            }
            input["userId"] = userId;
            input["isactive"] = true;
            input["createdon"] = now;
            result = await CommonRepository.InsertAsync(db.Portfolios, Schemas.Portfolio, input, ct);
        }

        if (Js.Truthy(JsonBody.Get(body, "updateui")))
        {
            var all = await FindHydratedAsync(db.Portfolios, Schemas.Portfolio, OwnedActive(userId), ByOrderAsc, ct);
            return Json(ToArray(all));
        }
        return Json(result);
    }

    private static async Task<IResult> SaveAll(HttpContext context, MongoContext db, AppConfig config)
    {
        DenyInDemo(config, "Cant save all portfolios in demo mode.");
        var body = await JsonBody.ReadAsync(context.Request);
        if (body is not BsonArray items)
        {
            throw new InvalidOperationException("req.body is not iterable");
        }
        var userId = context.UserId();
        var ct = context.RequestAborted;
        foreach (var item in items)
        {
            if (item.IsBsonNull)
            {
                throw new InvalidOperationException("Cannot read properties of null (reading '_id')");
            }
            var id = JsonBody.Get(item, "_id");
            if (id is null || id.IsBsonNull)
            {
                continue;
            }
            var stored = await FindOwnedActiveAsync(db.Portfolios, id, userId, ct);
            if (stored is null)
            {
                continue;
            }
            var now = Now();
            var doc = TrackedDocument.FromStored(stored, Schemas.Portfolio);
            foreach (var name in EditableFields.Append("order"))
            {
                doc.Set(name, JsonBody.Get(item, name), now);
            }
            doc.Set("modifiedon", new BsonDateTime(now), now);
            await doc.SaveAsync(db.Portfolios, ct);
        }
        var all = await FindHydratedAsync(db.Portfolios, Schemas.Portfolio, OwnedActive(userId), ByOrderAsc, ct);
        return Json(ToArray(all));
    }

    private static async Task<IResult> Delete(HttpContext context, MongoContext db, AppConfig config, CommonRepository repository)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        var pid = Js.Or(JsonBody.Get(body, "_id"), JsonBody.Get(body, "id"));
        if (!Js.Truthy(pid))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Portfolio ID (_id) is required.");
        }
        DenyInDemo(config, "Cant delete portfolio on demo mode.");

        var userId = context.UserId();
        var ct = context.RequestAborted;
        var stored = await FindOwnedActiveAsync(db.Portfolios, pid!, userId, ct)
            ?? throw new ApiException(StatusCodes.Status404NotFound, "Portfolio not found or unauthorized.");

        await repository.DeactivateStrategyUsingPortfolioIdAsync(pid, userId, ct);
        var now = Now();
        var doc = TrackedDocument.FromStored(stored, Schemas.Portfolio);
        doc.Set("isactive", false, now);
        doc.Set("modifiedon", new BsonDateTime(now), now);
        await doc.SaveAsync(db.Portfolios, ct);

        return Message("Portfolio and related strategies deactivated successfully.");
    }
}
