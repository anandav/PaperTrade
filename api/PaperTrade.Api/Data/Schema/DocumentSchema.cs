using MongoDB.Bson;

namespace PaperTrade.Api.Data.Schema;

public enum FieldType
{
    String,
    Number,
    Boolean,
    ObjectId,
    Date,
    Mixed,
    DocumentArray,
}

public enum DateDefault
{
    None,
    LoadTime,
    Now,
}

public sealed record Field(string Name, FieldType Type)
{
    public BsonValue? Default { get; init; }
    public DateDefault DateDefault { get; init; } = DateDefault.None;
    public DocumentSchema? Items { get; init; }
    public bool Required { get; init; }
    public string? RequiredUnless { get; init; }
    public string[]? Enum { get; init; }
    public bool Trim { get; init; }
}

public sealed class DocumentSchema
{
    private readonly Dictionary<string, Field> byName;

    public DocumentSchema(string name, params Field[] fields)
    {
        Name = name;
        Fields = fields;
        byName = fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
    }

    public string Name { get; }
    public IReadOnlyList<Field> Fields { get; }

    public Field? Find(string name) => name == "_id" ? null : byName.GetValueOrDefault(name);
}
