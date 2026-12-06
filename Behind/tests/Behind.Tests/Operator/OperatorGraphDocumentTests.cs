using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common.Configuration;
using Behind.Operator.Common;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorGraphDocumentTests
{
    [Fact]
    public void GraphMapResolvesSharedEntitiesFromTheProvidedActiveSnapshot()
    {
        var fixtureKey = Guid.NewGuid();
        var nodeKey = Guid.NewGuid();
        var portKey = Guid.NewGuid();
        var triggerKey = Guid.NewGuid();
        var fixtureId = Guid.NewGuid();
        var firstNode = Guid.NewGuid();
        var secondNode = Guid.NewGuid();
        var capability = new OperatorCapabilityReference("operator.test", new Version(1, 0));
        var entities = new Dictionary<Guid, OperatorEntityDocument>
        {
            [fixtureKey] = new(new VersionedKey<Guid>(fixtureKey, 1), "fixture", new OperatorFixtureDefinition(new OperatorText("old"))),
            [nodeKey] = new(new VersionedKey<Guid>(nodeKey, 1), "shared", new OperatorNodeDefinition(capability)
            {
                Configuration = ImmutableDictionary<string, OperatorValue>.Empty
                    .Add("input", new OperatorText("default")).Add("other", new OperatorText("shared default"))
            }),
            [portKey] = new(new VersionedKey<Guid>(portKey, 1), "port", new OperatorPortDefinition(OperatorDataType.Text, true)),
            [triggerKey] = new(new VersionedKey<Guid>(triggerKey, 1), "trigger",
                new OperatorTriggerDefinition(OperatorTriggerKind.Manual, ImmutableDictionary<string, OperatorValue>.Empty))
        };
        var map = new OperatorGraphMap(new VersionedKey<Guid>(Guid.NewGuid(), 1), "graph",
            [
                new OperatorMappedNode(firstNode, nodeKey,
                    ImmutableDictionary<string, OperatorInput>.Empty.Add("input", new OperatorFixtureInput(fixtureId)), None),
                new OperatorMappedNode(secondNode, nodeKey,
                    ImmutableDictionary<string, OperatorInput>.Empty.Add("input", new OperatorGraphInput("request")), None)
            ],
            [new OperatorMappedFixture(fixtureId, fixtureKey)],
            [new OperatorMappedInput(portKey, "request")],
            [new OperatorMappedOutput(portKey, "result", new OperatorOutputInput(firstNode, "output"))],
            [new OperatorMappedTrigger(Guid.NewGuid(), triggerKey)], [], [], OperatorErrorPolicy.Stop, None);

        var first = Value(map.Materialize(entities));
        Assert.Equal("shared", first.Nodes[0].Name);
        Assert.Equal(capability, first.Nodes[1].Capability);
        Assert.Equal(new OperatorText("old"), first.Fixtures[0].Value);
        Assert.Equal("request", first.Inputs[0].Name);
        Assert.Equal(OperatorDataType.Text, first.Outputs[0].Type);
        Assert.Equal(OperatorTriggerKind.Manual, first.Triggers[0].Kind);
        Assert.NotEqual(first.Nodes[0].Inputs["input"], first.Nodes[1].Inputs["input"]);
        Assert.Equal(new OperatorLiteralInput(new OperatorText("shared default")), first.Nodes[0].Inputs["other"]);
        var json = JsonSerializer.Serialize(new OperatorGraphMapDocument(map));
        Assert.True(JsonSchemas.IsValid("operator-graph-map-1.0.0", JsonNode.Parse(json)));
        Assert.True(JsonSchemas.IsValid("operator-api-1.0.0", JsonNode.Parse(json)));
        Assert.DoesNotContain("shared default", json);
        Assert.DoesNotContain("old", json);
        var restored = JsonSerializer.Deserialize<OperatorGraphMapDocument>(json)!;
        Assert.Equal(fixtureKey, restored.Graph.Fixtures[0].EntityId);
        Assert.Equal(nodeKey, restored.Graph.Nodes[1].EntityId);

        entities[fixtureKey] = new(new VersionedKey<Guid>(fixtureKey, 2), "fixture", new OperatorFixtureDefinition(new OperatorText("new")));
        var second = Value(map.Materialize(entities));
        Assert.Equal(new OperatorText("new"), second.Fixtures[0].Value);
        Assert.Equal(new OperatorText("old"), first.Fixtures[0].Value);
        entities.Remove(nodeKey);
        Assert.False(map.Materialize(entities).IsValid);
        entities[nodeKey] = entities[fixtureKey] with { Id = new VersionedKey<Guid>(nodeKey, 1) };
        Assert.False(map.Materialize(entities).IsValid);
    }

    [Fact]
    public void GraphValueConverterPersistsOnlyMapDocuments()
    {
        var map = new OperatorGraphMap(new VersionedKey<Guid>(Guid.NewGuid(), 1), "graph",
            [], [], [], [], [], [], [], OperatorErrorPolicy.Stop, None);
        var document = new OperatorGraphMapDocument(map);
        var json = OperatorGraphValueConverter.Serialize(document);

        Assert.Equal(document, OperatorGraphValueConverter.Deserialize(json));
        Assert.Throws<JsonException>(() => OperatorGraphValueConverter.Deserialize(
            JsonSerializer.Serialize(new OperatorGraphDocument(Graph(), []))));
    }

    [Fact]
    public void Bundle_PreservesOptionalSharedLayout()
    {
        var graph = Graph();
        var legacy = JsonSerializer.Serialize(new OperatorGraphDocument(graph, []));
        Assert.Contains("\"schemaVersion\":\"1.0.0\"", legacy);
        Assert.Null(JsonSerializer.Deserialize<OperatorGraphDocument>(legacy)!.Graph.Layout);
        Assert.True(JsonSchemas.IsValid("operator-graph-1.0.0", JsonNode.Parse(legacy)));

        var positioned = graph with
        {
            Layout = ImmutableDictionary<string, OperatorCanvasPosition>.Empty
                .Add("node:example", new OperatorCanvasPosition(-16, 32))
        };
        var json = JsonSerializer.Serialize(new OperatorGraphDocument(positioned, []));
        Assert.Contains("\"schemaVersion\":\"1.1.0\"", json);
        Assert.True(JsonSchemas.IsValid("operator-graph-1.1.0", JsonNode.Parse(json)));
        Assert.Equal(new OperatorCanvasPosition(-16, 32),
            JsonSerializer.Deserialize<OperatorGraphDocument>(json)!.Graph.Layout!["node:example"]);

        var childWithLayout = Graph() with
        {
            Layout = ImmutableDictionary<string, OperatorCanvasPosition>.Empty
                .Add("node:child", new OperatorCanvasPosition(8, -12))
        };
        var rootWithLayoutChild = Graph() with { Subgraphs = [Invoke(childWithLayout)] };
        var nestedLayoutJson = JsonSerializer.Serialize(new OperatorGraphDocument(rootWithLayoutChild, [childWithLayout]));
        Assert.Contains("\"schemaVersion\":\"1.1.0\"", nestedLayoutJson);
        Assert.Equal(new OperatorCanvasPosition(8, -12),
            JsonSerializer.Deserialize<OperatorGraphDocument>(nestedLayoutJson)!.ChildGraphs.Single().Layout!["node:child"]);

        var invalidVersion = JsonNode.Parse(legacy)!;
        invalidVersion["schemaVersion"] = "2.0.0";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OperatorGraphDocument>(invalidVersion.ToJsonString()));
        var legacyWithLayout = JsonNode.Parse(json)!;
        legacyWithLayout["schemaVersion"] = "1.0.0";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OperatorGraphDocument>(legacyWithLayout.ToJsonString()));
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize(new OperatorGraphDocument(
            positioned with { Layout = positioned.Layout!.SetItem("node:example", new OperatorCanvasPosition(1000001, 0)) }, [])));
    }

    [Fact]
    public void Bundle_RoundTripsTransitiveChildrenAndRepeatedInvocationsOnce()
    {
        var leaf = Graph();
        var child = Graph() with { Subgraphs = [Invoke(leaf)] };
        var root = Graph() with { Subgraphs = [Invoke(child), Invoke(child)] };
        var document = Value(OperatorGraphDocument.Create(root, [leaf, child]));
        var converter = TypeDescriptor.GetConverter(typeof(OperatorGraphDocument));
        var json = converter.ConvertToInvariantString(document)!;
        Assert.True(JsonSchemas.IsValid("operator-graph-1.0.0", JsonNode.Parse(json)));
        var restored = Assert.IsType<OperatorGraphDocument>(converter.ConvertFromInvariantString(json));

        Assert.Equal(root.Id, restored.Graph.Id);
        Assert.Equal(new[] { child.Id, leaf.Id }, restored.ChildGraphs.Select(graph => graph.Id));
        Assert.Equal(2, restored.Graph.Subgraphs.Length);
        Assert.Equal(json, JsonSerializer.Serialize(restored));
    }

    [Fact]
    public void Bundle_RoundTripsTypedValuesBindingsPoliciesAndClassification()
    {
        OperatorValue[] values =
        [
            new OperatorText("text"), new OperatorTextList(["one", "two"]),
            new OperatorSecretReference("vault", "credential"), new OperatorNumber(1.5m), new OperatorBoolean(true),
            new OperatorDate(new DateOnly(2026, 12, 5)), new OperatorTime(new TimeOnly(10, 0)),
            new OperatorDateTime(new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.Zero)),
            new OperatorList([new OperatorText("nested")]),
            new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty.Add("field", new OperatorText("value")))
        ];
        var graph = Graph() with
        {
            Fixtures = values.Select(value => new OperatorFixture(Guid.NewGuid(), "fixture", value)).ToImmutableArray(),
            Classification = new OperatorClassification(new OperatorLiteralInput(new OperatorList([])),
                new OperatorLiteralInput(new OperatorList([])), ["id"], [])
        };
        var json = JsonSerializer.Serialize(new OperatorGraphDocument(graph, []));
        var restored = JsonSerializer.Deserialize<OperatorGraphDocument>(json)!;
        Assert.Equal(values.Select(value => value.GetType()), restored.Graph.Fixtures.Select(fixture => fixture.Value.GetType()));
        Assert.True(restored.Graph.Classification.Match(() => false, _ => true));
        Assert.Contains("\"kind\":\"secret\"", json);
        Assert.DoesNotContain("\"type\":", json);
    }

    [Theory]
    [InlineData("version")]
    [InlineData("unknownProperty")]
    [InlineData("unknownDiscriminator")]
    [InlineData("missingChild")]
    [InlineData("extraChild")]
    [InlineData("duplicateChild")]
    public void Bundle_RejectsInvalidSchemasAndIncompleteOrAmbiguousClosure(string scenario)
    {
        var child = Graph();
        var root = Graph() with { Subgraphs = [Invoke(child)] };
        var json = JsonNode.Parse(JsonSerializer.Serialize(new OperatorGraphDocument(root, [child])))!.AsObject();
        switch (scenario)
        {
            case "version":
                json["schemaVersion"] = "2.0.0";
                break;
            case "unknownProperty":
                json["unexpected"] = true;
                break;
            case "unknownDiscriminator":
                json["graph"]!["fixtures"] = new JsonArray(new JsonObject
                {
                    ["id"] = Guid.NewGuid().ToString(), ["name"] = "fixture",
                    ["value"] = new JsonObject { ["kind"] = "unknown", ["value"] = "value" }
                });
                break;
            case "missingChild":
                json["childGraphs"] = new JsonArray();
                break;
            case "extraChild":
                var extra = JsonNode.Parse(JsonSerializer.Serialize(new OperatorGraphDocument(Graph(), [])))!;
                json["childGraphs"]!.AsArray().Add(extra["graph"]!.DeepClone());
                break;
            case "duplicateChild":
                json["childGraphs"]!.AsArray().Add(json["childGraphs"]![0]!.DeepClone());
                break;
        }

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OperatorGraphDocument>(json.ToJsonString()));
    }

    [Fact]
    public void Bundle_ExportRejectsMissingChildrenAndRecursiveGraphs()
    {
        var root = Graph();
        var child = Graph();
        Assert.False(OperatorGraphDocument.Create(root with { Subgraphs = [Invoke(child)] }, []).IsValid);
        root = root with { Subgraphs = [Invoke(root)] };
        Assert.False(OperatorGraphDocument.Create(root, []).IsValid);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<OperatorGraphDocument>("null"));
    }

    [Fact]
    public void Bundle_RoundTripsEntityReferencesAndReusedDefinitionsIntoAResolvablePlan()
    {
        var capability = new OperatorCapability(new OperatorCapabilityReference("sample.transform", new Version(1, 0, 0)),
            "sample.name", OperatorNodeKind.Transformer, OperatorStage.Execution,
            [new OperatorPort("value", OperatorDataType.Text, true)], [new OperatorPort("result", OperatorDataType.Text, true)],
            ImmutableHashSet.Create(OperatorHost.Console), [], false, OperatorRetrySafety.Never);
        var fixture = new OperatorFixture(Guid.NewGuid(), "fixture", new OperatorText("text"));
        var node = new OperatorNode(Guid.NewGuid(), "node", capability.Reference,
            ImmutableDictionary<string, OperatorInput>.Empty.Add("value", new OperatorFixtureInput(fixture.Id)), OperatorErrorPolicy.Skip);
        var child = Graph() with { Nodes = [node], Fixtures = [fixture] };
        var invocation = Invoke(child);
        var reference = new OperatorEntityReference([invocation.Id], new OperatorNodeEntity(node.Id));
        var reuse = new OperatorNodeReuse(Guid.NewGuid(), "reuse", reference,
            ImmutableDictionary<string, OperatorInput>.Empty.Add("value",
                new OperatorEntityInput(new OperatorEntityReference([invocation.Id], new OperatorFixtureEntity(fixture.Id)))), None);
        var root = Graph() with { Subgraphs = [invocation], ReusedNodes = [reuse] };
        var restored = JsonSerializer.Deserialize<OperatorGraphDocument>(
            JsonSerializer.Serialize(new OperatorGraphDocument(root, [child])))!;
        var plan = Value(restored.Graph.Resolve([capability], OperatorHost.Console, restored.ChildGraphs));

        Assert.Equal(2, plan.ExecutionOrder.Length);
        Assert.IsType<OperatorNodeEntity>(restored.Graph.ReusedNodes.Single().Definition.Entity);
        Assert.IsType<OperatorEntityInput>(restored.Graph.ReusedNodes.Single().Inputs["value"]);
    }

    private static OperatorGraph Graph() =>
        new(new VersionedKey<Guid>(Guid.NewGuid(), 1), "graph", [], [], [], [], OperatorErrorPolicy.Stop, None);

    private static OperatorSubgraphInvocation Invoke(OperatorGraph child) =>
        new(Guid.NewGuid(), "child", child.Id, ImmutableDictionary<string, OperatorInput>.Empty,
            ImmutableDictionary<string, string>.Empty, OperatorErrorPolicy.Skip);

    private static T Value<T>(Validation<T> result) =>
        result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
}
