using System.Globalization;
using System.Text.RegularExpressions;
using MongoDB.Bson;

namespace PaperTrade.Api.Data.Schema;

public sealed class CastException(string message) : Exception(message);

public static partial class MongooseCast
{
    [GeneratedRegex("^[0-9a-fA-F]{24}$")]
    private static partial Regex HexObjectId();

    public static bool TryCast(BsonValue value, FieldType type, out BsonValue result)
    {
        result = value;
        if (value.IsBsonNull)
        {
            return true;
        }
        var cast = type switch
        {
            FieldType.String => CastString(value),
            FieldType.Number => CastNumber(value),
            FieldType.Boolean => CastBoolean(value),
            FieldType.ObjectId => CastObjectId(value),
            FieldType.Date => CastDate(value),
            FieldType.Mixed => value,
            _ => null,
        };
        if (cast is null)
        {
            return false;
        }
        result = cast;
        return true;
    }

    public static BsonValue Cast(BsonValue value, FieldType type, string path)
    {
        if (TryCast(value, type, out var result))
        {
            return result;
        }
        throw new CastException($"Cast to {type} failed for value \"{Describe(value)}\" at path \"{path}\"");
    }

    public static ObjectId CastId(BsonValue value, string path) =>
        Cast(value, FieldType.ObjectId, path) is BsonObjectId oid ? oid.Value : throw new CastException($"Cast to ObjectId failed at path \"{path}\"");

    public static ObjectId CastId(string? value, string path) => CastId(value is null ? BsonNull.Value : new BsonString(value), path);

    private static string Describe(BsonValue value) => value.IsString ? value.AsString : value.ToString() ?? "";

    private static BsonValue? CastString(BsonValue value) => value.BsonType switch
    {
        BsonType.String => value,
        BsonType.Int32 => new BsonString(value.AsInt32.ToString(CultureInfo.InvariantCulture)),
        BsonType.Int64 => new BsonString(value.AsInt64.ToString(CultureInfo.InvariantCulture)),
        BsonType.Double => new BsonString(JsNumber.ToString(value.AsDouble)),
        BsonType.Decimal128 => new BsonString(value.AsDecimal128.ToString()),
        BsonType.Boolean => new BsonString(value.AsBoolean ? "true" : "false"),
        BsonType.ObjectId => new BsonString(value.AsObjectId.ToString()),
        BsonType.DateTime => new BsonString(JsDate.ToDateString(value.ToUniversalTime())),
        BsonType.Document when value.AsBsonDocument.TryGetValue("_id", out var id) && id.IsString => id,
        _ => null,
    };

    private static BsonValue? CastNumber(BsonValue value)
    {
        switch (value.BsonType)
        {
            case BsonType.Int32:
            case BsonType.Int64:
            case BsonType.Double:
                return value;
            case BsonType.Decimal128:
                return JsNumber.ToBson((double)value.AsDecimal128);
            case BsonType.Boolean:
                return new BsonInt32(value.AsBoolean ? 1 : 0);
            case BsonType.DateTime:
                return JsNumber.ToBson(value.AsBsonDateTime.MillisecondsSinceEpoch);
            case BsonType.String:
                var text = value.AsString;
                if (text.Length == 0)
                {
                    return BsonNull.Value;
                }
                return JsNumber.TryParse(text, out var number) ? JsNumber.ToBson(number) : null;
            default:
                return null;
        }
    }

    private static BsonValue? CastBoolean(BsonValue value)
    {
        switch (value.BsonType)
        {
            case BsonType.Boolean:
                return value;
            case BsonType.String:
                return value.AsString switch
                {
                    "true" or "1" or "yes" => BsonBoolean.True,
                    "false" or "0" or "no" => BsonBoolean.False,
                    _ => null,
                };
            case BsonType.Int32:
            case BsonType.Int64:
            case BsonType.Double:
                var n = value.ToDouble();
                return n == 1 ? BsonBoolean.True : n == 0 ? BsonBoolean.False : null;
            default:
                return null;
        }
    }

    private static BsonValue? CastObjectId(BsonValue value) => value.BsonType switch
    {
        BsonType.ObjectId => value,
        BsonType.String when HexObjectId().IsMatch(value.AsString) => new BsonObjectId(ObjectId.Parse(value.AsString)),
        BsonType.Document when value.AsBsonDocument.TryGetValue("_id", out var id) => CastObjectId(id),
        _ => null,
    };

    private static BsonValue? CastDate(BsonValue value)
    {
        switch (value.BsonType)
        {
            case BsonType.DateTime:
                return value;
            case BsonType.Int32:
            case BsonType.Int64:
            case BsonType.Double:
                return JsDate.FromMilliseconds(value.ToDouble());
            case BsonType.String:
                var text = value.AsString;
                if (text.Length == 0)
                {
                    return BsonNull.Value;
                }
                if (JsNumber.TryParse(text, out var ms) && (ms >= 275761 || ms < -271820))
                {
                    return JsDate.FromMilliseconds(ms);
                }
                return JsDate.TryParse(text, out var date) ? new BsonDateTime(date) : null;
            default:
                return null;
        }
    }
}
