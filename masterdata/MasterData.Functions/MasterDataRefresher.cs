using System.Diagnostics;
using MasterData.Functions.Models;
using MasterData.Functions.Nse;
using MasterData.Functions.Storage;
using Microsoft.Extensions.Logging;

namespace MasterData.Functions;

public sealed class MasterDataRefresher(Sources sources, MasterDataStore store, ILogger<MasterDataRefresher> logger)
{
    public const string Exchange = "NSE";
    private const double MinimumShareOfPrevious = 0.5;
    private static readonly SemaphoreSlim RunLock = new(1, 1);

    public async Task<RefreshRun?> RunAsync(string trigger, CancellationToken cancellationToken)
    {
        if (!await RunLock.WaitAsync(0, cancellationToken))
        {
            logger.LogWarning("Master data refresh skipped: a run is already in progress");
            return null;
        }
        try
        {
            var run = new RefreshRun { Trigger = trigger, StartedOn = DateTime.UtcNow };
            logger.LogInformation("Master data refresh started ({Trigger})", trigger);
            foreach (var kind in DatasetKind.All)
            {
                run.Results.Add(await RefreshOneAsync(kind, cancellationToken));
            }
            run.FinishedOn = DateTime.UtcNow;
            run.Ok = run.Results.All(r => r.Ok);
            try
            {
                await store.SaveRunAsync(run, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning("Master data run log not saved: {Error}", ex.Message);
            }
            logger.LogInformation(
                "Master data refresh finished: {Saved} of {Total} datasets saved in {Seconds:0.0} s",
                run.Results.Count(r => r.Saved),
                run.Results.Count,
                (run.FinishedOn - run.StartedOn).TotalSeconds);
            return run;
        }
        finally
        {
            RunLock.Release();
        }
    }

    private async Task<DatasetResult> RefreshOneAsync(string kind, CancellationToken cancellationToken)
    {
        var result = new DatasetResult { Kind = kind };
        var timer = Stopwatch.StartNew();
        var id = DatasetKind.IdFor(Exchange, kind);
        try
        {
            var previous = await store.GetAsync(id, cancellationToken);
            result.PreviousCount = previous?.Count ?? 0;

            var fetched = await sources.FetchAsync(kind, cancellationToken);
            result.Count = fetched.Count;

            if (fetched.Count == 0)
            {
                result.Error = "Fetched 0 rows. Kept the stored copy.";
            }
            else if (result.PreviousCount > 0 && fetched.Count < result.PreviousCount * MinimumShareOfPrevious)
            {
                result.Error = $"Fetched {fetched.Count} rows, less than half of the stored {result.PreviousCount}. Kept the stored copy.";
            }
            else
            {
                await store.SaveAsync(new Dataset
                {
                    Id = id,
                    Exchange = Exchange,
                    Kind = kind,
                    Data = fetched.Data,
                    Count = fetched.Count,
                    FetchedOn = DateTime.UtcNow,
                    Source = fetched.Source,
                    Version = (previous?.Version ?? 0) + 1,
                }, cancellationToken);
                result.Saved = true;
                result.Ok = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            result.Error = ex.Message;
        }

        result.ElapsedMs = timer.ElapsedMilliseconds;
        if (result.Ok)
        {
            logger.LogInformation("Dataset {Kind} saved: {Count} rows (was {Previous})", kind, result.Count, result.PreviousCount);
        }
        else
        {
            logger.LogWarning("Dataset {Kind} not saved: {Error}", kind, result.Error);
        }
        return result;
    }
}
