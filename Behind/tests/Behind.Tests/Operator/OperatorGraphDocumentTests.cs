using System.Collections.Immutable;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common.Configuration;
using Behind.Operator.Common;
using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorGraphDocumentTests
{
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
