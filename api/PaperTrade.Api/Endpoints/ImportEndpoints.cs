using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;
using PaperTrade.Api.Import;
using static PaperTrade.Api.Endpoints.EndpointHelpers;

namespace PaperTrade.Api.Endpoints;

public static class ImportEndpoints
{
    public static void MapImportEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/import");
        group.MapMethods("/capabilities", GetMethods, Capabilities);
        group.MapPost("/splitplan", SplitPlan);
        group.MapPost("/papertrade", PaperTrade);
    }

    private static IResult Capabilities(AppConfig config) =>
        Results.Json(ImportCapabilitiesService.GetImportCapabilities(config), JsonDefaults.Options);

    private static async Task<IResult> SplitPlan(
        HttpContext context,
        AppConfig config,
        IDocReader docReader,
        IAiClient aiClient)
    {
        var (doc, extracted, notes) = await ReadAndExtractAsync(
            context,
            config,
            docReader,
            aiClient,
            ImportSchemas.HoldingsSchema,
            "holdings",
            ImportSchemas.HoldingsInstructions);

        var holdings = extracted.ValueKind == JsonValueKind.Object &&
            extracted.TryGetProperty("holdings", out var holdingsProp)
            ? holdingsProp
            : (JsonElement?)null;

        var built = ImportBuilders.BuildHoldings(holdings, config);
        return Results.Json(
            new SplitPlanImportResponse(built.Items, built.Skipped, notes, doc.Warnings),
            JsonDefaults.Options);
    }

    private static async Task<IResult> PaperTrade(
        HttpContext context,
        AppConfig config,
        IDocReader docReader,
        IAiClient aiClient)
    {
        var (doc, extracted, notes) = await ReadAndExtractAsync(
            context,
            config,
            docReader,
            aiClient,
            ImportSchemas.PositionsSchema,
            "positions",
            ImportSchemas.PositionsInstructions);

        var positions = extracted.ValueKind == JsonValueKind.Object &&
            extracted.TryGetProperty("positions", out var positionsProp)
            ? positionsProp
            : (JsonElement?)null;

        var built = ImportBuilders.BuildStrategies(positions);
        var warnings = new List<string>(doc.Warnings.Count + built.Warnings.Count);
        warnings.AddRange(doc.Warnings);
        warnings.AddRange(built.Warnings);

        return Results.Json(
            new PaperTradeImportResponse(built.Strategies, built.Skipped, notes, warnings),
            JsonDefaults.Options);
    }

    private static async Task<(ReadDocumentResult Doc, JsonElement Extracted, List<string> Notes)> ReadAndExtractAsync(
        HttpContext context,
        AppConfig config,
        IDocReader docReader,
        IAiClient aiClient,
        JsonElement schema,
        string schemaName,
        string instructions)
    {
        var capabilities = Guard(config);
        var ct = context.RequestAborted;
        var uploaded = await ReadUploadedDocumentAsync(context.Request, capabilities.MaxMb, ct);
        var doc = await docReader.ReadDocumentAsync(uploaded, ct);
        var extracted = await aiClient.ExtractAsync(
            new AiExtractRequest(schema, schemaName, instructions, doc.Text),
            ct);
        var notesProp = extracted.ValueKind == JsonValueKind.Object &&
            extracted.TryGetProperty("notes", out var notes)
            ? notes
            : (JsonElement?)null;
        return (doc, extracted, ImportBuilders.CleanNotes(notesProp));
    }

    private static ImportCapabilities Guard(AppConfig config)
    {
        var capabilities = ImportCapabilitiesService.GetImportCapabilities(config);
        if (config.EnableDemo)
        {
            throw new ApiException(StatusCodes.Status403Forbidden, "Cant import documents on demo mode.");
        }
        if (!capabilities.Enabled)
        {
            throw new ApiException(StatusCodes.Status503ServiceUnavailable, "Document import is turned off on this server.");
        }
        return capabilities;
    }

    private static async Task<UploadedDocument?> ReadUploadedDocumentAsync(HttpRequest request, int maxMb, CancellationToken ct)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType) ||
            mediaType.MediaType.Value is not { } media ||
            !media.StartsWith("multipart/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } sizeFeature)
        {
            sizeFeature.MaxRequestBodySize = null;
        }

        var form = await request.ReadFormAsync(
            new FormOptions
            {
                MultipartBodyLengthLimit = long.MaxValue,
                ValueLengthLimit = int.MaxValue,
            },
            ct);

        if (form.Files.Count == 0)
        {
            return null;
        }
        if (form.Files.Count > 1 || form.Files[0].Name != "file")
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Upload one file in the field named file.");
        }

        var file = form.Files[0];
        var maxBytes = (long)maxMb * 1024 * 1024;
        if (file.Length > maxBytes)
        {
            throw new ApiException(StatusCodes.Status413PayloadTooLarge, $"File is larger than {maxMb} MB.");
        }

        await using var stream = file.OpenReadStream();
        using var buffer = new MemoryStream((int)file.Length);
        await stream.CopyToAsync(buffer, ct);
        return new UploadedDocument(file.FileName, buffer.ToArray());
    }
}
