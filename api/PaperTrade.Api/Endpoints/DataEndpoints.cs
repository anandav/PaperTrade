using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.DataProviders;
using static PaperTrade.Api.Endpoints.EndpointHelpers;

namespace PaperTrade.Api.Endpoints;

public static class DataEndpoints
{
    public static BsonDocument ExchangeDetail() => new()
    {
        ["Action"] = new BsonDocument
        {
            ["list"] = 1,
            ["details"] = 2,
        },
        ["SymbolTypes"] = new BsonArray
        {
            new BsonDocument { ["name"] = "Equity", ["value"] = 1024 },
            new BsonDocument { ["name"] = "Indices", ["value"] = 2048 },
            new BsonDocument { ["name"] = "Currency", ["value"] = 4096 },
            new BsonDocument { ["name"] = "Crypto", ["value"] = 8192 },
            new BsonDocument { ["name"] = "Commodity", ["value"] = 16384 },
        },
        ["Symbols"] = new BsonDocument(),
        ["Exchanges"] = new BsonArray
        {
            new BsonDocument { ["name"] = "NSE", ["isactive"] = true, ["type"] = "exchange", ["description"] = "National Stock Exchange.", ["segmentendpoints"] = 22569 },
            new BsonDocument { ["name"] = "CBOE", ["isactive"] = true, ["type"] = "exchange", ["description"] = "Chicago Board Options Exchange.", ["segmentendpoints"] = 2051 },
            new BsonDocument { ["name"] = "BSE", ["isactive"] = false, ["type"] = "exchange", ["description"] = "Bombay Stock Exchange.", ["segmentendpoints"] = 0 },
            new BsonDocument { ["name"] = "MCX", ["isactive"] = false, ["type"] = "exchange", ["description"] = "Multi Commodity Exchange.", ["segmentendpoints"] = 0 },
            new BsonDocument { ["name"] = "WAZIRX", ["isactive"] = false, ["type"] = "exchange", ["description"] = "Crypto Exchange.", ["segmentendpoints"] = 16387 },
            new BsonDocument { ["name"] = "KOTAK", ["isactive"] = true, ["type"] = "broker", ["description"] = "Kotak Securities.", ["segmentendpoints"] = 22569 },
        },
    };

    public static IApplicationBuilder UseDataDisabledGate(this IApplicationBuilder app, AppConfig config)
    {
        if (!config.EnableDataApi)
        {
            app.Use(async (context, next) =>
            {
                if (context.Request.Path.StartsWithSegments("/data", StringComparison.OrdinalIgnoreCase))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    await context.Response.WriteAsJsonAsync(new Dictionary<string, string> { ["error"] = "Data endpoint is disabled" });
                    return;
                }
                await next(context);
            });
        }
        return app;
    }

    public static void MapDataEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/data");
        group.MapPost("/", Handle);
    }

    private static async Task<IResult> Handle(HttpContext context, NseProvider nse, CboeProvider cboe)
    {
        var body = await JsonBody.ReadAsync(context.Request);
        var result = await HandleBodyAsync(body, nse, cboe, context.RequestAborted);
        return Json(result);
    }

    public static async Task<BsonValue> HandleBodyAsync(BsonValue body, NseProvider nse, CboeProvider cboe, CancellationToken cancellationToken)
    {
        var portfolio = JsonBody.Get(body, "portfolio");
        var strategy = JsonBody.Get(body, "strategy");
        var action = JsonBody.Get(body, "action");

        string? exchange = null;
        var exVal = portfolio is BsonDocument ? JsonBody.Get(portfolio, "exchange") : null;
        if (exVal is not null && !exVal.IsBsonNull && !exVal.IsBsonUndefined)
        {
            if (!exVal.IsString)
            {
                throw new InvalidOperationException("portfolio.exchange.toLowerCase is not a function");
            }
            exchange = exVal.AsString.ToLowerInvariant();
        }

        if (Js.LooseEqualsString(action, "init"))
        {
            var result = new BsonDocument { ["ExchangeDetail"] = ExchangeDetail() };
            if (exchange == "nse")
            {
                result["Symbols"] = nse.BuildSymbols();
            }
            else if (exchange == "cboe")
            {
                result["Symbols"] = await cboe.GetInitAsync(cancellationToken);
            }
            return result;
        }

        if (exchange == "nse")
        {
            return await nse.GetNonInitAsync(strategy, action, cancellationToken);
        }
        if (exchange == "cboe")
        {
            return new BsonDocument();
        }
        return new BsonDocument("error", "Not a valid request.");
    }
}
