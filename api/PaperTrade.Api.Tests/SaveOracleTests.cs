using System.Text.Json;
using System.Text.Json.Nodes;
using MongoDB.Bson;
using PaperTrade.Api.Common;
using PaperTrade.Api.Data.Json;
using PaperTrade.Api.Data.Schema;

namespace PaperTrade.Api.Tests;

public class SaveOracleTests
{
    private static readonly Dictionary<string, DocumentSchema> Collections = new()
    {
        ["portfolios"] = Schemas.Portfolio,
        ["strategies"] = Schemas.Strategy,
        ["splitplans"] = Schemas.SplitPlan,
    };

    private static readonly DateTime Now = new(2026, 3, 1, 10, 20, 30, 400, DateTimeKind.Utc);

    public static IEnumerable<object[]> SaveCases()
    {
        var inputs = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "saves.json")))!.AsArray();
        var oracle = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "saves.oracle.json")))!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            yield return [inputs[i]!["name"]!.GetValue<string>(), inputs[i]!.ToJsonString(), oracle[i]!.ToJsonString()];
        }
    }

    public static IEnumerable<object[]> JsValueCases()
    {
        var inputs = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "jsvalues.json")))!.AsArray();
        var oracle = JsonNode.Parse(File.ReadAllText(Path.Combine(OracleJson.FixturesDir, "jsvalues.oracle.json")))!.AsArray();
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i]!.AsObject();
            yield return [$"{input["fn"]}[{i}] {(input.ContainsKey("input") ? input["input"]?.ToJsonString() ?? "null" : "undefined")}", input.ToJsonString(), oracle[i]!["result"]!.GetValue<string>()];
        }
    }

    [Theory]
    [MemberData(nameof(SaveCases))]
    public void Save_delta_matches_mongoose(string name, string caseJson, string oracleJson)
    {
        var testCase = JsonNode.Parse(caseJson)!;
        var oracle = JsonNode.Parse(oracleJson)!;
        var schema = Collections[testCase["collection"]!.GetValue<string>()];
        var stored = BsonDocument.Parse(testCase["stored"]!.ToJsonString());

        BsonDocument Run(out SaveDelta? delta)
        {
            var doc = TrackedDocument.FromStored(stored, schema);
            foreach (var op in testCase["ops"]!.AsArray())
            {
                if (op!["push"] is JsonValue push)
                {
                    doc.Push(push.GetValue<string>(), WriteCaster.ForInsertLenient(ToBson(op["trade"]).AsBsonDocument, Schemas.Trade, Now));
                }
                else if (op["unset"] is JsonValue unset)
                {
                    doc.Set(unset.GetValue<string>(), null, Now);
                }
                else
                {
                    doc.Set(op["set"]!.GetValue<string>(), ToBson(op["value"]), Now);
                }
            }
            delta = doc.BuildDelta();
            if (delta is not null)
            {
                doc.ApplyVersion(delta);
            }
            return doc.Doc;
        }

        if (oracle["error"] is JsonValue)
        {
            Assert.Throws<CastException>(() => Run(out _));
            return;
        }

        var result = Run(out var delta);
        var source = testCase["stored"]!.DeepClone().AsObject();
        foreach (var op in testCase["ops"]!.AsArray())
        {
            if (op!["set"] is JsonValue set)
            {
                source[set.GetValue<string>()] = op["value"]?.DeepClone();
            }
        }

        var expectedCall = oracle["call"]?.DeepClone();
        JsonNode? actualCall = delta is null
            ? null
            : OracleJson.Parse(BsonJson.Serialize(new BsonDocument { ["where"] = delta.Where, ["update"] = delta.Update }));
        MaskUpdate(expectedCall, source);
        MaskUpdate(actualCall, source);
        AssertSame($"{name} call", expectedCall, actualCall);

        var expected = oracle["result"]!.DeepClone();
        var actual = OracleJson.Parse(BsonJson.Serialize(result));
        OracleJson.Mask(expected, source);
        OracleJson.Mask(actual, source);
        AssertSame($"{name} result", expected, actual);
    }

    [Theory]
    [MemberData(nameof(JsValueCases))]
    public void Js_value_matches_node(string name, string caseJson, string expected)
    {
        var testCase = JsonNode.Parse(caseJson)!.AsObject();
        var input = testCase.ContainsKey("input") ? ToBson(testCase["input"]) : null;
        var actual = testCase["fn"]!.GetValue<string>() switch
        {
            "number" => JsNumber.ToString(Js.ToNumber(input)),
            "string" => Js.ToString(input),
            "truthy" => Js.Truthy(input) ? "true" : "false",
            "trim" => Js.Trim(input!.AsString),
            "normalizeSymbol" => Symbols.Normalize(input),
            "positiveOrZero" => JsNumber.ToString(Symbols.PositiveOrZero(input)),
            var fn => throw new InvalidOperationException(fn),
        };
        Assert.True(expected == actual, $"{name}: expected {JsonSerializer.Serialize(expected)}, actual {JsonSerializer.Serialize(actual)}");
    }

    private static BsonValue ToBson(JsonNode? node)
    {
        using var document = JsonDocument.Parse(node?.ToJsonString() ?? "null");
        return BsonJson.FromJson(document.RootElement);
    }

    private static void MaskUpdate(JsonNode? call, JsonObject source)
    {
        if (call?["update"] is not JsonObject update)
        {
            return;
        }
        foreach (var (_, value) in update)
        {
            OracleJson.Mask(value, source);
        }
    }

    private static void AssertSame(string name, JsonNode? expected, JsonNode? actual) =>
        Assert.True(OracleJson.Canonical(expected) == OracleJson.Canonical(actual), $"{name}\nexpected: {OracleJson.Canonical(expected)}\nactual:   {OracleJson.Canonical(actual)}");
}
