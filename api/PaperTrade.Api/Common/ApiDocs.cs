using System.Reflection;

namespace PaperTrade.Api.Common;

public static class ApiDocs
{
    public const string Prefix = "/api-docs";

    private static readonly Lazy<byte[]> Document = new(() =>
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("swagger.json")
            ?? throw new InvalidOperationException("Embedded swagger.json not found");
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    });

    public static IApplicationBuilder UseApiDocs(this IApplicationBuilder app)
    {
        app.Use(async (context, next) =>
        {
            var path = context.Request.Path.Value;
            if (path == Prefix && HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status301MovedPermanently;
                context.Response.Headers.Location = $"{Prefix}/";
                return;
            }
            if (path == $"{Prefix}/")
            {
                context.Request.Path = $"{Prefix}/index.html";
            }
            else if (path == $"{Prefix}/swagger.json" && HttpMethods.IsGet(context.Request.Method))
            {
                context.Response.ContentType = "application/json; charset=utf-8";
                await context.Response.Body.WriteAsync(Document.Value);
                return;
            }
            await next(context);
        });

        app.UseSwaggerUI(options =>
        {
            options.RoutePrefix = Prefix.TrimStart('/');
            options.SwaggerEndpoint($"{Prefix}/swagger.json", "PaperTrade API");
            options.DocumentTitle = "Swagger UI";
        });
        return app;
    }
}
