using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;

namespace PaperTrade.Api.Tests;

public static class OracleJson
{
    private static readonly HashSet<string> DateKeys = ["createdon", "modifiedon"];

    public static string FixturesDir => Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static IEnumerable<string> FixtureDirs()
    {
        yield return FixturesDir;
        var extra = Environment.GetEnvironmentVariable("PARITY_FIXTURES_DIR");
        if (!string.IsNullOrEmpty(extra) && Directory.Exists(extra))
        {
            yield return extra;
        }
    }

    public static BsonArray LoadEjson(string file) => BsonSerializer.Deserialize<BsonArray>(File.ReadAllText(file));

    public static JsonNode Parse(string json) => JsonNode.Parse(json)!;

    public static void Mask(JsonNode? target, JsonNode? source)
    {
        if (target is JsonObject obj)
        {
            var sourceObj = source as JsonObject;
            foreach (var key in obj.Select(p => p.Key).ToList())
            {
                var inSource = sourceObj is not null && sourceObj.ContainsKey(key);
                if (DateKeys.Contains(key) && !inSource)
                {
                    obj[key] = "<default-date>";
                }
                else if (key == "_id" && !inSource)
                {
                    obj[key] = "<generated-id>";
                }
                else
                {
                    Mask(obj[key], inSource ? sourceObj![key] : null);
                }
            }
        }
        else if (target is JsonArray array)
        {
            var sourceArray = source as JsonArray;
            for (var i = 0; i < array.Count; i++)
            {
                Mask(array[i], sourceArray is not null && i < sourceArray.Count ? sourceArray[i] : null);
            }
        }
    }

    public static string Canonical(JsonNode? node)
    {
        var sb = new StringBuilder();
        Write(sb, node);
        return sb.ToString();
    }

    private static void Write(StringBuilder sb, JsonNode? node)
    {
        switch (node)
        {
            case null:
                sb.Append("null");
                break;
            case JsonObject obj:
                sb.Append('{');
                var first = true;
                foreach (var (key, value) in obj.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (!first)
                    {
                        sb.Append(',');
                    }
                    first = false;
                    sb.Append(JsonSerializer.Serialize(key)).Append(':');
                    Write(sb, value);
                }
                sb.Append('}');
                break;
            case JsonArray array:
                sb.Append('[');
                for (var i = 0; i < array.Count; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(',');
                    }
                    Write(sb, array[i]);
                }
                sb.Append(']');
                break;
            case JsonValue value when value.TryGetValue<JsonElement>(out var element):
                sb.Append(element.ValueKind switch
                {
                    JsonValueKind.Number => element.GetDouble().ToString("R", CultureInfo.InvariantCulture),
                    JsonValueKind.String => JsonSerializer.Serialize(element.GetString()),
                    _ => element.GetRawText(),
                });
                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                sb.Append(JsonSerializer.Serialize(text));
                break;
            case JsonValue value:
                sb.Append(value.ToJsonString());
                break;
        }
    }
}
