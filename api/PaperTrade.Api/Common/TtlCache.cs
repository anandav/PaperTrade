using MongoDB.Bson;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Common;

public sealed class TtlCache(AppConfig config, TimeProvider? timeProvider = null)
{
    public const int DefaultSeconds = 60;

    private sealed record Entry(BsonValue Data, DateTimeOffset ExpiresAt);

    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private readonly Dictionary<string, Entry> store = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<BsonValue?>> inflight = new(StringComparer.Ordinal);
    private readonly object gate = new();

    private TimeSpan Ttl => TimeSpan.FromSeconds(config.CacheDuration > 0 ? config.CacheDuration : DefaultSeconds);

    public Task<BsonValue?> GetOrFetchAsync(string key, Func<Task<BsonValue?>> fetcher)
    {
        TaskCompletionSource<BsonValue?> tcs;
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (store.TryGetValue(key, out var hit) && hit.ExpiresAt > now)
            {
                return Task.FromResult<BsonValue?>(hit.Data);
            }
            if (inflight.TryGetValue(key, out var pending))
            {
                return pending;
            }
            tcs = new TaskCompletionSource<BsonValue?>(TaskCreationOptions.RunContinuationsAsynchronously);
            inflight[key] = tcs.Task;
        }

        _ = RunFetchAsync(key, fetcher, tcs);
        return tcs.Task;
    }

    private async Task RunFetchAsync(string key, Func<Task<BsonValue?>> fetcher, TaskCompletionSource<BsonValue?> tcs)
    {
        try
        {
            var data = await fetcher();
            lock (gate)
            {
                if (data is not null && !data.IsBsonNull && !data.IsBsonUndefined)
                {
                    store[key] = new Entry(data, clock.GetUtcNow() + Ttl);
                }
                inflight.Remove(key);
            }
            tcs.SetResult(data);
        }
        catch (OperationCanceledException oce)
        {
            lock (gate)
            {
                inflight.Remove(key);
            }
            tcs.SetCanceled(oce.CancellationToken);
        }
        catch (Exception ex)
        {
            lock (gate)
            {
                inflight.Remove(key);
            }
            tcs.SetException(ex);
        }
    }
}
