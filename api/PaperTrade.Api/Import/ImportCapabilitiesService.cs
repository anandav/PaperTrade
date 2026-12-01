using System.Text.Json.Serialization;
using PaperTrade.Api.Config;

namespace PaperTrade.Api.Import;

public sealed record ImportCapabilities(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("formats")] IReadOnlyList<string> Formats,
    [property: JsonPropertyName("maxMb")] int MaxMb,
    [property: JsonPropertyName("message")] string Message);

public static class ImportCapabilitiesService
{
    public const int DefaultMaxMb = 5;

    private static readonly string[] AllFormats = ["csv", "xlsx", "pdf"];
    private static readonly string[] CsvOnlyFormats = ["csv"];

    public static ImportCapabilities GetImportCapabilities(AppConfig config)
    {
        var docIntelReady = config.EnableDocIntel && !string.IsNullOrEmpty(config.AzureDocIntelEndpoint);
        var formats = docIntelReady ? AllFormats : CsvOnlyFormats;
        var enabled = config.EnableDocImport && !string.IsNullOrEmpty(config.AzureOpenAIEndpoint) && !config.EnableDemo;
        var maxMb = config.DocImportMaxMb > 0 ? config.DocImportMaxMb : DefaultMaxMb;
        var message = formats.Length == 1 ? "Supported format: CSV" : "Supported formats: CSV, XLSX, PDF";
        return new ImportCapabilities(enabled, formats, maxMb, message);
    }
}
