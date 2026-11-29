using MongoDB.Bson;
using MongoDB.Driver;

namespace PaperTrade.Api.Data.Schema;

public static class JsEqual
{
    public static bool DeepEqual(BsonValue a, BsonValue b)
    {
        if (a.IsNumeric && b.IsNumeric)
        {
            return a.ToDouble() == b.ToDouble();
        }
        if (a.BsonType != b.BsonType)
        {
            return false;
        }
        switch (a)
        {
            case BsonDocument da:
                var db = b.AsBsonDocument;
                if (da.ElementCount != db.ElementCount)
                {
                    return false;
                }
                foreach (var element in da)
                {
                    if (!db.TryGetValue(element.Name, out var other) || !DeepEqual(element.Value, other))
                    {
                        return false;
                    }
                }
                return true;
            case BsonArray aa:
                var ab = b.AsBsonArray;
                if (aa.Count != ab.Count)
                {
                    return false;
                }
                for (var i = 0; i < aa.Count; i++)
                {
                    if (!DeepEqual(aa[i], ab[i]))
                    {
                        return false;
                    }
                }
                return true;
            case BsonDateTime ta:
                return ta.MillisecondsSinceEpoch == b.AsBsonDateTime.MillisecondsSinceEpoch;
            default:
                return a.Equals(b);
        }
    }
}

public sealed record SaveDelta(BsonDocument Where, BsonDocument Update, bool IncrementsVersion);

public sealed class TrackedDocument
{
    private readonly DocumentSchema schema;
    private readonly List<string> defaultPaths;
    private readonly List<string> modified = [];
    private readonly Dictionary<string, BsonArray> pushes = new(StringComparer.Ordinal);
    private bool versionWhere;
    private bool versionInc;

    private TrackedDocument(BsonDocument doc, DocumentSchema schema, List<string> defaultPaths)
    {
        Doc = doc;
        this.schema = schema;
        this.defaultPaths = defaultPaths;
    }

    public BsonDocument Doc { get; }

    public static TrackedDocument FromStored(BsonDocument stored, DocumentSchema schema)
    {
        var hydrated = Hydrator.Hydrate(stored, schema);
        var defaults = schema.Fields
            .Where(f => !stored.Contains(f.Name) && Schemas.HasDefault(f) && hydrated.TryGetValue(f.Name, out var v) && !v.IsBsonNull)
            .Select(f => f.Name)
            .ToList();
        return new TrackedDocument(hydrated, schema, defaults);
    }

    public void Set(string name, BsonValue? value, DateTime now)
    {
        var field = schema.Find(name) ?? throw new ArgumentException($"Unknown path {name}", nameof(name));
        if (value is null || value.IsBsonUndefined)
        {
            if (Doc.Contains(name))
            {
                Doc.Remove(name);
                MarkModified(name);
            }
            return;
        }
        var cast = WriteCaster.CastValue(field, value, now, name);
        if (Doc.TryGetValue(name, out var prior) && JsEqual.DeepEqual(cast, prior))
        {
            return;
        }
        Doc[name] = cast;
        MarkModified(name);
    }

    public void Push(string name, BsonDocument item)
    {
        if (!Doc.TryGetValue(name, out var current) || current is not BsonArray array)
        {
            array = [];
            Doc[name] = array;
        }
        array.Add(item);
        if (!pushes.TryGetValue(name, out var pending))
        {
            pending = [];
            pushes[name] = pending;
        }
        pending.Add(item);
        versionInc = true;
    }

    public SaveDelta? BuildDelta()
    {
        var set = new BsonDocument();
        var unset = new BsonDocument();
        foreach (var name in modified.Concat(defaultPaths.Where(p => !modified.Contains(p))))
        {
            if (pushes.ContainsKey(name))
            {
                continue;
            }
            if (Doc.TryGetValue(name, out var value))
            {
                set[name] = value;
                if (value is BsonArray)
                {
                    versionWhere = true;
                    versionInc = true;
                }
            }
            else
            {
                unset[name] = 1;
            }
        }

        var update = new BsonDocument();
        if (pushes.Count > 0)
        {
            var push = new BsonDocument();
            foreach (var (name, items) in pushes)
            {
                push[name] = new BsonDocument("$each", items);
            }
            update["$push"] = push;
        }
        if (set.ElementCount > 0)
        {
            update["$set"] = set;
        }
        if (unset.ElementCount > 0)
        {
            update["$unset"] = unset;
        }

        var where = new BsonDocument("_id", Doc["_id"]);
        if (versionWhere && Doc.TryGetValue("__v", out var version) && !version.IsBsonNull)
        {
            where["__v"] = version;
        }
        if (versionInc)
        {
            update["$inc"] = new BsonDocument("__v", 1);
        }
        return update.ElementCount == 0 ? null : new SaveDelta(where, update, versionInc);
    }

    public async Task<BsonDocument> SaveAsync(IMongoCollection<BsonDocument> collection, CancellationToken ct = default)
    {
        var delta = BuildDelta();
        if (delta is null)
        {
            return Doc;
        }
        var result = await collection.UpdateOneAsync(delta.Where, delta.Update, cancellationToken: ct);
        if (result.MatchedCount == 0)
        {
            throw new InvalidOperationException(delta.Where.Contains("__v")
                ? $"No matching document found for id \"{Doc["_id"]}\" version {delta.Where["__v"]}"
                : $"No document found for query \"{delta.Where}\" on model \"{schema.Name}\"");
        }
        ApplyVersion(delta);
        return Doc;
    }

    public void ApplyVersion(SaveDelta delta)
    {
        if (!delta.IncrementsVersion)
        {
            return;
        }
        var current = Doc.TryGetValue("__v", out var v) && v.IsNumeric ? v.ToDouble() : 0;
        Doc["__v"] = JsNumber.ToBson(current + 1);
    }

    private void MarkModified(string name)
    {
        if (!modified.Contains(name))
        {
            modified.Add(name);
        }
    }
}
