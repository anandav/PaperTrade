using System.Text.Json;

namespace PaperTrade.Api.Common;

public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    private static readonly bool IncludeStack = Environment.GetEnvironmentVariable("NODE_ENV") == "development";

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested || ex is not OperationCanceledException)
        {
            if (context.Response.HasStarted)
            {
                logger.LogError(ex, "Unhandled error after response started");
                throw;
            }
            await WriteErrorAsync(context, ex);
        }
    }

    private async Task WriteErrorAsync(HttpContext context, Exception ex)
    {
        int statusCode;
        string message;
        if (ex is ApiException api)
        {
            statusCode = api.StatusCode;
            message = api.Message;
        }
        else
        {
            statusCode = StatusCodes.Status500InternalServerError;
            message = "Internal Server Error";
            logger.LogError(ex, "Unhandled error");
        }

        var body = new Dictionary<string, object?>
        {
            ["status"] = "error",
            ["statusCode"] = statusCode,
            ["message"] = message,
        };
        if (IncludeStack)
        {
            body["stack"] = ex.ToString();
        }

        context.Response.StatusCode = statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";
        await context.Response.WriteAsync(JsonSerializer.Serialize(body, JsonDefaults.Options));
    }
}
