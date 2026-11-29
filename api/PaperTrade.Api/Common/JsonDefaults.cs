using System.Text.Encodings.Web;
using System.Text.Json;
using PaperTrade.Api.Data.Json;

namespace PaperTrade.Api.Common;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = Configure(new JsonSerializerOptions());

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.PropertyNamingPolicy = null;
        options.DictionaryKeyPolicy = null;
        options.PropertyNameCaseInsensitive = false;
        options.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
        options.WriteIndented = false;
        if (!options.Converters.Any(c => c is BsonValueJsonConverter))
        {
            options.Converters.Add(new BsonValueJsonConverter());
        }
        return options;
    }
}
