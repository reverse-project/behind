using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Operator.Common;
using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorDataModelTests
{
    [Fact]
    public void FingerprintsUseCompositeIdentityAndCanonicalTypedData()
    {
        var id = Guid.NewGuid();
        var model = new OperatorDataModel(new VersionedKey<Guid>(id, 1), "Account",
        [
            new("tenant", OperatorDataType.Text, true, true),
            new("account", OperatorDataType.Number, true, true),
            new("details", OperatorDataType.Object, false, false)
        ]);
        var key = Enumerable.Range(1, 32).Select(value => (byte)value).ToArray();
        var first = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("tenant", new OperatorText("east"))
            .Add("account", new OperatorNumber(1.0m))
            .Add("details", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("z", new OperatorBoolean(true)).Add("a", new OperatorText("value"))));
        var reordered = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("details", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("a", new OperatorText("value")).Add("z", new OperatorBoolean(true))))
            .Add("account", new OperatorNumber(1m))
            .Add("tenant", new OperatorText("east"));
        var original = Value(model.Fingerprint(first, key));
        Assert.Equal(original.Identity, model.FingerprintIdentity(first.Remove("details"), key)
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value));
        Assert.False(model.FingerprintIdentity(first, key).IsValid);
        Assert.False(model.FingerprintIdentity(first.Remove("tenant").Remove("details"), key).IsValid);
        var equivalent = Value(model with { Fields = model.Fields.Reverse().ToImmutableArray() }, reordered, key);
        Assert.Equal(original.Identity, equivalent.Identity);
        Assert.Equal(original.Data, equivalent.Data);

        var modified = Value(model.Fingerprint(first.SetItem("details",
            new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty)), key));
        Assert.Equal(original.Identity, modified.Identity);
        Assert.NotEqual(original.Data, modified.Data);
        var otherIdentity = Value(model.Fingerprint(first.SetItem("tenant", new OperatorText("west")), key));
        Assert.NotEqual(original.Identity, otherIdentity.Identity);
        var newSchema = Value((model with { Id = new VersionedKey<Guid>(id, 2) }).Fingerprint(first, key));
        Assert.Equal(original.Identity, newSchema.Identity);
        Assert.Equal(original.Data, newSchema.Data);
        var optionalField = model with { Fields = model.Fields.Add(new("optional", OperatorDataType.Text, false, false)) };
        Assert.Equal(original.Data, Value(optionalField.Fingerprint(first, key)).Data);
        var newIdentifiers = model with { Fields = model.Fields.SetItem(1, model.Fields[1] with { Identifier = false }) };
        Assert.NotEqual(original.Identity, Value(newIdentifiers.Fingerprint(first, key)).Identity);
        Assert.NotEqual(original.Identity, Value(model.Fingerprint(first, new byte[32])).Identity);
    }

    [Fact]
    public void InvalidSchemasAndRecordsAreRejected()
    {
        var model = new OperatorDataModel(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Items",
            [new("id", OperatorDataType.Text, true, true), new("amount", OperatorDataType.Number, false, false)]);
        var valid = ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorText("one"));
        var key = new byte[32];
        Assert.True(model.Fingerprint(valid, key).IsValid);
        Assert.False(model.Fingerprint(valid, ReadOnlyMemory<byte>.Empty).IsValid);
        Assert.False(model.Fingerprint(valid, new byte[31]).IsValid);
        Assert.False(model.Fingerprint(valid.Remove("id"), key).IsValid);
        Assert.False(model.Fingerprint(valid.Add("extra", new OperatorText("x")), key).IsValid);
        Assert.False(model.Fingerprint(valid.Add("amount", new OperatorText("wrong")), key).IsValid);
        Assert.False((model with { Fields = [new("id", OperatorDataType.Text, false, true)] }).Fingerprint(valid, key).IsValid);
        Assert.False((model with { Fields = [new("id", OperatorDataType.Text, true, false)] }).Fingerprint(valid, key).IsValid);
        Assert.False((model with { Fields = [model.Fields[0], model.Fields[0]] }).Fingerprint(valid, key).IsValid);
    }

    [Fact]
    public void FingerprintsPreserveTypedListsAndNormalizeInstants()
    {
        var model = new OperatorDataModel(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Events",
        [
            new("id", OperatorDataType.DateTime, true, true),
            new("values", OperatorDataType.List, true, false)
        ]);
        var key = new byte[32];
        var values = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("id", new OperatorDateTime(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)))
            .Add("values", new OperatorList([
                new OperatorText("1"), new OperatorNumber(1), new OperatorDate(new DateOnly(2026, 12, 5)),
                new OperatorTime(new TimeOnly(12, 0)), new OperatorTextList(["a", "b"]),
                new OperatorSecretReference("test", "key")
            ]));
        var original = Value(model.Fingerprint(values, key));
        var equivalent = values.SetItem("id",
            new OperatorDateTime(new DateTimeOffset(2026, 12, 5, 13, 0, 0, TimeSpan.FromHours(1))));
        Assert.Equal(original, Value(model.Fingerprint(equivalent, key)));
        var reordered = values.SetItem("values", new OperatorList([
            new OperatorNumber(1), new OperatorText("1"), new OperatorDate(new DateOnly(2026, 12, 5)),
            new OperatorTime(new TimeOnly(12, 0)), new OperatorTextList(["a", "b"]),
            new OperatorSecretReference("test", "key")
        ]));
        Assert.NotEqual(original.Data, Value(model.Fingerprint(reordered, key)).Data);
    }

    [Fact]
    public void DataModelEntityUsesVersionedSchemaAndRejectsInvalidFields()
    {
        var document = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Account",
            new OperatorDataModelDefinition([new("id", OperatorDataType.Text, true, true),
                new("name", OperatorDataType.Text, false, false)]));
        var json = JsonSerializer.Serialize(document);
        Assert.True(JsonSchemas.IsValid("operator-entity-1.0.0", JsonNode.Parse(json)));
        Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", JsonNode.Parse(json)));
        Assert.Contains("\"schemaVersion\":\"1.0.0\"", json);
        var restored = JsonSerializer.Deserialize<OperatorEntityDocument>(json)!;
        Assert.Equal("id", Assert.IsType<OperatorDataModelDefinition>(restored.Definition).Fields[0].Name);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OperatorEntityDocument>(
            json.Replace("\"1.0.0\"", "\"1.1.0\"", StringComparison.Ordinal)));
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize(document with
        {
            Definition = new OperatorDataModelDefinition([new("id", OperatorDataType.Text, true, true),
                new("id", OperatorDataType.Text, true, true)])
        }));
        var duplicate = JsonNode.Parse(json)!;
        var fields = duplicate["definition"]!["fields"]!.AsArray();
        fields[1]!["name"] = "id";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OperatorEntityDocument>(duplicate.ToJsonString()));
        var legacy = document with { Definition = new OperatorPortDefinition(OperatorDataType.Text, true) };
        var legacyJson = JsonSerializer.Serialize(legacy);
        Assert.True(JsonSchemas.IsValid("operator-entity-1.0.0", JsonNode.Parse(legacyJson)));
        Assert.Equal(legacyJson, JsonSerializer.Serialize(JsonSerializer.Deserialize<OperatorEntityDocument>(legacyJson)));
        var apiSchema = JsonSchemas.Describe("operator-api-1.0.0");
        apiSchema.Remove("anyOf");
        apiSchema["$ref"] = "#/$defs/entitySaveRequest";
        var request = JsonNode.Parse($$"""{"expectedVersion":0,"document":{{json}}}""");
        Assert.True(Json.Schema.JsonSchema.FromText(apiSchema.ToJsonString()).Evaluate(request).IsValid);
    }

    private static OperatorDataFingerprints Value(Validation<OperatorDataFingerprints> result) =>
        result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);

    private static OperatorDataFingerprints Value(
        OperatorDataModel model, ImmutableDictionary<string, OperatorValue> values, byte[] key) =>
        Value(model.Fingerprint(values, key));
}
