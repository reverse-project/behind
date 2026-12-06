using System.Collections.Immutable;
using Behind.Operator.Common;
using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorDomainTests
{
    private static readonly OperatorCapability Read = Capability("sample.read", OperatorStage.DataCollection, OperatorNodeKind.Query);
    private static readonly OperatorCapability Transform = Capability("sample.transform", OperatorStage.Execution, OperatorNodeKind.Transformer);

    [Fact]
    public void Resolve_OrdersStagesAndDependenciesAndPinsGraphRevision()
    {
        var read = Node(Read);
        var first = Node(Transform, new OperatorOutputInput(read.Id, "result"));
        var second = Node(Transform, new OperatorOutputInput(first.Id, "result"));
        var independent = Node(Read);
        var graph = Graph(second, first, independent, read);
        var plan = Value(graph.Resolve([Read, Transform], OperatorHost.Console));

        Assert.Equal(new[] { independent.Id, read.Id, first.Id, second.Id }, plan.Nodes.Select(node => node.Node.Id));
        Assert.Same(graph, plan.Graph);
        Assert.Equal(7, plan.Graph.Id.Version);
    }

    [Theory]
    [InlineData("missingFixture")]
    [InlineData("wrongType")]
    [InlineData("missingOutput")]
    [InlineData("missingNode")]
    [InlineData("requiredInput")]
    [InlineData("unknownInput")]
    public void Resolve_RejectsInvalidInputBindings(string scenario)
    {
        var read = Node(Read);
        OperatorInput input = scenario switch
        {
            "missingFixture" => new OperatorFixtureInput(Guid.NewGuid()),
            "wrongType" => new OperatorLiteralInput(new OperatorNumber(1)),
            "missingOutput" => new OperatorOutputInput(read.Id, "unknown"),
            "missingNode" => new OperatorOutputInput(Guid.NewGuid(), "result"),
            _ => new OperatorLiteralInput(new OperatorText("value"))
        };
        var transform = Node(Transform, input);
        if (scenario == "requiredInput")
        {
            transform = transform with { Inputs = ImmutableDictionary<string, OperatorInput>.Empty };
        }
        else if (scenario == "unknownInput")
        {
            transform = transform with { Inputs = transform.Inputs.Add("unknown", input) };
        }

        AssertInvalid(Graph(read, transform).Resolve([Read, Transform], OperatorHost.Console), "operator.input.");
    }

    [Fact]
    public void Resolve_UsesFixtureTypesIncludingSecretsWithoutResolvingCredentials()
    {
        var capability = Transform with { Inputs = [new OperatorPort("value", OperatorDataType.Secret, true)] };
        var fixture = new OperatorFixture(Guid.NewGuid(), "credential", new OperatorSecretReference("vault", "private-key"));
        var graph = Graph(Node(capability, new OperatorFixtureInput(fixture.Id))) with { Fixtures = [fixture] };

        Assert.True(graph.Resolve([capability], OperatorHost.Console).IsValid);
        Assert.DoesNotContain("private-key", fixture.Value.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resolve_RejectsCyclesInExplicitAndDataDependencies(bool explicitDependency)
    {
        var first = Node(Transform);
        var second = Node(Transform, new OperatorOutputInput(first.Id, "result"));
        OperatorGraph graph;
        if (explicitDependency)
        {
            graph = Graph(first, second) with { Dependencies = [new OperatorDependency(second.Id, first.Id)] };
        }
        else
        {
            first = first with { Inputs = first.Inputs.SetItem("value", new OperatorOutputInput(second.Id, "result")) };
            graph = Graph(first, second);
        }

        AssertInvalid(graph.Resolve([Transform], OperatorHost.Console), "operator.graph.cycle");
    }

    [Fact]
    public void Resolve_RejectsBackwardStageDependencies()
    {
        var execute = Node(Transform);
        var collect = Node(Read);
        var graph = Graph(execute, collect) with { Dependencies = [new OperatorDependency(execute.Id, collect.Id)] };

        AssertInvalid(graph.Resolve([Read, Transform], OperatorHost.Console), "operator.dependency.backwardStage");
    }

    [Fact]
    public void Resolve_RejectsUnavailableVersionsUnsupportedHostsAndInvalidDescriptors()
    {
        var node = Node(Read);
        var wrongVersion = Read with { Reference = Read.Reference with { Version = new Version(2, 0, 0) } };
        AssertInvalid(Graph(node).Resolve([wrongVersion], OperatorHost.Console), "operator.capability.unavailable");

        var webOnly = Read with { Hosts = ImmutableHashSet.Create(OperatorHost.Web) };
        AssertInvalid(Graph(node).Resolve([webOnly], OperatorHost.Console), "operator.capability.unsupportedHost");

        var sideEffectingRead = Read with { HasSideEffects = true };
        AssertInvalid(Graph(node).Resolve([sideEffectingRead], OperatorHost.Console), "operator.capability.invalidOrDuplicate");
        AssertInvalid(Graph(node).Resolve([Read, Read], OperatorHost.Console), "operator.capability.invalidOrDuplicate");
    }

    [Fact]
    public void Resolve_RejectsDuplicateNodesAndUninitializedCollections()
    {
        var read = Node(Read);
        AssertInvalid(Graph(read, read).Resolve([Read], OperatorHost.Web), "operator.node.invalidOrDuplicate");
        AssertInvalid((Graph(read) with { Fixtures = default }).Resolve([Read], OperatorHost.Web), "operator.graph.uninitializedCollection");
    }

    [Fact]
    public void Resolve_RequiresEnabledClassificationAndValidRuleReferences()
    {
        var rule = Capability("sample.rule", OperatorStage.Classification, OperatorNodeKind.ClassificationRule);
        var node = Node(rule);
        AssertInvalid(Graph(node).Resolve([rule], OperatorHost.Console), "operator.classification.disabled");

        var classification = Classification(node.Id);
        var graph = Graph(node) with { Classification = classification };
        Assert.True(graph.Resolve([rule], OperatorHost.Console).IsValid);
        graph = graph with { Classification = classification with { RuleNodes = [Guid.NewGuid()] } };
        AssertInvalid(graph.Resolve([rule], OperatorHost.Console), "operator.classification.invalidRule");
    }

    [Theory]
    [InlineData(OperatorClassificationStatus.Passed, true)]
    [InlineData(OperatorClassificationStatus.Ignored, true)]
    [InlineData(OperatorClassificationStatus.Missing, false)]
    [InlineData(OperatorClassificationStatus.Extra, false)]
    public void ClassificationReport_DistinguishesExpectedOutcomes(OperatorClassificationStatus status, bool expected)
    {
        var report = new OperatorClassificationReport([new OperatorClassifiedItem("item", status, "reason")], []);
        Assert.Equal(expected, report.IsSatisfied);
        Assert.False((report with { Violations = [new OperatorRuleViolation(Guid.NewGuid(), "item", "rule violation")] }).IsSatisfied);
    }

    [Fact]
    public void ClassificationReport_RejectsIncompleteOrUndefinedOutcomes()
    {
        var run = Value(Value(Value(Start(Graph() with { Classification = Classification() }).Advance()).Advance()).Advance());
        OperatorClassificationReport[] reports =
        [
            new(default, []),
            new([new OperatorClassifiedItem("item", (OperatorClassificationStatus)99, "unknown")], []),
            new([], [new OperatorRuleViolation(Guid.Empty, "item", "invalid rule")])
        ];
        foreach (var report in reports)
        {
            Assert.False(report.IsSatisfied);
            Assert.False(run.Complete(report).IsValid);
        }
    }

    [Fact]
    public void Run_UsesFourOrderedStagesAndOptionalClassification()
    {
        var graph = Graph();
        var run = Start(graph);
        Assert.False(run.Complete(None).IsValid);
        run = Value(Value(run.Advance()).Advance());
        Assert.Equal(OperatorStage.Execution, run.Stage);
        Assert.False(run.Advance().IsValid);
        Assert.Equal(OperatorRunStatus.Succeeded, Value(run.Complete(None)).Status);

        var classified = Start(graph with { Classification = Classification() });
        classified = Value(Value(Value(classified.Advance()).Advance()).Advance());
        Assert.Equal(OperatorStage.Classification, classified.Stage);
        Assert.False(classified.Complete(None).IsValid);
        var report = new OperatorClassificationReport([new OperatorClassifiedItem("missing", OperatorClassificationStatus.Missing, "absent")], []);
        var completed = Value(classified.Complete(report));
        Assert.Equal(OperatorRunStatus.Succeeded, completed.Status);
        Assert.False(completed.Classification.Match(() => true, result => result.IsSatisfied));
        Assert.False(completed.Advance().IsValid);
    }

    [Fact]
    public void Run_RecordsSkippedErrorsAsDegradedAndCannotExposeFailedOutputs()
    {
        var run = Value(Value(Start(Graph()).Advance()).Advance());
        var diagnostic = new OperatorDiagnostic("provider.error", "query failed", None);
        var skipped = new OperatorNodeOutcome(Guid.NewGuid(), OperatorStage.Execution,
            OperatorNodeStatus.Skipped, ImmutableDictionary<string, OperatorValue>.Empty, diagnostic);

        Assert.False(run.Record(skipped with { Diagnostic = None }).IsValid);
        Assert.False(run.Record(skipped with { Outputs = skipped.Outputs.Add("result", new OperatorText("fabricated")) }).IsValid);
        Assert.False(run.Record(skipped with { Stage = OperatorStage.DataCollection }).IsValid);
        var updated = Value(run.Record(skipped));
        Assert.Empty(run.Outcomes);
        Assert.False(updated.Record(skipped).IsValid);
        Assert.Equal(OperatorRunStatus.Degraded, Value(updated.Complete(None)).Status);
    }

    [Theory]
    [InlineData(OperatorRunStatus.Failed)]
    [InlineData(OperatorRunStatus.Cancelled)]
    public void Run_TerminalFailuresPreserveDiagnosticsAndRejectFurtherWork(OperatorRunStatus status)
    {
        var run = Start(Graph());
        var diagnostic = new OperatorDiagnostic("operator.stopped", "stopped", None);
        var stopped = Value(run.Terminate(status, diagnostic));

        Assert.Equal(status, stopped.Status);
        Assert.Equal(diagnostic, stopped.Diagnostic.Match(() => throw new InvalidOperationException(), value => value));
        Assert.False(stopped.Advance().IsValid);
        Assert.False(stopped.Complete(None).IsValid);
        Assert.False(stopped.Terminate(status, diagnostic).IsValid);
        Assert.False(run.Terminate(OperatorRunStatus.Succeeded, diagnostic).IsValid);
    }

    [Fact]
    public void Run_PinsIdentityAndRevisionAndNormalizesItsClock()
    {
        var graph = Graph();
        var clock = new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.FromHours(2));
        var context = new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.PodmanCompose, "event-1", clock);
        var run = Value(OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid()), graph, context));

        Assert.Equal(graph.Id, run.GraphId);
        Assert.Equal(TimeSpan.Zero, run.Context.Clock.Offset);
        Assert.Equal(clock.UtcDateTime, run.Context.Clock.UtcDateTime);
        Assert.False(OperatorRun.Start(run.Id, graph with { Id = new VersionedKey<Guid>(Guid.Empty) }, context).IsValid);
        Assert.False(OperatorRun.Start(run.Id, graph, context with { IdentityId = Guid.Empty }).IsValid);
    }

    [Fact]
    public void Node_ErrorPolicyInheritsGraphUnlessExplicitlyOverridden()
    {
        var node = Node(Read);
        Assert.Equal(OperatorErrorPolicy.Stop, node.EffectiveErrorPolicy(OperatorErrorPolicy.Stop));
        Assert.Equal(OperatorErrorPolicy.Skip, node.EffectiveErrorPolicy(OperatorErrorPolicy.Skip));
        Assert.Equal(OperatorErrorPolicy.Stop, (node with { ErrorPolicy = OperatorErrorPolicy.Stop }).EffectiveErrorPolicy(OperatorErrorPolicy.Skip));
    }

    [Fact]
    public void Subgraphs_BindParentInputsExposeOutputsAndRemainStandaloneGraphs()
    {
        var childNode = Node(Transform, new OperatorGraphInput("input"));
        var child = Graph(childNode) with
        {
            Inputs = [new OperatorPort("input", OperatorDataType.Text, true)],
            Outputs = [new OperatorGraphOutput("output", OperatorDataType.Text, new OperatorOutputInput(childNode.Id, "result"))]
        };
        var source = Node(Read);
        var invocation = Invoke(child, new OperatorOutputInput(source.Id, "result"));
        var consumer = Node(Transform, new OperatorOutputInput(invocation.Id, "result"));
        var parent = Graph(consumer, source) with { Subgraphs = [invocation] };
        var plan = Value(parent.Resolve([Read, Transform], OperatorHost.Console, [child]));

        Assert.Equal(new[] { source.Id, childNode.Id, consumer.Id }, plan.ExecutionOrder.Select(address => address.NodeId));
        Assert.Equal(new[] { invocation.Id }, plan.ExecutionOrder[1].InvocationPath);
        var childStep = Assert.Single(plan.Steps.OfType<OperatorSubgraphStep>());
        Assert.Equal(child.Id, childStep.Invocation.ChildGraphId);
        Assert.Same(child, childStep.ChildPlan.Graph);
        Assert.True(child.Resolve([Transform], OperatorHost.Console).IsValid);
    }

    [Theory]
    [InlineData("fixture")]
    [InlineData("input")]
    [InlineData("output")]
    [InlineData("nodeInput")]
    [InlineData("nodeOutput")]
    public void Subgraphs_AllowDirectValueReferencesWithoutOutputAliases(string kind)
    {
        var childNode = Node(Transform, new OperatorGraphInput("input"));
        var fixture = new OperatorFixture(Guid.NewGuid(), "fixture", new OperatorText("text"));
        var child = Graph(childNode) with
        {
            Inputs = [new OperatorPort("input", OperatorDataType.Text, true)],
            Outputs = [new OperatorGraphOutput("output", OperatorDataType.Text, new OperatorOutputInput(childNode.Id, "result"))],
            Fixtures = [fixture]
        };
        var invocation = Invoke(child, new OperatorLiteralInput(new OperatorText("input"))) with
        {
            OutputMappings = ImmutableDictionary<string, string>.Empty
        };
        OperatorGraphEntity entity = kind switch
        {
            "fixture" => new OperatorFixtureEntity(fixture.Id),
            "input" => new OperatorGraphInputEntity("input"),
            "output" => new OperatorGraphOutputEntity("output"),
            "nodeInput" => new OperatorNodeInputEntity(childNode.Id, "value"),
            _ => new OperatorNodeOutputEntity(childNode.Id, "result")
        };
        var consumer = Node(Transform, new OperatorEntityInput(new OperatorEntityReference([invocation.Id], entity)));
        var plan = Value((Graph(consumer) with { Subgraphs = [invocation] }).Resolve([Transform], OperatorHost.Console, [child]));

        Assert.Equal(2, plan.ExecutionOrder.Length);
        if (kind is "output" or "nodeOutput")
        {
            Assert.Equal(new[] { childNode.Id, consumer.Id }, plan.ExecutionOrder.Select(address => address.NodeId));
        }
    }

    [Fact]
    public void Subgraphs_ReuseNestedNodeDefinitionsWithInheritedInputsAndIndependentOverrides()
    {
        var fixture = new OperatorFixture(Guid.NewGuid(), "fixture", new OperatorText("text"));
        var childNode = Node(Transform, new OperatorFixtureInput(fixture.Id));
        var child = Graph(childNode) with { Fixtures = [fixture] };
        var inner = Invoke(child);
        var middle = Graph() with { Subgraphs = [inner] };
        var outer = Invoke(middle);
        var reference = new OperatorEntityReference([outer.Id, inner.Id], new OperatorNodeEntity(childNode.Id));
        var inherited = new OperatorNodeReuse(Guid.NewGuid(), "inherited", reference,
            ImmutableDictionary<string, OperatorInput>.Empty, None);
        var overridden = inherited with
        {
            Id = Guid.NewGuid(),
            Name = "overridden",
            Inputs = inherited.Inputs.Add("value", new OperatorLiteralInput(new OperatorText("other")))
        };
        var parent = Graph() with { Subgraphs = [outer], ReusedNodes = [inherited, overridden] };
        var plan = Value(parent.Resolve([Transform], OperatorHost.Console, [middle, child]));

        Assert.Equal(3, plan.ExecutionOrder.Length);
        Assert.Equal(2, plan.Nodes.Length);
        Assert.All(plan.Nodes, node => Assert.Equal(childNode.Capability, node.Node.Capability));
        Assert.IsType<OperatorEntityInput>(plan.Nodes[0].Node.Inputs["value"]);
        Assert.Equal(new OperatorLiteralInput(new OperatorText("other")), plan.Nodes[1].Node.Inputs["value"]);
        Assert.Equal(new[] { outer.Id, inner.Id }, plan.ExecutionOrder.Single(address => address.NodeId == childNode.Id).InvocationPath);
    }

    [Fact]
    public void Subgraphs_KeepRepeatedInvocationsOfOneRevisionInSeparateScopes()
    {
        var node = Node(Transform);
        var child = Graph(node);
        var first = Invoke(child);
        var second = Invoke(child);
        var plan = Value((Graph() with { Subgraphs = [first, second] }).Resolve([Transform], OperatorHost.Console, [child]));

        Assert.Equal(2, plan.ExecutionOrder.Length);
        Assert.All(plan.ExecutionOrder, address => Assert.Equal(node.Id, address.NodeId));
        Assert.Equal(new[] { first.Id, second.Id }, plan.ExecutionOrder.Select(address => Assert.Single(address.InvocationPath)));
    }

    [Fact]
    public void Subgraphs_ReuseOtherReusedNodesAndRejectDefinitionCycles()
    {
        var node = Node(Transform);
        var reuse = new OperatorNodeReuse(Guid.NewGuid(), "reuse",
            new OperatorEntityReference([], new OperatorNodeEntity(node.Id)),
            ImmutableDictionary<string, OperatorInput>.Empty, None);
        var child = Graph(node) with { ReusedNodes = [reuse] };
        var invocation = Invoke(child);
        var parentReuse = reuse with
        {
            Id = Guid.NewGuid(),
            Definition = new OperatorEntityReference([invocation.Id], new OperatorNodeEntity(reuse.Id))
        };
        var parent = Graph() with { Subgraphs = [invocation], ReusedNodes = [parentReuse] };
        Assert.Equal(3, Value(parent.Resolve([Transform], OperatorHost.Console, [child])).ExecutionOrder.Length);

        reuse = reuse with { Definition = new OperatorEntityReference([], new OperatorNodeEntity(reuse.Id)) };
        AssertInvalid((Graph() with { ReusedNodes = [reuse] }).Resolve([Transform], OperatorHost.Console),
            "operator.subgraph.definitionReferenceCycle");
    }

    [Fact]
    public void Subgraphs_RejectMissingRevisionsInputsMappingsAndPaths()
    {
        var child = Graph() with { Inputs = [new OperatorPort("input", OperatorDataType.Text, true)] };
        var invocation = Invoke(child);
        var parent = Graph() with { Subgraphs = [invocation] };
        AssertInvalid(parent.Resolve([], OperatorHost.Console), "operator.subgraph.unavailable");
        AssertInvalid(parent.Resolve([], OperatorHost.Console, [child with { Id = child.Id with { Version = 8 } }]), "operator.subgraph.unavailable");
        AssertInvalid(parent.Resolve([], OperatorHost.Console, [child]), "operator.subgraph.requiredInput");

        invocation = invocation with
        {
            Inputs = invocation.Inputs.Add("input", new OperatorLiteralInput(new OperatorNumber(1)))
        };
        AssertInvalid((parent with { Subgraphs = [invocation] }).Resolve([], OperatorHost.Console, [child]), "operator.input.missingOrIncompatible");
        invocation = invocation with
        {
            Inputs = invocation.Inputs.SetItem("input", new OperatorLiteralInput(new OperatorText("text"))),
            OutputMappings = invocation.OutputMappings.Add("invalid", "missing")
        };
        AssertInvalid((parent with { Subgraphs = [invocation] }).Resolve([], OperatorHost.Console, [child]), "operator.subgraph.invalidOutputMapping");

        var consumer = Node(Transform, new OperatorEntityInput(
            new OperatorEntityReference([Guid.NewGuid()], new OperatorGraphInputEntity("input"))));
        AssertInvalid(Graph(consumer).Resolve([Transform], OperatorHost.Console), "operator.subgraph.missingEntityPath");
    }

    [Fact]
    public void Subgraphs_RejectDirectAndIndirectRecursion()
    {
        var graph = Graph();
        graph = graph with { Subgraphs = [Invoke(graph)] };
        AssertInvalid(graph.Resolve([], OperatorHost.Console), "operator.subgraph.childInvalid");

        var other = Graph() with { Subgraphs = [Invoke(graph)] };
        graph = graph with { Subgraphs = [Invoke(other)] };
        AssertInvalid(graph.Resolve([], OperatorHost.Console, [other]), "operator.subgraph.childInvalid");
    }

    [Fact]
    public void Subgraphs_DetectCyclesAcrossParentAndChildInputOutputBindings()
    {
        var childNode = Node(Transform, new OperatorGraphInput("input"));
        var child = Graph(childNode) with { Inputs = [new OperatorPort("input", OperatorDataType.Text, true)] };
        var invocation = Invoke(child);
        var parentNode = Node(Transform, new OperatorEntityInput(
            new OperatorEntityReference([invocation.Id], new OperatorNodeOutputEntity(childNode.Id, "result"))));
        invocation = invocation with { Inputs = invocation.Inputs.Add("input", new OperatorOutputInput(parentNode.Id, "result")) };
        var graph = Graph(parentNode) with { Subgraphs = [invocation] };

        AssertInvalid(graph.Resolve([Transform], OperatorHost.Console, [child]), "operator.graph.cycle");
    }

    [Fact]
    public void Subgraphs_RejectBackwardStagesButAllowExecutionOutputsBeforeChildClassification()
    {
        var childNode = Node(Transform);
        var rule = Capability("sample.rule", OperatorStage.Classification, OperatorNodeKind.ClassificationRule);
        var ruleNode = Node(rule);
        var child = Graph(childNode, ruleNode) with { Classification = Classification(ruleNode.Id) };
        var invocation = Invoke(child);
        var reference = new OperatorEntityInput(
            new OperatorEntityReference([invocation.Id], new OperatorNodeOutputEntity(childNode.Id, "result")));
        var collection = Read with { Inputs = [new OperatorPort("value", OperatorDataType.Text, true)] };
        AssertInvalid((Graph(Node(collection, reference)) with { Subgraphs = [invocation] })
            .Resolve([Transform, rule, collection], OperatorHost.Console, [child]), "operator.input.backwardStage");

        var consumer = Node(Transform, reference);
        var plan = Value((Graph(consumer) with { Subgraphs = [invocation] })
            .Resolve([Transform, rule], OperatorHost.Console, [child]));
        Assert.Equal(new[] { childNode.Id, consumer.Id, ruleNode.Id }, plan.ExecutionOrder.Select(address => address.NodeId));
    }

    [Fact]
    public void Subgraphs_BindInputsAtTheActualConsumerStageRatherThanTheWholeInvocation()
    {
        var childRead = Node(Read);
        var childExecute = Node(Transform, new OperatorGraphInput("input"));
        var child = Graph(childExecute, childRead) with { Inputs = [new OperatorPort("input", OperatorDataType.Text, true)] };
        var source = Node(Transform);
        var invocation = Invoke(child, new OperatorOutputInput(source.Id, "result"));
        var plan = Value((Graph(source) with { Subgraphs = [invocation] })
            .Resolve([Read, Transform], OperatorHost.Console, [child]));

        Assert.Equal(new[] { childRead.Id, source.Id, childExecute.Id }, plan.ExecutionOrder.Select(address => address.NodeId));
    }

    private static OperatorSubgraphInvocation Invoke(OperatorGraph child, Option<OperatorInput> input = default) =>
        new(Guid.NewGuid(), "child", child.Id,
            input.Match(() => ImmutableDictionary<string, OperatorInput>.Empty,
                value => ImmutableDictionary<string, OperatorInput>.Empty.Add("input", value)),
            child.Outputs.IsEmpty
                ? ImmutableDictionary<string, string>.Empty
                : ImmutableDictionary<string, string>.Empty.Add("result", child.Outputs[0].Name),
            None);

    private static OperatorCapability Capability(string key, OperatorStage stage, OperatorNodeKind kind) =>
        new(new OperatorCapabilityReference(key, new Version(1, 0, 0)), "sample.name", kind, stage,
            kind == OperatorNodeKind.Transformer ? [new OperatorPort("value", OperatorDataType.Text, true)] : [],
            [new OperatorPort("result", OperatorDataType.Text, false)],
            ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console), [], false, OperatorRetrySafety.Idempotent);

    private static OperatorNode Node(OperatorCapability capability, Option<OperatorInput> input = default) =>
        new(Guid.NewGuid(), "node", capability.Reference,
            capability.Inputs.IsEmpty
                ? ImmutableDictionary<string, OperatorInput>.Empty
                : ImmutableDictionary<string, OperatorInput>.Empty.Add("value",
                    input.Match<OperatorInput>(() => new OperatorLiteralInput(new OperatorText("text")), value => value)),
            None);

    private static OperatorGraph Graph(params OperatorNode[] nodes) =>
        new(new VersionedKey<Guid>(Guid.NewGuid(), 7), "graph", [.. nodes], [], [], [], OperatorErrorPolicy.Stop, None);

    private static OperatorClassification Classification(params Guid[] rules) =>
        new(new OperatorLiteralInput(new OperatorList([])), new OperatorLiteralInput(new OperatorList([])), ["id"], [.. rules]);

    private static OperatorRun Start(OperatorGraph graph) =>
        Value(OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid()), graph,
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "run-1", DateTimeOffset.UtcNow)));

    private static T Value<T>(Validation<T> result) =>
        result.Match(errors => throw new InvalidOperationException(string.Join(", ", errors)), value => value);

    private static void AssertInvalid<T>(Validation<T> result, string code)
    {
        Assert.False(result.IsValid);
        result.Match(
            errors => Assert.Contains(errors, error => error.ToString().StartsWith(code, StringComparison.Ordinal)),
            _ => throw new InvalidOperationException("Expected validation failure."));
    }
}
