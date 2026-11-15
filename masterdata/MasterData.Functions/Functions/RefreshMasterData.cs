using System.Net;
using MasterData.Functions.Models;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;
using Microsoft.Extensions.Logging;

namespace MasterData.Functions.Functions;

public sealed class RefreshMasterData(MasterDataRefresher refresher, ILogger<RefreshMasterData> logger)
{
    [Function("RefreshMasterData")]
    public async Task RunNightly([TimerTrigger("0 30 18 * * *")] TimerInfo timer, CancellationToken cancellationToken)
    {
        if (timer.IsPastDue)
        {
            logger.LogWarning("Nightly master data refresh is running late");
        }
        await refresher.RunAsync("timer", cancellationToken);
    }

    [Function("RefreshMasterDataNow")]
    public async Task<HttpResponseData> RunNow(
        [HttpTrigger(AuthorizationLevel.Function, "post")] HttpRequestData request,
        CancellationToken cancellationToken)
    {
        var run = await refresher.RunAsync("http", cancellationToken);
        if (run is null)
        {
            var busy = request.CreateResponse(HttpStatusCode.Conflict);
            await busy.WriteAsJsonAsync(new { message = "A master data refresh is already running." }, cancellationToken);
            return busy;
        }

        var response = request.CreateResponse(run.Ok ? HttpStatusCode.OK : HttpStatusCode.MultiStatus);
        await response.WriteAsJsonAsync(Summary(run), cancellationToken);
        return response;
    }

    private static object Summary(RefreshRun run) => new
    {
        ok = run.Ok,
        startedon = run.StartedOn,
        finishedon = run.FinishedOn,
        results = run.Results.Select(r => new
        {
            kind = r.Kind,
            ok = r.Ok,
            saved = r.Saved,
            count = r.Count,
            previouscount = r.PreviousCount,
            error = r.Error,
            ms = r.ElapsedMs,
        }),
    };
}
