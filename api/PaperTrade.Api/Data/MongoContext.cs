using MongoDB.Bson;
using MongoDB.Driver;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Data;

public sealed class MongoContext
{
    public MongoContext(AppConfig config)
    {
        var url = MongoUrl.Create(config.DbConnectionString);
        Client = new MongoClient(url);
        Database = Client.GetDatabase(string.IsNullOrEmpty(url.DatabaseName) ? "test" : url.DatabaseName);
        Users = Database.GetCollection<BsonDocument>("users");
        Portfolios = Database.GetCollection<BsonDocument>("portfolios");
        Strategies = Database.GetCollection<BsonDocument>("strategies");
        SplitPlans = Database.GetCollection<BsonDocument>("splitplans");
    }

    public IMongoClient Client { get; }
    public IMongoDatabase Database { get; }
    public IMongoCollection<BsonDocument> Users { get; }
    public IMongoCollection<BsonDocument> Portfolios { get; }
    public IMongoCollection<BsonDocument> Strategies { get; }
    public IMongoCollection<BsonDocument> SplitPlans { get; }

    public Task PingAsync(CancellationToken cancellationToken = default) =>
        Database.RunCommandAsync<BsonDocument>(new BsonDocument("ping", 1), cancellationToken: cancellationToken);
}

public sealed class MasterDataContext
{
    private readonly bool isConfigured;
    private readonly Lazy<IMongoCollection<BsonDocument>?> datasets;

    public MasterDataContext(AppConfig config)
    {
        isConfigured = !string.IsNullOrWhiteSpace(config.MasterDataDbConnectionString);
        datasets = new Lazy<IMongoCollection<BsonDocument>?>(() =>
        {
            if (!isConfigured)
            {
                return null;
            }
            var settings = MongoClientSettings.FromConnectionString(config.MasterDataDbConnectionString!.Trim());
            settings.ServerSelectionTimeout = TimeSpan.FromSeconds(10);
            settings.ConnectTimeout = TimeSpan.FromSeconds(10);
            return new MongoClient(settings).GetDatabase(ResolveDatabaseName(config)).GetCollection<BsonDocument>("datasets");
        });
    }

    public static string ResolveDatabaseName(AppConfig config) =>
        (string.IsNullOrEmpty(config.MasterDataDbName) ? "papertrade_master" : config.MasterDataDbName).Trim();

    public bool IsConfigured => isConfigured;

    public IMongoCollection<BsonDocument>? Datasets => datasets.Value;
}
