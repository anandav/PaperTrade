using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Data;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Auth;

public sealed class DuplicateUserKeyException(Exception? inner = null)
    : Exception("E11000 duplicate key error", inner);

public interface IAuthUserStore
{
    Task<BsonDocument?> FindBySsoIdAsync(string ssoId, CancellationToken cancellationToken);
    Task<BsonDocument?> FindByEmailAsync(string email, CancellationToken cancellationToken);
    Task<BsonDocument?> FindByIdAsync(ObjectId id, CancellationToken cancellationToken);
    Task<BsonDocument> InsertAsync(BsonDocument input, CancellationToken cancellationToken);
    Task<BsonDocument> SaveAsync(TrackedDocument doc, CancellationToken cancellationToken);
}

public sealed class MongoAuthUserStore(MongoContext db) : IAuthUserStore
{
    public async Task<BsonDocument?> FindBySsoIdAsync(string ssoId, CancellationToken cancellationToken) =>
        await db.Users.Find(Builders<BsonDocument>.Filter.Eq("ssoId", ssoId)).FirstOrDefaultAsync(cancellationToken);

    public async Task<BsonDocument?> FindByEmailAsync(string email, CancellationToken cancellationToken) =>
        await db.Users.Find(Builders<BsonDocument>.Filter.Eq("email", email)).FirstOrDefaultAsync(cancellationToken);

    public async Task<BsonDocument?> FindByIdAsync(ObjectId id, CancellationToken cancellationToken) =>
        await db.Users.Find(Filters.Id(id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<BsonDocument> InsertAsync(BsonDocument input, CancellationToken cancellationToken)
    {
        try
        {
            return await CommonRepository.InsertAsync(db.Users, Schemas.User, input, cancellationToken);
        }
        catch (MongoWriteException ex) when (ex.WriteError?.Category == ServerErrorCategory.DuplicateKey)
        {
            throw new DuplicateUserKeyException(ex);
        }
    }

    public Task<BsonDocument> SaveAsync(TrackedDocument doc, CancellationToken cancellationToken) =>
        doc.SaveAsync(db.Users, cancellationToken);
}
