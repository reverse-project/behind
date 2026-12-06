using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorCollectionNodeExecutorTests
{
    [Fact]
    public async Task BuildsListsAndObjectsFromTypedItemsWithoutChangingSources()
    {
        var values = new (string Port, OperatorValue Value)[]
        {
            ("text", new OperatorText("hello")),
            ("texts", new OperatorTextList(["a"])),
            ("secret", new OperatorSecretReference("test", "key")),
            ("number", new OperatorNumber(3)),
            ("boolean", new OperatorBoolean(true)),
            ("date", new OperatorDate(new DateOnly(2024, 1, 2))),
            ("time", new OperatorTime(new TimeOnly(3, 4))),
            ("dateTime", new OperatorDateTime(DateTimeOffset.UnixEpoch)),
            ("list", new OperatorList([new OperatorText("x")])),
            ("object", Record(("a", new OperatorText("b"))))
        };
        foreach (var (port, value) in values)
        {
            var sourceList = new OperatorList([new OperatorText("first")]);
            var list = Assert.IsType<OperatorList>((await Execute("append-list",
                Inputs(("source", sourceList), (port, value))))["list"]);
            Assert.Equal(new OperatorValue[] { new OperatorText("first"), value }, list.Values);
            Assert.Single(sourceList.Values);
            var sourceObject = Record(("first", new OperatorNumber(1)));
            var result = Assert.IsType<OperatorObject>((await Execute("add-object-field.execution",
                Inputs(("source", sourceObject), ("field", new OperatorText("second")), (port, value))))["object"]);
            Assert.Equal(value, result.Values["second"]);
            Assert.Single(sourceObject.Values);
        }
        Assert.Single(Assert.IsType<OperatorList>((await Execute("append-list",
            Inputs(("text", new OperatorText("x")))))["list"]).Values);
        Assert.Equal(new OperatorText("x"), Assert.IsType<OperatorObject>((await Execute("add-object-field",
            Inputs(("field", new OperatorText("")), ("text", new OperatorText("x")))))["object"]).Values[""]);
    }

    [Fact]
    public async Task BuildersRejectAmbiguousInputAndDuplicateFields()
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("append-list", Inputs()));
        Assert.Equal("operator.collection.input", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("append-list",
            Inputs(("text", new OperatorText("x")), ("number", new OperatorNumber(1)))));
        Assert.Equal("operator.collection.input", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("append-list",
            Inputs(("text", new OperatorNumber(1)))));
        Assert.Equal("operator.collection.input", error.Code);
        var source = new OperatorObject(ImmutableDictionary.Create<string, OperatorValue>(StringComparer.OrdinalIgnoreCase)
            .Add("Name", new OperatorText("Ada")));
        var input = Inputs(("source", source), ("field", new OperatorText("Name")), ("text", new OperatorText("Bob")));
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("add-object-field", input));
        Assert.Equal("operator.collection.duplicate", error.Code);
        var result = Assert.IsType<OperatorObject>((await Execute("add-object-field",
            input.SetItem("field", new OperatorText("name"))))["object"]);
        Assert.Equal(new OperatorText("Ada"), result.Values["Name"]);
        Assert.Equal(new OperatorText("Bob"), result.Values["name"]);
        Assert.Single(source.Values);
    }

    [Fact]
    public async Task BuildersRespectOutputLimitsAndCancellation()
    {
        var settings = SmallSettings();
        var listInput = Inputs(("source", new OperatorList([new OperatorText("a")])), ("text", new OperatorText("b")));
        Assert.Equal(2, Assert.IsType<OperatorList>((await Execute("append-list", listInput, settings))["list"]).Values.Length);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("append-list",
            listInput.SetItem("source", new OperatorList([new OperatorText("a"), new OperatorText("b")])), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        var fieldInput = Inputs(("field", new OperatorText("f")), ("text", new OperatorText(new string('x', 63))));
        Assert.IsType<OperatorObject>((await Execute("add-object-field", fieldInput, settings))["object"]);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("add-object-field",
            fieldInput.SetItem("text", new OperatorText(new string('x', 64))), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("append-list",
            Inputs(("list", new OperatorList([new OperatorList([])]))), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute("append-list", listInput,
            cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task SelectsTypedListItemsAndObjectFields()
    {
        var values = new (string Port, OperatorValue Value)[]
        {
            ("text", new OperatorText("hello")),
            ("texts", new OperatorTextList(["a", "b"])),
            ("secret", new OperatorSecretReference("test", "key")),
            ("number", new OperatorNumber(3)),
            ("boolean", new OperatorBoolean(true)),
            ("date", new OperatorDate(new DateOnly(2024, 1, 2))),
            ("time", new OperatorTime(new TimeOnly(3, 4))),
            ("dateTime", new OperatorDateTime(DateTimeOffset.UnixEpoch)),
            ("list", new OperatorList([new OperatorText("x")])),
            ("object", Record(("a", new OperatorText("b"))))
        };
        foreach (var (port, value) in values)
        {
            var item = await Execute("list-item", Inputs(("value", new OperatorList([value])), ("index", new OperatorNumber(0))));
            Assert.Equal(value, Assert.Single(item).Value);
            Assert.Equal(port, Assert.Single(item).Key);
            var field = await Execute("object-field", Inputs(("value", Record(("", value))), ("field", new OperatorText(""))));
            Assert.Equal(value, Assert.Single(field).Value);
            Assert.Equal(port, Assert.Single(field).Key);
        }
        var texts = await Execute("list-item.execution", Inputs(("texts", new OperatorTextList(["a", "b"])),
            ("index", new OperatorNumber(1))));
        Assert.Equal(new OperatorText("b"), texts["text"]);
    }

    [Fact]
    public async Task RejectsMissingOrInvalidListItemsAndFields()
    {
        var list = new OperatorList([new OperatorText("x")]);
        foreach (var index in new[] { -1m, 0.5m, 1m, decimal.MaxValue })
        {
            var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("list-item",
                Inputs(("value", list), ("index", new OperatorNumber(index)))));
            Assert.Equal("operator.collection.index", error.Code);
        }
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("list-item", Inputs(("value", list))));
        Assert.Equal("operator.input.missing", exception.Code);
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("list-item",
            Inputs(("value", list), ("texts", new OperatorTextList(["x"])), ("index", new OperatorNumber(0)))));
        Assert.Equal("operator.collection.input", exception.Code);
        var insensitive = new OperatorObject(ImmutableDictionary.Create<string, OperatorValue>(StringComparer.OrdinalIgnoreCase)
            .Add("Name", new OperatorText("Ada")));
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("object-field",
            Inputs(("value", insensitive), ("field", new OperatorText("name")))));
        Assert.Equal("operator.collection.missing", exception.Code);
        Assert.Equal(new OperatorText("Ada"), (await Execute("object-field",
            Inputs(("value", insensitive), ("field", new OperatorText("Name")))))["text"]);
    }

    [Fact]
    public async Task FindsOneRecordByExactTextField()
    {
        var records = new OperatorList([
            Record(("other", new OperatorText("ignored"))),
            Record(("name", new OperatorText("a")), ("id", new OperatorNumber(1))),
            Record(("name", new OperatorText("A")), ("id", new OperatorNumber(2)))
        ]);
        var input = Inputs(("value", records), ("field", new OperatorText("name")), ("match", new OperatorText("A")));
        var result = Assert.IsType<OperatorObject>((await Execute("find-record.execution", input))["object"]);
        Assert.Equal(new OperatorNumber(2), result.Values["id"]);

        var missing = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("find-record",
            input.SetItem("match", new OperatorText("missing"))));
        Assert.Equal("operator.collection.missing", missing.Code);
        var duplicate = new OperatorList([records.Values[1], records.Values[1]]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("find-record",
            input.SetItem("value", duplicate).SetItem("match", new OperatorText("a"))));
        Assert.Equal("operator.collection.ambiguous", error.Code);
        var nonText = new OperatorList([Record(("name", new OperatorNumber(3)))]);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("find-record", input.SetItem("value", nonText)));
        Assert.Equal("operator.collection.input", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("find-record",
            input.SetItem("value", new OperatorList([new OperatorText("not an object")]))));
        Assert.Equal("operator.collection.input", error.Code);
    }

    [Fact]
    public async Task SelectionAndLookupRespectConfiguredLimitsAndCancellation()
    {
        var settings = SmallSettings();
        var item = Inputs(("value", new OperatorList([new OperatorList([new OperatorText("a"), new OperatorText("b")])])),
            ("index", new OperatorNumber(0)));
        Assert.IsType<OperatorList>((await Execute("list-item", item, settings))["list"]);
        var large = new OperatorList([new OperatorText("a"), new OperatorText("b"), new OperatorText("c")]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("list-item", item.SetItem("value", new OperatorList([large])), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        var tooDeep = new OperatorList([new OperatorList([new OperatorList([])])]);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("list-item", item.SetItem("value", new OperatorList([tooDeep])), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        Assert.Equal(new OperatorText(new string('x', 64)), (await Execute("object-field",
            Inputs(("value", Record(("field", new OperatorText(new string('x', 64))))),
                ("field", new OperatorText("field"))), settings))["text"]);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("object-field", Inputs(("value", Record(("field", new OperatorText(new string('x', 65))))),
                ("field", new OperatorText("field"))), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        var records = new OperatorList([Record(("name", new OperatorText("a")), ("id", new OperatorText("1"))),
            Record(("name", new OperatorText("b")), ("id", new OperatorText("2")))]);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("find-record",
            Inputs(("value", records), ("field", new OperatorText("name")), ("match", new OperatorText("a"))), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        var exact = new string('x', 59);
        var findInput = Inputs(("value", new OperatorList([Record(("name", new OperatorText(exact)))])),
            ("field", new OperatorText("name")), ("match", new OperatorText(exact)));
        Assert.IsType<OperatorObject>((await Execute("find-record", findInput, settings))["object"]);
        var above = new string('x', 60);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("find-record",
            findInput.SetItem("value", new OperatorList([Record(("name", new OperatorText(above)))]))
                .SetItem("match", new OperatorText(above)), settings));
        Assert.Equal("operator.resource.limit", error.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute("list-item", item, cancellationToken: cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BuildsClassificationRecordsFromGraphOutputs(bool executionStage)
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll();
        var suffix = executionStage ? ".execution" : "";
        var split = executors.Single(item => item.Capability.Reference.Key == "operator.transform.string" + suffix);
        var item = executors.Single(item => item.Capability.Reference.Key == "operator.transform.list-item" + suffix);
        var field = executors.Single(item => item.Capability.Reference.Key == "operator.transform.add-object-field" + suffix);
        var append = executors.Single(item => item.Capability.Reference.Key == "operator.transform.append-list" + suffix);
        var splitId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var appendId = Guid.NewGuid();
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Build record",
            [
                new OperatorNode(splitId, "Split", split.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorLiteralInput(new OperatorText("one,two")))
                    .Add("operation", new OperatorLiteralInput(new OperatorText("split")))
                    .Add("separator", new OperatorLiteralInput(new OperatorText(","))), None),
                new OperatorNode(itemId, "Select", item.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("texts", new OperatorOutputInput(splitId, "texts"))
                    .Add("index", new OperatorLiteralInput(new OperatorNumber(1))), None),
                new OperatorNode(fieldId, "Build object", field.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("field", new OperatorLiteralInput(new OperatorText("name")))
                    .Add("text", new OperatorOutputInput(itemId, "text")), None),
                new OperatorNode(appendId, "Build list", append.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("object", new OperatorOutputInput(fieldId, "object")), None)
            ], [], [], [], OperatorErrorPolicy.Stop, None);
        var engine = new OperatorExecutionEngine(executors, new AllowExecution(), NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "builder", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Console);
        var run = result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value.Root.Run);
        Assert.True(run.Status == OperatorRunStatus.Succeeded,
            run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        var output = Assert.Single(run.Outcomes, outcome => outcome.NodeId == appendId).Outputs["list"];
        var record = Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(output).Values));
        Assert.Equal(new OperatorText("two"), record.Values["name"]);
        var key = OperatorClassificationExtensions.MatchKey(record, ["name"])
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var rule = new OperatorClassificationRuleExecutor();
        var id = Guid.NewGuid();
        var predicate = Record(("field", new OperatorText("name")), ("operator", new OperatorText("equals")),
            ("value", new OperatorText("two")));
        var ruleExecution = new OperatorNodeExecution(new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "Rule", rule.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "rule", DateTimeOffset.UtcNow),
            Inputs(("items", output), ("matchingKeys", new OperatorTextList(["name"])), ("predicate", predicate)), "test");
        var ruleResult = (await rule.ExecuteAsync(ruleExecution, CancellationToken.None))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(new OperatorBoolean(true), Assert.IsType<OperatorObject>(ruleResult["result"]).Values[key]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParsedRecordsCanBeSelectedInAGraph(bool executionStage)
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll();
        var suffix = executionStage ? ".execution" : "";
        var parse = executors.Single(item => item.Capability.Reference.Key == "operator.transform.parse-json" + suffix);
        var find = executors.Single(item => item.Capability.Reference.Key == "operator.transform.find-record" + suffix);
        var field = executors.Single(item => item.Capability.Reference.Key == "operator.transform.object-field" + suffix);
        var parseId = Guid.NewGuid();
        var findId = Guid.NewGuid();
        var fieldId = Guid.NewGuid();
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Select JSON record",
            [
                new OperatorNode(parseId, "Parse", parse.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorLiteralInput(new OperatorText("""[{"name":"first","id":"1"},{"name":"target","id":"2"}]"""))), None),
                new OperatorNode(findId, "Find", find.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorOutputInput(parseId, "list"))
                    .Add("field", new OperatorLiteralInput(new OperatorText("name")))
                    .Add("match", new OperatorLiteralInput(new OperatorText("target"))), None),
                new OperatorNode(fieldId, "Field", field.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("value", new OperatorOutputInput(findId, "object"))
                    .Add("field", new OperatorLiteralInput(new OperatorText("id"))), None)
            ], [], [], [], OperatorErrorPolicy.Stop, None);
        var engine = new OperatorExecutionEngine(executors, new AllowExecution(), NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "selection", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Console);
        var run = result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value.Root.Run);
        Assert.True(run.Status == OperatorRunStatus.Succeeded,
            run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        Assert.Equal(new OperatorText("2"), Assert.Single(run.Outcomes, item => item.NodeId == fieldId).Outputs["text"]);
    }

    private static OperatorBuiltInNodeConfiguration SmallSettings() => new()
    {
        MaximumTextCharacters = 64,
        MaximumRandomTextLength = 64,
        MaximumAlphabetCharacters = 64,
        MaximumRegexPatternCharacters = 64,
        MaximumTemplateOutputCharacters = 64,
        MaximumDateTimeFormatCharacters = 64,
        MaximumCalculationExpressionCharacters = 64,
        MaximumStructuredDataDepth = 2,
        MaximumListItems = 3,
        MaximumGeneratorItems = 3,
        MaximumRegexItems = 3,
        MaximumTemplateValues = 3,
        MaximumTemplateExpansions = 3,
        MaximumCalculationVariables = 3
    };

    private static OperatorObject Record(params (string Name, OperatorValue Value)[] fields) => new(Inputs(fields));

    private static ImmutableDictionary<string, OperatorValue> Inputs(params (string Name, OperatorValue Value)[] values) =>
        values.ToImmutableDictionary(value => value.Name, value => value.Value, StringComparer.Ordinal);

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        string operation, ImmutableDictionary<string, OperatorValue> inputs,
        Option<OperatorBuiltInNodeConfiguration> configuration = default, CancellationToken cancellationToken = default)
    {
        var executor = OperatorCollectionNodeExecutors.CreateAll(configuration.GetOrElse(new OperatorBuiltInNodeConfiguration()))
            .Single(item => item.Capability.Reference.Key == "operator.transform." + operation);
        var id = Guid.NewGuid();
        var execution = new OperatorNodeExecution(new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow), inputs, "test");
        return (await executor.ExecuteAsync(execution, cancellationToken))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
    }

    private sealed class AllowExecution : IOperatorExecutionAuthorization
    {
        public ValueTask<Validation<ValueTuple>> ValidateAsync(
            OperatorCapability capability, OperatorRunContext context, CancellationToken cancellationToken) =>
            new(Valid(new ValueTuple()));
    }
}
