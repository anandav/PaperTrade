using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Import;

public sealed record AiExtractRequest(JsonElement Schema, string SchemaName, string Instructions, string Text);

public interface IAiClient
{
    Task<JsonElement> ExtractAsync(AiExtractRequest request, CancellationToken ct = default);
}

public sealed partial class AiClient(
    IHttpClientFactory httpClientFactory,
    ICognitiveTokenProvider tokenProvider,
    AppConfig config,
    ILogger<AiClient> logger) : IAiClient
{
    [GeneratedRegex("content management policy", RegexOptions.IgnoreCase)]
    private static partial Regex ContentPolicyPattern();

    public async Task<JsonElement> ExtractAsync(AiExtractRequest request, CancellationToken ct = default)
    {
        var endpoint = (config.AzureOpenAIEndpoint ?? "").TrimEnd('/');
        var url = $"{endpoint}/responses";

        var payload = JsonSerializer.Serialize(
            new
            {
                model = config.AzureOpenAIDeployment,
                instructions = request.Instructions,
                input = new[]
                {
                    new
                    {
                        role = "user",
                        content = new[]
                        {
                            new
                            {
                                type = "input_text",
                                text = $"<document>\n{request.Text}\n</document>",
                            },
                        },
                    },
                },
                reasoning = new
                {
                    effort = "low",
                },
                text = new
                {
                    format = new
                    {
                        type = "json_schema",
                        name = request.SchemaName,
                        schema = request.Schema,
                        strict = true,
                    },
                },
            },
            JsonDefaults.Options);

        int statusCode;
        string responseBody;
        try
        {
            var token = await tokenProvider.GetTokenAsync(ct);
            var client = httpClientFactory.CreateClient("openai");
            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, url);
            httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            httpRequest.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var response = await client.SendAsync(httpRequest, ct);
            statusCode = (int)response.StatusCode;
            responseBody = await response.Content.ReadAsStringAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError("Document extraction request failed message={Message}", ex.Message);
            throw ExtractFailed();
        }

        if (statusCode is < 200 or >= 300)
        {
            var (errorCode, errorMessage) = ParseErrorDetails(responseBody);
            logger.LogError(
                "Document extraction request failed status={Status} code={Code} message={Message}",
                statusCode,
                errorCode,
                errorMessage);
            if (statusCode == StatusCodes.Status400BadRequest &&
                (errorCode == "content_filter" || (errorMessage is not null && ContentPolicyPattern().IsMatch(errorMessage))))
            {
                throw new ApiException(
                    StatusCodes.Status400BadRequest,
                    "The document was blocked by the content safety check. Remove any text that is not holdings or positions data and try again.");
            }
            throw ExtractFailed();
        }

        JsonDocument responseDoc;
        try
        {
            responseDoc = JsonDocument.Parse(responseBody);
        }
        catch (JsonException)
        {
            logger.LogError("Document extraction response was invalid JSON");
            throw ExtractFailed();
        }

        using (responseDoc)
        {
            var root = responseDoc.RootElement;
            if (root.TryGetProperty("usage", out var usageProp))
            {
                logger.LogDebug("Document extraction usage {Usage}", usageProp.ToString());
            }

            var status = root.TryGetProperty("status", out var statusProp) && statusProp.ValueKind == JsonValueKind.String
                ? statusProp.GetString()
                : null;
            var outputText = ExtractOutputText(root);

            if (status != "completed" || string.IsNullOrEmpty(outputText))
            {
                var details = root.TryGetProperty("incomplete_details", out var detailsProp) ? detailsProp.ToString() : "";
                logger.LogWarning("Document extraction incomplete status={Status} details={Details}", status, details);
                throw new ApiException(
                    StatusCodes.Status502BadGateway,
                    "The document was too large or unclear to read. Try a smaller file.");
            }

            try
            {
                using var extracted = JsonDocument.Parse(outputText);
                return extracted.RootElement.Clone();
            }
            catch (JsonException)
            {
                logger.LogWarning("Document extraction returned invalid JSON");
                throw ExtractFailed();
            }
        }
    }

    private static ApiException ExtractFailed() =>
        new(StatusCodes.Status502BadGateway, "Could not extract data from the document. Try again later.");

    private static string? ExtractOutputText(JsonElement root)
    {
        if (root.TryGetProperty("output_text", out var topLevel) && topLevel.ValueKind == JsonValueKind.String)
        {
            return topLevel.GetString();
        }

        if (!root.TryGetProperty("output", out var outputProp) || outputProp.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var sb = new StringBuilder();
        foreach (var item in outputProp.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("type", out var itemType) ||
                itemType.ValueKind != JsonValueKind.String ||
                itemType.GetString() != "message" ||
                !item.TryGetProperty("content", out var contentProp) ||
                contentProp.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var part in contentProp.EnumerateArray())
            {
                if (part.ValueKind != JsonValueKind.Object ||
                    !part.TryGetProperty("type", out var partType) ||
                    partType.ValueKind != JsonValueKind.String ||
                    partType.GetString() != "output_text" ||
                    !part.TryGetProperty("text", out var textProp) ||
                    textProp.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                sb.Append(textProp.GetString());
            }
        }

        return sb.Length > 0 ? sb.ToString() : null;
    }

    private static (string? Code, string? Message) ParseErrorDetails(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return (null, null);
        }

        try
        {
            using var doc = JsonDocument.Parse(responseBody);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            var target = root.TryGetProperty("error", out var errorProp) && errorProp.ValueKind == JsonValueKind.Object
                ? errorProp
                : root;

            var code = target.TryGetProperty("code", out var codeProp) && codeProp.ValueKind == JsonValueKind.String
                ? codeProp.GetString()
                : null;
            var message = target.TryGetProperty("message", out var msgProp) && msgProp.ValueKind == JsonValueKind.String
                ? msgProp.GetString()
                : null;
            return (code, message);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
