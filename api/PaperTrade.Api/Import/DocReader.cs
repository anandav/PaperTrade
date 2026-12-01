using System.Text;
using System.Text.RegularExpressions;
using PaperTrade.Api.Common;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Import;

public sealed record UploadedDocument(string? OriginalName, byte[] Content);

public sealed record ReadDocumentResult(string Type, string Text, List<string> Warnings);

public interface IDocReader
{
    Task<ReadDocumentResult> ReadDocumentAsync(UploadedDocument? file, CancellationToken ct = default);
}

public sealed partial class DocReader(AppConfig config, IDocIntelClient docIntelClient) : IDocReader
{
    public const int MaxTextChars = 60000;
    private const int SniffBytes = 8192;

    [GeneratedRegex(@"/Encrypt\s", RegexOptions.ECMAScript)]
    private static partial Regex EncryptPattern();

    public async Task<ReadDocumentResult> ReadDocumentAsync(UploadedDocument? file, CancellationToken ct = default)
    {
        if (file?.Content is null || file.Content.Length == 0)
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "Choose a file to upload.");
        }

        var capabilities = ImportCapabilitiesService.GetImportCapabilities(config);
        var type = DetectType(file);
        if (type is null || !capabilities.Formats.Contains(type))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, capabilities.Message);
        }

        var warnings = new List<string>();
        if (type == "csv")
        {
            var csvText = Encoding.UTF8.GetString(file.Content);
            if (csvText.Length > 0 && csvText[0] == '\uFEFF')
            {
                csvText = csvText[1..];
            }
            return new ReadDocumentResult(type, Truncate(csvText, warnings), warnings);
        }

        if (type == "pdf" && IsEncryptedPdf(file.Content))
        {
            throw new ApiException(
                StatusCodes.Status400BadRequest,
                "This PDF is password protected. Remove the password and upload again.");
        }

        var text = await docIntelClient.AnalyzeLayoutAsync(file.Content, ct);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ApiException(StatusCodes.Status400BadRequest, "No readable text was found in this document.");
        }

        return new ReadDocumentResult(type, Truncate(text, warnings), warnings);
    }

    private static string? DetectType(UploadedDocument file)
    {
        var ext = Path.GetExtension(file.OriginalName ?? "").ToLowerInvariant().Replace(".", "", StringComparison.Ordinal);
        var head = file.Content.AsSpan(0, Math.Min(file.Content.Length, SniffBytes));

        if (ext == "pdf" &&
            head.Length >= 4 &&
            head[0] == (byte)'%' &&
            head[1] == (byte)'P' &&
            head[2] == (byte)'D' &&
            head[3] == (byte)'F')
        {
            return "pdf";
        }

        if (ext == "xlsx" &&
            head.Length >= 4 &&
            head[0] == 0x50 &&
            head[1] == 0x4B &&
            head[2] == 0x03 &&
            head[3] == 0x04)
        {
            return "xlsx";
        }

        if (ext == "csv" && head.Length > 0 && !head.Contains((byte)0))
        {
            return "csv";
        }

        return null;
    }

    private static bool IsEncryptedPdf(byte[] content) =>
        EncryptPattern().IsMatch(Encoding.Latin1.GetString(content));

    private static string Truncate(string text, List<string> warnings)
    {
        if (text.Length <= MaxTextChars)
        {
            return text;
        }
        warnings.Add("The document is long, so only the first part was read. Split it into smaller files if rows are missing.");
        return text[..MaxTextChars];
    }
}
