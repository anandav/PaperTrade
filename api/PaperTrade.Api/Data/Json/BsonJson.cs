using System.Text.Json;
using System.Text.Json.Serialization;
using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Data.Json;

public static class BsonJson
{
    public static void Write(Utf8JsonWriter writer, BsonValue value)
    {
        switch (value.BsonType)
        {
            case BsonType.Document:
                writer.WriteStartObject();
                foreach (var element in value.AsBsonDocument)
                {
                    if (element.Value.IsBsonUndefined)
                    {
                        continue;
                    }
                    writer.WritePropertyName(element.Name);
                    Write(writer, element.Value);
                }
                writer.WriteEndObject();
                break;
            case BsonType.Array:
                writer.WriteStartArray();
                foreach (var item in value.AsBsonArray)
                {
                    if (item.IsBsonUndefined)
                    {
                        writer.WriteNullValue();
                    }
                    else
                    {
                        Write(writer, item);
                    }
                }
                writer.WriteEndArray();
                break;
            case BsonType.String:
                writer.WriteStringValue(value.AsString);
                break;
            case BsonType.Int32:
                writer.WriteNumberValue(value.AsInt32);
                break;
            case BsonType.Int64:
                writer.WriteNumberValue(value.AsInt64);
                break;
            case BsonType.Double:
                WriteDouble(writer, value.AsDouble);
                break;
            case BsonType.Decimal128:
                writer.WriteStartObject();
                writer.WriteString("$numberDecimal", value.AsDecimal128.ToString());
                writer.WriteEndObject();
                break;
            case BsonType.Boolean:
                writer.WriteBooleanValue(value.AsBoolean);
                break;
            case BsonType.ObjectId:
                writer.WriteStringValue(value.AsObjectId.ToString());
                break;
            case BsonType.DateTime:
                var dt = value.AsBsonDateTime;
                if (dt.IsValidDateTime)
                {
                    writer.WriteStringValue(JsDate.ToIsoString(dt.ToUniversalTime()));
                }
                else
                {
                    writer.WriteNullValue();
                }
                break;
            case BsonType.Binary:
                writer.WriteStringValue(Convert.ToBase64String(value.AsBsonBinaryData.Bytes));
                break;
            case BsonType.Null:
            case BsonType.Undefined:
                writer.WriteNullValue();
                break;
            default:
                writer.WriteStringValue(value.ToString());
                break;
        }
    }

    private static void WriteDouble(Utf8JsonWriter writer, double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            writer.WriteNullValue();
        }
        else if (value == 0)
        {
            writer.WriteNumberValue(0);
        }
        else if (double.IsInteger(value) && Math.Abs(value) < 9007199254740992d)
        {
            writer.WriteNumberValue((long)value);
        }
        else
        {
            writer.WriteNumberValue(value);
        }
    }

    public static string Serialize(BsonValue value)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JsonDefaults.Options.Encoder }))
        {
            Write(writer, value);
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    public static BsonValue FromJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => FromObject(element),
        JsonValueKind.Array => new BsonArray(element.EnumerateArray().Select(FromJson)),
        JsonValueKind.String => new BsonString(element.GetString()!),
        JsonValueKind.Number => element.TryGetInt64(out var l) ? JsNumber.ToBson(l) : JsNumber.ToBson(element.GetDouble()),
        JsonValueKind.True => BsonBoolean.True,
        JsonValueKind.False => BsonBoolean.False,
        _ => BsonNull.Value,
    };

    public static BsonDocument FromJsonObject(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object ? FromObject(element) : new BsonDocument();

    private static BsonDocument FromObject(JsonElement element)
    {
        var doc = new BsonDocument();
        foreach (var property in element.EnumerateObject())
        {
            doc[property.Name] = FromJson(property.Value);
        }
        return doc;
    }
}

public sealed class BsonValueJsonConverter : JsonConverter<BsonValue>
{
    public override bool CanConvert(Type typeToConvert) => typeof(BsonValue).IsAssignableFrom(typeToConvert);

    public override BsonValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        return BsonJson.FromJson(document.RootElement);
    }

    public override void Write(Utf8JsonWriter writer, BsonValue value, JsonSerializerOptions options) => BsonJson.Write(writer, value);
}
