using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorClassificationNodeExecutorsTests
{
    [Fact]
    public async Task Mapping_ProjectsExplicitNestedFieldsAndFailsWhenAConfiguredFieldIsMissing()
    {
        var executor = new OperatorClassificationMappingExecutor();
        var source = new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("profile", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("id", new OperatorText("user-4"))))
            .Add("private", new OperatorText("not copied")));
        var execution = Execution(executor,
            ("records", new OperatorList([source])),
            ("fields", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("identifier", new OperatorText("profile.id")))));

        var result = await executor.ExecuteAsync(execution, CancellationToken.None);
        var mapped = (OperatorList)result.Match(_ => throw new InvalidOperationException(), value => value["records"]);
        var projected = Assert.IsType<OperatorObject>(Assert.Single(mapped.Values));

        Assert.Equal(new OperatorText("user-4"), projected.Values["identifier"]);
        Assert.DoesNotContain("private", projected.Values.Keys);

        var missing = Execution(executor,
            ("records", new OperatorList([source])),
            ("fields", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("missing", new OperatorText("profile.email")))));
        Assert.False((await executor.ExecuteAsync(missing, CancellationToken.None)).IsValid);
    }

    [Fact]
    public async Task RuleAndIgnore_ProducePerMatchKeyBooleanResults()
    {
        var itemOne = Item("one", "active");
        var itemTwo = Item("two", "ignored");
        var inputs = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("items", new OperatorList([itemOne, itemTwo]))
            .Add("matchingKeys", new OperatorTextList(["id"]))
            .Add("predicate", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("field", new OperatorText("state"))
                .Add("operator", new OperatorText("equals"))
                .Add("value", new OperatorText("active"))));

        var rule = await new OperatorClassificationRuleExecutor().ExecuteAsync(
            Execution(new OperatorClassificationRuleExecutor(), inputs), CancellationToken.None);
        var ignoreInputs = inputs.SetItem("predicate",
            new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("field", new OperatorText("state"))
                .Add("operator", new OperatorText("equals"))
                .Add("value", new OperatorText("ignored"))));
        var ignore = await new OperatorClassificationIgnoreExecutor().ExecuteAsync(
            Execution(new OperatorClassificationIgnoreExecutor(), ignoreInputs), CancellationToken.None);

        var ruleMap = (OperatorObject)rule.Match(_ => throw new InvalidOperationException(), value => value["result"]);
        var ignoreMap = (OperatorObject)ignore.Match(_ => throw new InvalidOperationException(), value => value["result"]);
        Assert.Equal(new OperatorBoolean(true), ruleMap.Values[MatchKey("one")]);
        Assert.Equal(new OperatorBoolean(false), ruleMap.Values[MatchKey("two")]);
        Assert.Equal(new OperatorBoolean(false), ignoreMap.Values[MatchKey("one")]);
        Assert.Equal(new OperatorBoolean(true), ignoreMap.Values[MatchKey("two")]);
    }

    [Fact]
    public async Task Predicate_RejectsDuplicateClassificationKeysAndInvalidRegularExpressions()
    {
        var executor = new OperatorClassificationRuleExecutor();
        var duplicate = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("items", new OperatorList([Item("same", "x"), Item("same", "y")]))
            .Add("matchingKeys", new OperatorTextList(["id"]))
            .Add("predicate", Predicate("state", "exists"));
        var duplicateResult = await executor.ExecuteAsync(Execution(executor, duplicate), CancellationToken.None);
        Assert.False(duplicateResult.IsValid);

        var invalidRegex = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("items", new OperatorList([Item("one", "x")]))
            .Add("matchingKeys", new OperatorTextList(["id"]))
            .Add("predicate", Predicate("state", "regex", "["));
        var regexResult = await executor.ExecuteAsync(Execution(executor, invalidRegex), CancellationToken.None);
        Assert.False(regexResult.IsValid);
    }

    [Fact]
    public async Task Engine_UsesRulesAndIgnoresToClassifyMatchedAndMissingExpectedRecords()
    {
        var rule = new OperatorClassificationRuleExecutor();
        var ignore = new OperatorClassificationIgnoreExecutor();
        var expected = new OperatorList([
            Item("one", "active"),
            Item("missing", "skip"),
            Item("three", "inactive")
        ]);
        var observed = new OperatorList([
            Item("one", "active"),
            Item("three", "inactive")
        ]);
        var ruleNode = ClassificationNode(
            rule,
            expected,
            Predicate("state", "equals", "active"));
        var ignoreNode = ClassificationNode(
            ignore,
            expected,
            Predicate("state", "equals", "skip"));
        var graph = ClassificationGraph(expected, observed, [ruleNode, ignoreNode], [ruleNode.Id, ignoreNode.Id]);

        var ignoredRun = await Execute(graph, [rule, ignore]);
        var ignoredReport = ignoredRun.Classification.Match(
            () => throw new InvalidOperationException(), report => report);

        Assert.Equal(OperatorRunStatus.Succeeded, ignoredRun.Status);
        Assert.Contains(ignoredReport.Items, item =>
            item.MatchKey == MatchKey("one") && item.Status == OperatorClassificationStatus.Passed);
        Assert.Contains(ignoredReport.Items, item =>
            item.MatchKey == MatchKey("missing") && item.Status == OperatorClassificationStatus.Ignored);
        Assert.Contains(ignoredReport.Violations, violation =>
            violation.RuleNodeId == ruleNode.Id && violation.MatchKey == MatchKey("three"));

        var withoutIgnore = ClassificationGraph(expected, observed, [ruleNode], [ruleNode.Id]);
        var missingRun = await Execute(withoutIgnore, [rule, ignore]);
        var missingReport = missingRun.Classification.Match(
            () => throw new InvalidOperationException(), report => report);

        Assert.Contains(missingReport.Items, item =>
            item.MatchKey == MatchKey("missing") && item.Status == OperatorClassificationStatus.Missing);
        Assert.Contains(missingReport.Violations, violation =>
            violation.RuleNodeId == ruleNode.Id && violation.MatchKey == MatchKey("three"));
    }

    private static OperatorNodeExecution Execution(
        IOperatorNodeExecutor executor,
        params (string Name, OperatorValue Value)[] inputs) =>
        Execution(executor, inputs.ToImmutableDictionary(item => item.Name, item => item.Value, StringComparer.Ordinal));

    private static OperatorNodeExecution Execution(
        IOperatorNodeExecutor executor,
        ImmutableDictionary<string, OperatorValue> inputs) =>
        new(new OperatorNodeAddress([], Guid.NewGuid()),
            new OperatorExecutionNode(Guid.NewGuid(), "classification", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "classification-test", DateTimeOffset.UtcNow),
            inputs,
            "classification-idempotency");

    private static OperatorObject Item(string id, string state) =>
        new(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("id", new OperatorText(id))
            .Add("state", new OperatorText(state)));

    private static OperatorObject Predicate(string field, string operation, Option<string> value = default)
    {
        var predicate = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("field", new OperatorText(field))
            .Add("operator", new OperatorText(operation));
        return value.Match(
            () => new OperatorObject(predicate),
            item => new OperatorObject(predicate.Add("value", new OperatorText(item))));
    }

    private static string MatchKey(string id) =>
        OperatorClassificationExtensions.MatchKey(Item(id, "unused"), ["id"]).Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);

    private static OperatorNode ClassificationNode(
        IOperatorNodeExecutor executor,
        OperatorList items,
        OperatorObject predicate) =>
        new(Guid.NewGuid(), executor.Capability.NameKey, executor.Capability.Reference,
            ImmutableDictionary<string, OperatorInput>.Empty
                .Add("items", new OperatorLiteralInput(items))
                .Add("matchingKeys", new OperatorLiteralInput(new OperatorTextList(["id"])))
                .Add("predicate", new OperatorLiteralInput(predicate)),
            None);

    private static OperatorGraph ClassificationGraph(
        OperatorList expected,
        OperatorList observed,
        ImmutableArray<OperatorNode> nodes,
        ImmutableArray<Guid> ruleNodes) =>
        new(new VersionedKey<Guid>(Guid.NewGuid(), 1), "classification graph", nodes, [], [], [],
            OperatorErrorPolicy.Stop,
            new OperatorClassification(
                new OperatorLiteralInput(expected),
                new OperatorLiteralInput(observed),
                ["id"],
                ruleNodes));

    private static async Task<OperatorRun> Execute(
        OperatorGraph graph,
        IEnumerable<IOperatorNodeExecutor> executors)
    {
        var engine = new OperatorExecutionEngine(executors, new AllowExecution(),
            NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(
            new VersionedKey<Guid>(Guid.NewGuid(), 1),
            graph,
            [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "classification-e2e", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty,
            OperatorHost.Console);
        return result.Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)),
            execution => execution.Root.Run);
    }

    private sealed class AllowExecution : IOperatorExecutionAuthorization
    {
        public ValueTask<Validation<ValueTuple>> ValidateAsync(
            OperatorCapability capability,
            OperatorRunContext context,
            CancellationToken cancellationToken) =>
            new(Valid(new ValueTuple()));
    }
}
