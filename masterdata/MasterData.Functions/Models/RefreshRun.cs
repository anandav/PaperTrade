using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MasterData.Functions.Models;

public sealed class RefreshRun
{
    [BsonId]
    public ObjectId Id { get; init; } = ObjectId.GenerateNewId();

    [BsonElement("trigger")]
    public required string Trigger { get; init; }

    [BsonElement("startedon")]
    public DateTime StartedOn { get; init; }

    [BsonElement("finishedon")]
    public DateTime FinishedOn { get; set; }

    [BsonElement("ok")]
    public bool Ok { get; set; }

    [BsonElement("results")]
    public List<DatasetResult> Results { get; init; } = [];
}

public sealed class DatasetResult
{
    [BsonElement("kind")]
    public required string Kind { get; init; }

    [BsonElement("ok")]
    public bool Ok { get; set; }

    [BsonElement("saved")]
    public bool Saved { get; set; }

    [BsonElement("count")]
    public int Count { get; set; }

    [BsonElement("previouscount")]
    public int PreviousCount { get; set; }

    [BsonElement("error")]
    [BsonIgnoreIfNull]
    public string? Error { get; set; }

    [BsonElement("ms")]
    public long ElapsedMs { get; set; }
}
