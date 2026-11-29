using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Endpoints;

public static class EndpointHelpers
{
    public static readonly string[] GetMethods = ["GET", "HEAD"];

    public static IResult Json(BsonValue value, int statusCode = StatusCodes.Status200OK) =>
        Results.Json(value, JsonDefaults.Options, statusCode: statusCode);

    public static IResult Message(string message) => Json(new BsonDocument("message", message));

    public static void DenyInDemo(AppConfig config, string message)
    {
        if (config.EnableDemo)
        {
            throw new ApiException(StatusCodes.Status401Unauthorized, message);
        }
    }

    public static DateTime Now() => Schemas.TruncateToMilliseconds(DateTime.UtcNow);

    public static async Task<List<BsonDocument>> FindHydratedAsync(
        IMongoCollection<BsonDocument> collection,
        DocumentSchema schema,
        FilterDefinition<BsonDocument> filter,
        SortDefinition<BsonDocument>? sort,
        CancellationToken ct)
    {
        var find = collection.Find(filter);
        if (sort is not null)
        {
            find = find.Sort(sort);
        }
        return Hydrator.HydrateAll(await find.ToListAsync(ct), schema);
    }

    public static async Task<BsonDocument?> FindOwnedActiveAsync(
        IMongoCollection<BsonDocument> collection,
        BsonValue id,
        ObjectId userId,
        CancellationToken ct) =>
        await collection.Find(Filters.OwnedActive(MongooseCast.CastId(id, "_id"), userId)).FirstOrDefaultAsync(ct);

    public static BsonArray ToArray(IEnumerable<BsonDocument> docs) => new(docs);
}
