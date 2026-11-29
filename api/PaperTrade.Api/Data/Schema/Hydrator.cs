using MongoDB.Bson;

namespace PaperTrade.Api.Data.Schema;

public static class Hydrator
{
    public static BsonDocument Hydrate(BsonDocument source, DocumentSchema schema) => Hydrate(source, schema, DateTime.UtcNow, isSubdocument: false);

    public static List<BsonDocument> HydrateAll(IEnumerable<BsonDocument> sources, DocumentSchema schema)
    {
        var now = DateTime.UtcNow;
        return sources.Select(s => Hydrate(s, schema, now, isSubdocument: false)).ToList();
    }

    private static BsonDocument Hydrate(BsonDocument source, DocumentSchema schema, DateTime now, bool isSubdocument)
    {
        var result = new BsonDocument();
        if (isSubdocument && !source.Contains("_id"))
        {
            result["_id"] = ObjectId.GenerateNewId();
        }
        foreach (var field in schema.Fields)
        {
            if (!source.Contains(field.Name) && Schemas.HasDefault(field))
            {
                result[field.Name] = Schemas.DefaultFor(field, Schemas.TruncateToMilliseconds(now), forWrite: false);
            }
        }
        foreach (var element in source)
        {
            var field = schema.Find(element.Name);
            if (field is null)
            {
                result[element.Name] = element.Value;
                continue;
            }
            if (field.Type == FieldType.DocumentArray)
            {
                if (element.Value is BsonArray array)
                {
                    var items = new BsonArray();
                    foreach (var item in array)
                    {
                        items.Add(item is BsonDocument doc ? Hydrate(doc, field.Items!, now, isSubdocument: true) : item);
                    }
                    result[element.Name] = items;
                }
                else if (element.Value.IsBsonNull)
                {
                    result[element.Name] = element.Value;
                }
                continue;
            }
            if (MongooseCast.TryCast(element.Value, field.Type, out var cast))
            {
                result[element.Name] = cast;
            }
        }
        return result;
    }
}
