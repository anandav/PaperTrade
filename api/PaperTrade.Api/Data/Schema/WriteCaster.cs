using MongoDB.Bson;

namespace PaperTrade.Api.Data.Schema;

public static class WriteCaster
{
    public static BsonDocument ForInsert(BsonDocument input, DocumentSchema schema) => ForInsert(input, schema, DateTime.UtcNow, isSubdocument: false, pathPrefix: "");

    public static BsonDocument ForInsertLenient(BsonDocument input, DocumentSchema schema, DateTime now) =>
        ForInsert(input, schema, now, isSubdocument: true, pathPrefix: "", lenient: true);

    public static BsonValue CastValue(Field field, BsonValue value, DateTime now, string path) =>
        CastField(field, value, Schemas.TruncateToMilliseconds(now), path);

    public static BsonDocument ForSet(BsonDocument input, DocumentSchema schema) => ForSet(input, schema, DateTime.UtcNow);

    public static BsonDocument ForSet(BsonDocument input, DocumentSchema schema, DateTime now)
    {
        now = Schemas.TruncateToMilliseconds(now);
        var result = new BsonDocument();
        foreach (var element in input)
        {
            var name = element.Name;
            var value = element.Value;
            if (value.IsBsonUndefined)
            {
                continue;
            }
            if (name.EndsWith(".$", StringComparison.Ordinal))
            {
                var arrayField = schema.Find(name[..^2]);
                if (arrayField?.Type == FieldType.DocumentArray && value is BsonDocument sub)
                {
                    result[name] = ForInsert(sub, arrayField.Items!, now, isSubdocument: true, pathPrefix: $"{name}.");
                }
                continue;
            }
            var field = schema.Find(name);
            if (field is null)
            {
                continue;
            }
            result[name] = CastField(field, value, now, name);
        }
        return result;
    }

    private static BsonDocument ForInsert(BsonDocument input, DocumentSchema schema, DateTime now, bool isSubdocument, string pathPrefix, bool lenient = false)
    {
        now = Schemas.TruncateToMilliseconds(now);
        var result = new BsonDocument();
        foreach (var element in input)
        {
            if (element.Value.IsBsonUndefined)
            {
                continue;
            }
            if (element.Name == "_id")
            {
                if (lenient && !element.Value.IsBsonNull && !MongooseCast.TryCast(element.Value, FieldType.ObjectId, out _))
                {
                    continue;
                }
                result["_id"] = element.Value.IsBsonNull ? element.Value : new BsonObjectId(MongooseCast.CastId(element.Value, pathPrefix + "_id"));
                continue;
            }
            var field = schema.Find(element.Name);
            if (field is null)
            {
                continue;
            }
            try
            {
                result[element.Name] = CastField(field, element.Value, now, pathPrefix + element.Name);
            }
            catch (CastException) when (lenient)
            {
            }
        }
        foreach (var field in schema.Fields)
        {
            if (!result.Contains(field.Name) && Schemas.HasDefault(field))
            {
                result[field.Name] = Schemas.DefaultFor(field, now, forWrite: true);
            }
        }
        if (!result.Contains("_id"))
        {
            result["_id"] = ObjectId.GenerateNewId();
        }
        Validate(result, schema, pathPrefix);
        return result;
    }

    private static BsonValue CastField(Field field, BsonValue value, DateTime now, string path)
    {
        if (field.Type == FieldType.DocumentArray)
        {
            if (value.IsBsonNull)
            {
                return value;
            }
            var items = value is BsonArray array ? array : new BsonArray { value };
            var cast = new BsonArray();
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is not BsonDocument doc)
                {
                    throw new CastException($"Cast to embedded failed at path \"{path}.{i}\"");
                }
                cast.Add(ForInsert(doc, field.Items!, now, isSubdocument: true, pathPrefix: $"{path}.{i}."));
            }
            return cast;
        }
        var result = MongooseCast.Cast(value, field.Type, path);
        if (field.Trim && result.IsString)
        {
            result = new BsonString(result.AsString.Trim());
        }
        return result;
    }

    private static void Validate(BsonDocument doc, DocumentSchema schema, string pathPrefix)
    {
        foreach (var field in schema.Fields)
        {
            var present = doc.TryGetValue(field.Name, out var value) && !value.IsBsonNull && !(field.Type == FieldType.String && value.IsString && value.AsString.Length == 0);
            if (field.Required && !present)
            {
                throw new CastException($"Path `{pathPrefix}{field.Name}` is required.");
            }
            if (field.RequiredUnless is { } other && !present)
            {
                var otherPresent = doc.TryGetValue(other, out var o) && !o.IsBsonNull && !(o.IsString && o.AsString.Length == 0);
                if (!otherPresent)
                {
                    throw new CastException($"Path `{pathPrefix}{field.Name}` is required.");
                }
            }
            if (field.Enum is { } allowed && present && (!value!.IsString || !allowed.Contains(value.AsString)))
            {
                throw new CastException($"`{value}` is not a valid enum value for path `{pathPrefix}{field.Name}`.");
            }
        }
    }
}
