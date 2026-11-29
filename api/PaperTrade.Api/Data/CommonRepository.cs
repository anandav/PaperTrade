using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Config;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Data;

public static class Filters
{
    public static FilterDefinition<BsonDocument> Active => Builders<BsonDocument>.Filter.Ne("isactive", false);

    public static FilterDefinition<BsonDocument> Id(ObjectId id) => Builders<BsonDocument>.Filter.Eq("_id", id);

    public static FilterDefinition<BsonDocument> Owner(ObjectId userId) => Builders<BsonDocument>.Filter.Eq("userId", userId);

    public static FilterDefinition<BsonDocument> OwnedActive(ObjectId id, ObjectId userId) =>
        Builders<BsonDocument>.Filter.And(Id(id), Owner(userId), Active);
}

public sealed class CommonRepository(MongoContext db, AppConfig config)
{
    public async Task<BsonDocument?> GetPortfolioByIdAsync(BsonValue id, ObjectId userId, CancellationToken ct = default)
    {
        var filter = Filters.OwnedActive(MongooseCast.CastId(id, "_id"), userId);
        var doc = await db.Portfolios.Find(filter).FirstOrDefaultAsync(ct);
        return doc is null ? null : Hydrator.Hydrate(doc, Schemas.Portfolio);
    }

    public async Task<BsonDocument?> GetStrategyByIdAsync(BsonValue id, ObjectId userId, CancellationToken ct = default)
    {
        var filter = Filters.OwnedActive(MongooseCast.CastId(id, "_id"), userId);
        var doc = await db.Strategies.Find(filter).FirstOrDefaultAsync(ct);
        return doc is null ? null : Hydrator.Hydrate(doc, Schemas.Strategy);
    }

    public async Task<BsonDocument?> GetTradeByIdAsync(BsonValue id, ObjectId userId, CancellationToken ct = default)
    {
        var f = Builders<BsonDocument>.Filter;
        var filter = f.And(f.Eq("trades._id", MongooseCast.CastId(id, "trades._id")), Filters.Owner(userId), Filters.Active);
        var doc = await db.Strategies.Find(filter).FirstOrDefaultAsync(ct);
        return doc is null ? null : Hydrator.Hydrate(doc, Schemas.Strategy);
    }

    public async Task<UpdateResult?> DeactivateStrategyUsingPortfolioIdAsync(BsonValue? portfolioId, ObjectId? userId, CancellationToken ct = default)
    {
        if (portfolioId is null || portfolioId.IsBsonNull || config.EnableDemo)
        {
            return null;
        }
        var f = Builders<BsonDocument>.Filter;
        var filter = f.And(f.Eq("portfolio", MongooseCast.CastId(portfolioId, "portfolio")), Filters.Active);
        if (userId is { } owner)
        {
            filter = f.And(filter, Filters.Owner(owner));
        }
        var update = Builders<BsonDocument>.Update.Set("isactive", false).Set("modifiedon", Schemas.TruncateToMilliseconds(DateTime.UtcNow));
        return await db.Strategies.UpdateManyAsync(filter, update, cancellationToken: ct);
    }

    public static async Task<BsonDocument> InsertAsync(IMongoCollection<BsonDocument> collection, DocumentSchema schema, BsonDocument input, CancellationToken ct = default)
    {
        var doc = WriteCaster.ForInsert(input, schema);
        doc["__v"] = 0;
        await collection.InsertOneAsync(doc, cancellationToken: ct);
        return doc;
    }
}
