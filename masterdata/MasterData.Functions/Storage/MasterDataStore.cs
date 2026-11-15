using MasterData.Functions.Models;
using MongoDB.Driver;

namespace MasterData.Functions.Storage;

public sealed class MasterDataStore
{
    private static readonly TimeSpan RunHistory = TimeSpan.FromDays(90);

    private readonly MasterDataSettings _settings;
    private readonly IMongoCollection<Dataset> _datasets;
    private readonly IMongoCollection<RefreshRun> _runs;
    private readonly SemaphoreSlim _indexLock = new(1, 1);
    private bool _indexesReady;

    public MasterDataStore(IMongoClient client, MasterDataSettings settings)
    {
        _settings = settings;
        var database = client.GetDatabase(settings.DatabaseName);
        _datasets = database.GetCollection<Dataset>("datasets");
        _runs = database.GetCollection<RefreshRun>("runs");
    }

    public async Task<Dataset?> GetAsync(string id, CancellationToken cancellationToken)
    {
        return await _datasets.Find(d => d.Id == id).FirstOrDefaultAsync(cancellationToken);
    }

    public Task SaveAsync(Dataset dataset, CancellationToken cancellationToken)
    {
        return _datasets.ReplaceOneAsync(d => d.Id == dataset.Id, dataset, new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }

    public async Task SaveRunAsync(RefreshRun run, CancellationToken cancellationToken)
    {
        await EnsureIndexesAsync(cancellationToken);
        await _runs.InsertOneAsync(run, cancellationToken: cancellationToken);
    }

    private async Task EnsureIndexesAsync(CancellationToken cancellationToken)
    {
        if (_indexesReady)
        {
            return;
        }
        await _indexLock.WaitAsync(cancellationToken);
        try
        {
            if (_indexesReady)
            {
                return;
            }
            var field = _settings.IsCosmos ? "_ts" : "startedon";
            var keys = Builders<RefreshRun>.IndexKeys.Ascending(field);
            var options = new CreateIndexOptions { ExpireAfter = RunHistory, Name = "runs_ttl" };
            await _runs.Indexes.CreateOneAsync(new CreateIndexModel<RefreshRun>(keys, options), cancellationToken: cancellationToken);
            _indexesReady = true;
        }
        finally
        {
            _indexLock.Release();
        }
    }
}
