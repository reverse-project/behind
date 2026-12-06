using System.Collections.Immutable;
using System.Text.Json;
using Behind.Operator.Common;
using Behind.Operator.Domain;

namespace Behind.Tests.Operator;

public sealed class OperatorExecutionTests
{
    [Fact]
    public async Task Engine_ExecutesParentChildBindingsAndPreservesScopeIdentity()
    {
        var read = Executor("sample.read", OperatorStage.DataCollection, [], execution => new OperatorText("collected"));
        var transform = Executor("sample.transform", OperatorStage.Execution,
            [new OperatorPort("value", OperatorDataType.Text, true)],
            execution => new OperatorText(((OperatorText)execution.Inputs["value"]).Value.ToUpperInvariant()));
        var childNode = Node(transform, new OperatorGraphInput("input"));
        var child = Graph(childNode) with
        {
            Inputs = [new OperatorPort("input", OperatorDataType.Text, true)],
            Outputs = [new OperatorGraphOutput("output", OperatorDataType.Text, new OperatorOutputInput(childNode.Id, "result"))]
        };
        var readNode = Node(read);
        var invocation = Invoke(child, new OperatorOutputInput(readNode.Id, "result"));
        var parentNode = Node(transform, new OperatorOutputInput(invocation.Id, "result"));
        var parent = Graph(parentNode, readNode) with
        {
            Subgraphs = [invocation],
            Outputs = [new OperatorGraphOutput("output", OperatorDataType.Text, new OperatorOutputInput(parentNode.Id, "result"))]
        };

        var exported = OperatorGraphDocument.Create(parent, [child]).Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var imported = JsonSerializer.Deserialize<OperatorGraphDocument>(JsonSerializer.Serialize(exported))!;
        var result = await Run(imported.Graph, [read, transform], imported.ChildGraphs);
        Assert.Equal(OperatorRunStatus.Succeeded, result.Run.Status);
        Assert.Equal(new OperatorText("COLLECTED"), result.Root.Outputs["output"]);
        var nested = Assert.Single(result.Children);
        Assert.Equal(child.Id, nested.Run.GraphId);
        Assert.Equal(new[] { invocation.Id }, nested.InvocationPath);
        Assert.Null(result.Run.Scope);
        Assert.NotNull(nested.Run.Scope);
        Assert.Equal(result.Run.Id.Key, nested.Run.Scope.RootRunId);
        Assert.Equal(nested.InvocationPath, nested.Run.Scope.InvocationPath);
        Assert.Equal(result.Run.Context, nested.Run.Context);
        Assert.Equal(2, transform.Calls.Count);
        Assert.Equal(new OperatorExecutionNode(childNode.Id, childNode.Name, childNode.Capability),
            transform.Calls.Single(call => !call.Address.InvocationPath.IsEmpty).Node);
        Assert.Equal(new OperatorText("collected"), nested.Run.Outcomes.Single().Inputs.Match(
            () => throw new InvalidOperationException(), values => values["value"]));
        Assert.Equal(new OperatorText("COLLECTED"), result.Run.Outcomes.Single(outcome => outcome.NodeId == parentNode.Id).Inputs.Match(
            () => throw new InvalidOperationException(), values => values["value"]));
        Assert.Equal(new OperatorText("COLLECTED"), result.Run.Outputs.Match(
            () => throw new InvalidOperationException(), values => values["output"]));
        Assert.Equal(new OperatorText("COLLECTED"), nested.Run.Outputs.Match(
            () => throw new InvalidOperationException(), values => values["output"]));
        Assert.NotEqual(transform.Calls[0].IdempotencyKey, transform.Calls[1].IdempotencyKey);
        Assert.Equal(OperatorStage.Execution, result.Run.Stage);
    }

    [Fact]
    public async Task Engine_ProvidesActualScopeIdentitiesForRootAndRepeatedNestedInvocations()
    {
        var executor = Executor("sample.identity", OperatorStage.Execution,
            [new OperatorPort("value", OperatorDataType.Text, true)], execution => execution.Inputs["value"]);
        var spoofedIdentity = new OperatorText(Guid.NewGuid().ToString());
        var leaf = Graph(Node(executor, new OperatorLiteralInput(spoofedIdentity))) with
        {
            Id = new VersionedKey<Guid>(Guid.NewGuid(), 7)
        };
        var inner = Invoke(leaf);
        var child = Graph(Node(executor, new OperatorLiteralInput(spoofedIdentity))) with
        {
            Id = new VersionedKey<Guid>(Guid.NewGuid(), 5),
            Subgraphs = [inner]
        };
        var first = Invoke(child);
        var second = Invoke(child);
        var root = Graph(Node(executor, new OperatorLiteralInput(spoofedIdentity))) with
        {
            Id = new VersionedKey<Guid>(Guid.NewGuid(), 3),
            Subgraphs = [first, second]
        };
        var rootRunId = new VersionedKey<Guid>(Guid.NewGuid(), 4);

        var result = await Run(root, [executor], [child, leaf], runId: rootRunId);

        Assert.Equal(OperatorRunStatus.Succeeded, result.Run.Status);
        Assert.Equal(4, result.Children.Length);
        Assert.Equal(5, executor.Calls.Count);
        Assert.Equal(5, result.Children.Select(scope => scope.Run.Id).Append(result.Run.Id).Distinct().Count());
        foreach (var scope in result.Children.Prepend(result.Root))
        {
            var call = Assert.Single(executor.Calls, execution =>
                execution.Address.InvocationPath.SequenceEqual(scope.InvocationPath));
            Assert.Equal(spoofedIdentity, call.Inputs["value"]);
            Assert.Equal(new OperatorExecutionScopeIdentity(scope.Run.GraphId, scope.Run.Id, rootRunId),
                call.ScopeIdentity.Match(() => throw new InvalidOperationException(), value => value));
        }
        Assert.Equal(root.Id, result.Run.GraphId);
        Assert.Equal(2, result.Children.Count(scope => scope.Run.GraphId == child.Id));
        Assert.Equal(2, result.Children.Count(scope => scope.Run.GraphId == leaf.Id));
        Assert.DoesNotContain("ScopeIdentity", JsonSerializer.Serialize(result.Run));
    }

    [Theory]
    [InlineData(OperatorErrorPolicy.Skip, OperatorRunStatus.Degraded, 1)]
    [InlineData(OperatorErrorPolicy.Stop, OperatorRunStatus.Failed, 0)]
    public async Task Engine_HandlesFailuresWithoutFabricatingDependentOutputs(
        OperatorErrorPolicy policy, OperatorRunStatus expected, int independentCalls)
    {
        var failure = Executor("sample.failure", OperatorStage.Execution, [], _ => new OperatorText("unused"));
        failure.Handler = (_, _) => new(Invalid<ImmutableDictionary<string, OperatorValue>>(Error("provider unavailable")));
        var transform = Executor("sample.transform", OperatorStage.Execution,
            [new OperatorPort("value", OperatorDataType.Text, true)], _ => new OperatorText("dependent"));
        var independent = Executor("sample.independent", OperatorStage.Execution, [], _ => new OperatorText("independent"));
        var source = Node(failure);
        var dependent = Node(transform, new OperatorOutputInput(source.Id, "result"));
        var result = await Run(Graph(source, dependent, Node(independent)) with { ErrorPolicy = policy },
            [failure, transform, independent]);

        Assert.Equal(expected, result.Run.Status);
        Assert.Empty(transform.Calls);
        Assert.Equal(independentCalls, independent.Calls.Count);
        Assert.Empty(result.Run.Outcomes.First().Outputs);
        if (policy == OperatorErrorPolicy.Skip)
        {
            Assert.Contains(result.Run.Outcomes, outcome => outcome.NodeId == dependent.Id && outcome.Status == OperatorNodeStatus.Skipped);
        }
    }

    [Fact]
    public async Task Engine_OptionalInputsCanBeAbsentAfterAProducerFailure()
    {
        var failure = Executor("sample.failure", OperatorStage.Execution, [], _ => new OperatorText("unused"));
        failure.Handler = (_, _) => new(Invalid<ImmutableDictionary<string, OperatorValue>>(Error("failed")));
        var optional = Executor("sample.optional", OperatorStage.Execution,
            [new OperatorPort("value", OperatorDataType.Text, false)], execution =>
            new OperatorText(execution.Inputs.ContainsKey("value") ? "present" : "absent"));
        var source = Node(failure);
        var consumer = Node(optional, new OperatorOutputInput(source.Id, "result"));
        var result = await Run(Graph(source, consumer) with { ErrorPolicy = OperatorErrorPolicy.Skip }, [failure, optional]);

        Assert.Equal(OperatorRunStatus.Degraded, result.Run.Status);
        Assert.Equal(new OperatorText("absent"), result.Run.Outcomes.Single(outcome => outcome.NodeId == consumer.Id).Outputs["result"]);
    }

    [Fact]
    public async Task Engine_ChildStopIsHandledByTheInvocationSkipPolicy()
    {
        var failure = Executor("sample.failure", OperatorStage.Execution, [], _ => new OperatorText("unused"));
        failure.Handler = (_, _) => new(Invalid<ImmutableDictionary<string, OperatorValue>>(Error("child failed")));
        var independent = Executor("sample.independent", OperatorStage.Execution, [], _ => new OperatorText("done"));
        var child = Graph(Node(failure));
        var invocation = Invoke(child) with { ErrorPolicy = OperatorErrorPolicy.Skip };
        var result = await Run(Graph(Node(independent)) with { Subgraphs = [invocation] }, [failure, independent], [child]);

        Assert.Equal(OperatorRunStatus.Failed, Assert.Single(result.Children).Run.Status);
        Assert.Equal(OperatorRunStatus.Degraded, result.Run.Status);
        Assert.Single(independent.Calls);
    }

    [Fact]
    public async Task Engine_RequiresPreflightAndLiveAuthorization()
    {
        var executor = Executor("sample.execute", OperatorStage.Execution, [], _ => new OperatorText("done"));
        var authorization = new Authorization { DenyAt = 1 };
        var result = await Run(Graph(Node(executor)), [executor], authorization: authorization);
        Assert.Equal(OperatorRunStatus.Failed, result.Run.Status);
        Assert.Equal(OperatorStage.Resolution, result.Run.Stage);
        Assert.Empty(executor.Calls);

        authorization = new Authorization { DenyAt = 2 };
        result = await Run(Graph(Node(executor)), [executor], authorization: authorization);
        Assert.Equal(OperatorRunStatus.Failed, result.Run.Status);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task Engine_ChecksExecutorAvailabilityBeforeAndDuringExecution()
    {
        var executor = Executor("sample.action", OperatorStage.Execution, [], _ => new OperatorText("done"));
        var earlier = Executor("sample.earlier", OperatorStage.DataCollection, [], _ => new OperatorText("done"));
        executor.IsAvailable = false;
        var result = await Run(Graph(Node(earlier), Node(executor)), [earlier, executor]);
        Assert.Equal(OperatorRunStatus.Failed, result.Run.Status);
        Assert.Equal(OperatorStage.Resolution, result.Run.Stage);
        Assert.Equal("operator.capability.unavailable", result.Run.Diagnostic.Match(() => "", item => item.Code));
        Assert.Empty(earlier.Calls);
        Assert.Empty(executor.Calls);

        executor.IsAvailable = true;
        var before = Executor("sample.before", OperatorStage.DataCollection, [], _ =>
        {
            executor.IsAvailable = false;
            return new OperatorText("done");
        });
        result = await Run(Graph(Node(before), Node(executor)), [before, executor]);
        Assert.Equal(OperatorRunStatus.Failed, result.Run.Status);
        Assert.Equal("operator.capability.unavailable", result.Run.Diagnostic.Match(() => "", item => item.Code));
        Assert.Single(before.Calls);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task Engine_RejectsInvalidRootInputsBeforeExecuting()
    {
        var executor = Executor("sample.execute", OperatorStage.Execution, [], _ => new OperatorText("done"));
        var graph = Graph(Node(executor)) with { Inputs = [new OperatorPort("input", OperatorDataType.Text, true)] };
        var result = await Run(graph, [executor]);
        Assert.Equal(OperatorRunStatus.Failed, result.Run.Status);
        Assert.Equal(OperatorStage.Resolution, result.Run.Stage);
        Assert.Empty(executor.Calls);
    }

    [Fact]
    public async Task Engine_CapturesSuppliedInputsAndResolvedNodeInputs()
    {
        var executor = Executor("sample.transform", OperatorStage.Execution,
            [new OperatorPort("value", OperatorDataType.Text, true)], execution => execution.Inputs["value"]);
        var node = Node(executor, new OperatorGraphInput("input"));
        var graph = Graph(node) with { Inputs = [new OperatorPort("input", OperatorDataType.Text, true)] };
        var inputs = ImmutableDictionary<string, OperatorValue>.Empty.Add("input", new OperatorText("captured"));
        var result = await Run(graph, [executor], inputs: inputs);

        Assert.Equal(inputs, result.Run.Inputs.Match(() => throw new InvalidOperationException(), values => values));
        Assert.Equal(new OperatorText("captured"), result.Run.Outcomes.Single().Inputs.Match(
            () => throw new InvalidOperationException(), values => values["value"]));
    }

    [Fact]
    public async Task Engine_ValidatesOutputsAndHandlesDeclaredExecutionExceptions()
    {
        var executor = Executor("sample.execute", OperatorStage.Execution, [], _ => new OperatorText("done"));
        executor.Handler = (_, _) => new(Valid(ImmutableDictionary<string, OperatorValue>.Empty.Add("result", new OperatorBoolean(true))));
        var result = await Run(Graph(Node(executor)), [executor]);
        Assert.Equal(OperatorRunStatus.Failed, result.Run.Status);
        Assert.Empty(result.Run.Outcomes.Single().Outputs);

        executor.Handler = (_, _) => throw new OperatorExecutionException("provider.failed", "controlled failure");
        result = await Run(Graph(Node(executor)) with { ErrorPolicy = OperatorErrorPolicy.Skip }, [executor]);
        Assert.Equal(OperatorRunStatus.Degraded, result.Run.Status);
        Assert.Contains("controlled failure", result.Run.Outcomes.Single().Diagnostic.ToString());
    }

    [Fact]
    public async Task Engine_CancellationDoesNotBecomeSuccess()
    {
        using var cancellation = new CancellationTokenSource();
        var executor = Executor("sample.execute", OperatorStage.Execution, [], _ => new OperatorText("done"));
        executor.Handler = (_, token) =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return new(Valid(ImmutableDictionary<string, OperatorValue>.Empty));
        };
        var result = await Run(Graph(Node(executor)), [executor], cancellationToken: cancellation.Token);
        Assert.Equal(OperatorRunStatus.Cancelled, result.Run.Status);
        Assert.Empty(result.Root.Outputs);
    }

    [Fact]
    public async Task Engine_ClassifiesPassedIgnoredMissingAndExtraWithoutChangingExecutionSuccess()
    {
        var ignore = Executor("sample.ignore", OperatorStage.Classification, [], _ =>
            new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty.Add(Key("ignore"), new OperatorBoolean(true))),
            OperatorNodeKind.Ignore, OperatorDataType.Object);
        var rule = Executor("sample.rule", OperatorStage.Classification, [], _ => new OperatorBoolean(true),
            OperatorNodeKind.ClassificationRule, OperatorDataType.Boolean);
        var ignoreNode = Node(ignore);
        var ruleNode = Node(rule);
        var graph = Graph(ignoreNode, ruleNode) with
        {
            Classification = new OperatorClassification(new OperatorLiteralInput(Items("a", "missing", "ignore")),
                new OperatorLiteralInput(Items("a", "extra", "ignore")), ["id"], [ignoreNode.Id, ruleNode.Id])
        };
        var result = await Run(graph, [ignore, rule]);
        var report = result.Run.Classification.Match(() => throw new InvalidOperationException(), value => value);

        Assert.Equal(OperatorRunStatus.Succeeded, result.Run.Status);
        Assert.Equal(4, report.Items.Length);
        Assert.Equal(4, report.Items.Select(item => item.Status).Distinct().Count());
        Assert.False(report.IsSatisfied);
        Assert.True(report.IsComplete);
    }

    [Fact]
    public async Task Engine_SeparatesRuleViolationsAndIncompleteEvaluationFromPassedItems()
    {
        var rule = Executor("sample.rule", OperatorStage.Classification, [], _ => new OperatorBoolean(false),
            OperatorNodeKind.ClassificationRule, OperatorDataType.Boolean);
        var node = Node(rule);
        var graph = Graph(node) with
        {
            ErrorPolicy = OperatorErrorPolicy.Skip,
            Classification = new OperatorClassification(new OperatorLiteralInput(Items("a")),
                new OperatorLiteralInput(Items("a")), ["id"], [node.Id])
        };
        var result = await Run(graph, [rule]);
        var report = result.Run.Classification.Match(() => throw new InvalidOperationException(), value => value);
        Assert.Single(report.Violations);
        Assert.Empty(report.Items);

        rule.Handler = (_, _) => new(Invalid<ImmutableDictionary<string, OperatorValue>>(Error("evaluation failed")));
        result = await Run(graph, [rule]);
        report = result.Run.Classification.Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal(OperatorRunStatus.Degraded, result.Run.Status);
        Assert.False(report.IsComplete);
        Assert.False(report.IsSatisfied);
    }

    private static OperatorList Items(params string[] ids) => new(
        ids.Select(id => (OperatorValue)new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorText(id)))).ToImmutableArray());

    private static string Key(string id) => Items(id).Values.OfType<OperatorObject>()
        .Select(item => OperatorClassificationExtensions.MatchKey(item, ["id"]).Match(
            failures => throw new InvalidOperationException(string.Join("; ", failures)), value => value)).Single();

    private static ExecutorAdapter Executor(
        string key, OperatorStage stage, ImmutableArray<OperatorPort> inputs,
        Func<OperatorNodeExecution, OperatorValue> value,
        OperatorNodeKind kind = OperatorNodeKind.Transformer, OperatorDataType output = OperatorDataType.Text) =>
        new(new OperatorCapability(new OperatorCapabilityReference(key, new Version(1, 0, 0)), "sample.name",
            kind, stage, inputs, [new OperatorPort("result", output, true)],
            ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console), [], false, OperatorRetrySafety.Never),
            (execution, _) => new(Valid(ImmutableDictionary<string, OperatorValue>.Empty.Add("result", value(execution)))));

    private static OperatorNode Node(ExecutorAdapter executor, Option<OperatorInput> input = default) =>
        new(Guid.NewGuid(), "node", executor.Capability.Reference,
            input.Match(() => ImmutableDictionary<string, OperatorInput>.Empty,
                value => ImmutableDictionary<string, OperatorInput>.Empty.Add("value", value)), None);

    private static OperatorGraph Graph(params OperatorNode[] nodes) =>
        new(new VersionedKey<Guid>(Guid.NewGuid(), 1), "graph", [.. nodes], [], [], [], OperatorErrorPolicy.Stop, None);

    private static OperatorSubgraphInvocation Invoke(OperatorGraph child, Option<OperatorInput> input = default) =>
        new(Guid.NewGuid(), "child", child.Id,
            input.Match(() => ImmutableDictionary<string, OperatorInput>.Empty,
                value => ImmutableDictionary<string, OperatorInput>.Empty.Add("input", value)),
            child.Outputs.IsEmpty ? ImmutableDictionary<string, string>.Empty
                : ImmutableDictionary<string, string>.Empty.Add("result", "output"), None);

    private static async Task<OperatorExecutionResult> Run(
        OperatorGraph graph,
        ImmutableArray<ExecutorAdapter> executors,
        ImmutableArray<OperatorGraph> children = default,
        Option<Authorization> authorization = default,
        CancellationToken cancellationToken = default,
        ImmutableDictionary<string, OperatorValue>? inputs = null,
        VersionedKey<Guid>? runId = null)
    {
        var engine = new OperatorExecutionEngine(executors, authorization.Match(() => new Authorization(), value => value),
            NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(runId ?? new VersionedKey<Guid>(Guid.NewGuid()), graph,
            children.IsDefault ? [] : children,
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            inputs ?? ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Console, cancellationToken);
        return result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
    }

    private sealed class Authorization : IOperatorExecutionAuthorization
    {
        public int DenyAt { get; init; }
        private int _calls;

        public ValueTask<Validation<ValueTuple>> ValidateAsync(
            OperatorCapability capability, OperatorRunContext context, CancellationToken cancellationToken) =>
            new(++_calls == DenyAt ? Invalid<ValueTuple>(Error("denied")) : Valid(new ValueTuple()));
    }

    private sealed class ExecutorAdapter(
        OperatorCapability capability,
        Func<OperatorNodeExecution, CancellationToken, ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>>> handler)
        : IOperatorNodeExecutor, IOperatorNodeExecutorAvailability
    {
        public OperatorCapability Capability { get; } = capability;
        public bool IsAvailable { get; set; } = true;
        public List<OperatorNodeExecution> Calls { get; } = [];
        public Func<OperatorNodeExecution, CancellationToken, ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>>> Handler { get; set; } = handler;

        public ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution, CancellationToken cancellationToken)
        {
            Calls.Add(execution);
            return Handler(execution, cancellationToken);
        }
    }
}
