using System.Text.Json;
using System.Text.Json.Nodes;
using MongoDB.Bson;
using PaperTrade.Api.Data.Json;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Tests;

public class SchemaOracleTests
{
    private static readonly Dictionary<string, DocumentSchema> Collections = new()
    {
        ["users"] = Schemas.User,
        ["portfolios"] = Schemas.Portfolio,
        ["strategies"] = Schemas.Strategy,
        ["splitplans"] = Schemas.SplitPlan,
        ["trades"] = Schemas.Trade,
    };

    public static IEnumerable<object[]> ReadCases()
    {
        foreach (var dir in OracleJson.FixtureDirs())
        {
            foreach (var collection in Collections.Keys)
            {
                var source = Path.Combine(dir, $"{collection}.ejson.json");
                var oracle = Path.Combine(dir, $"{collection}.oracle.json");
                if (!File.Exists(source) || !File.Exists(oracle))
                {
                    continue;
                }
                var docs = OracleJson.LoadEjson(source);
                var expected = JsonNode.Parse(File.ReadAllText(oracle))!.AsArray();
                for (var i = 0; i < docs.Count; i++)
                {
                    yield return [$"{Path.GetFileName(dir)}/{collection}[{i}]", collection, docs[i].ToJson(), expected[i]!.ToJsonString()];
                }
            }
        }
    }

    public static IEnumerable<object[]> WriteCases()
    {
        var inputs = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "writes.json")))!.AsArray();
        var oracle = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "writes.oracle.json")))!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    [Theory]
    [MemberData(nameof(ReadCases))]
    public void Hydrate_matches_mongoose(string name, string collection, string sourceJson, string oracleJson)
    {
        var doc = MongoDB.Bson.Serialization.BsonSerializer.Deserialize<BsonDocument>(sourceJson);
        var oracle = JsonNode.Parse(oracleJson)!;
        var expected = oracle["hydrated"]!.DeepClone();
        var actual = OracleJson.Parse(BsonJson.Serialize(Hydrator.Hydrate(doc, Collections[collection])));
        OracleJson.Mask(expected, oracle["raw"]);
        OracleJson.Mask(actual, oracle["raw"]);
        Assert.True(OracleJson.Canonical(expected) == OracleJson.Canonical(actual), $"{name}\nexpected: {OracleJson.Canonical(expected)}\nactual:   {OracleJson.Canonical(actual)}");
    }

    [Theory]
    [MemberData(nameof(ReadCases))]
    public void Raw_json_matches_node(string name, string collection, string sourceJson, string oracleJson)
    {
        _ = collection;
        var doc = MongoDB.Bson.Serialization.BsonSerializer.Deserialize<BsonDocument>(sourceJson);
        var expected = JsonNode.Parse(oracleJson)!["raw"]!;
        var actual = OracleJson.Parse(BsonJson.Serialize(doc));
        Assert.True(OracleJson.Canonical(expected) == OracleJson.Canonical(actual), $"{name}\nexpected: {OracleJson.Canonical(expected)}\nactual:   {OracleJson.Canonical(actual)}");
    }

    [Theory]
    [MemberData(nameof(WriteCases))]
    public void Write_cast_matches_mongoose(string name, string caseJson, string oracleJson)
    {
        var testCase = JsonNode.Parse(caseJson)!;
        var oracle = JsonNode.Parse(oracleJson)!;
        var schema = Collections[testCase["collection"]!.GetValue<string>()];
        var mode = testCase["mode"]!.GetValue<string>();
        using var inputDoc = JsonDocument.Parse(testCase["input"]!.ToJsonString());
        var input = BsonJson.FromJsonObject(inputDoc.RootElement);
        Func<BsonDocument> run = mode switch
        {
            "insert" => () => WriteCaster.ForInsert(input, schema),
            "lenient" => () => WriteCaster.ForInsertLenient(input, schema, DateTime.UtcNow),
            _ => () => WriteCaster.ForSet(input, schema),
        };

        if (oracle["error"] is JsonValue)
        {
            Assert.Throws<CastException>(() => run());
            return;
        }

        var expected = oracle["result"]!.DeepClone();
        var actual = OracleJson.Parse(BsonJson.Serialize(run()));
        var maskSource = testCase["input"]!.DeepClone().AsObject();
        foreach (var key in new[] { "createdon", "modifiedon" })
        {
            if (maskSource[key] is JsonValue date && (!date.TryGetValue<string>(out var text) || !DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, out _)))
            {
                maskSource.Remove(key);
            }
        }
        OracleJson.Mask(expected, maskSource);
        OracleJson.Mask(actual, maskSource);
        Assert.True(OracleJson.Canonical(expected) == OracleJson.Canonical(actual), $"{name}\nexpected: {OracleJson.Canonical(expected)}\nactual:   {OracleJson.Canonical(actual)}");
    }
}
