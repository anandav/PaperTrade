namespace PaperTrade.Api.Endpoints;

public static class HealthEndpoints
{
    private static readonly Dictionary<string, string> OkPayload = new() { ["status"] = "ok" };

    public static void MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapMethods("/health", EndpointHelpers.GetMethods, () => Results.Ok(OkPayload));
    }
}
