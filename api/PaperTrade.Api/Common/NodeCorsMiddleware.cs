using Microsoft.Extensions.Primitives;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Common;

public sealed class NodeCorsMiddleware(RequestDelegate next, AppConfig config)
{
    private const string AllowedMethods = "GET,HEAD,PUT,PATCH,POST,DELETE";

    private readonly string?[] allowedOrigins = [config.ClientUri, "http://localhost:8080", "http://127.0.0.1:8080"];

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var headers = context.Response.Headers;
        var origin = request.Headers.Origin.ToString();
        var hasOrigin = !string.IsNullOrEmpty(origin);

        if (hasOrigin && !allowedOrigins.Contains(origin) && config.IsProduction)
        {
            throw new InvalidOperationException("The CORS policy for this site does not allow access from the specified Origin.");
        }

        if (hasOrigin)
        {
            headers.AccessControlAllowOrigin = origin;
        }
        AppendVary(headers, "Origin");
        headers.AccessControlAllowCredentials = "true";

        if (HttpMethods.IsOptions(request.Method))
        {
            headers.AccessControlAllowMethods = AllowedMethods;
            var requested = request.Headers.AccessControlRequestHeaders.ToString();
            if (!string.IsNullOrEmpty(requested))
            {
                headers.AccessControlAllowHeaders = requested;
            }
            AppendVary(headers, "Access-Control-Request-Headers");
            context.Response.StatusCode = StatusCodes.Status204NoContent;
            context.Response.ContentLength = 0;
            return;
        }

        await next(context);
    }

    private static void AppendVary(IHeaderDictionary headers, string value)
    {
        var existing = headers.Vary.ToString();
        headers.Vary = string.IsNullOrEmpty(existing) ? new StringValues(value) : new StringValues($"{existing}, {value}");
    }
}
