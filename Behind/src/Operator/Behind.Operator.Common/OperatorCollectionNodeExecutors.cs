using System.Collections.Immutable;
using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Common;

public static class OperatorCollectionNodeExecutors
{
    public static ImmutableArray<IOperatorNodeExecutor> CreateAll(OperatorBuiltInNodeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        ImmutableArray<IOperatorNodeExecutor> executors =
        [
            new CollectionItemExecutor(configuration),
            new CollectionFieldExecutor(configuration),
            new CollectionFindExecutor(configuration),
            new CollectionAppendExecutor(configuration),
            new CollectionAddFieldExecutor(configuration)
        ];
        return executors.AddRange(executors.Select(executor => new ExecutionStageNodeExecutor(executor)));
    }
}

internal abstract class CollectionSelectorExecutor(
    string key, ImmutableArray<OperatorPort> inputs, OperatorBuiltInNodeConfiguration configuration,
    ImmutableArray<OperatorPort> outputs = default)
    : BuiltInExecutor(key, key, OperatorNodeKind.Transformer, OperatorStage.DataCollection, inputs,
        OperatorDataType.Object, configuration, OperatorRetrySafety.Idempotent, outputPorts: outputs.IsDefault ?
        [
            new OperatorPort("text", OperatorDataType.Text, false),
            new OperatorPort("texts", OperatorDataType.TextList, false),
            new OperatorPort("secret", OperatorDataType.Secret, false),
            new OperatorPort("number", OperatorDataType.Number, false),
            new OperatorPort("boolean", OperatorDataType.Boolean, false),
            new OperatorPort("date", OperatorDataType.Date, false),
            new OperatorPort("time", OperatorDataType.Time, false),
            new OperatorPort("dateTime", OperatorDataType.DateTime, false),
            new OperatorPort("list", OperatorDataType.List, false),
            new OperatorPort("object", OperatorDataType.Object, false)
        ] : outputs)
{
    protected Validation<ImmutableDictionary<string, OperatorValue>> Selected(
        OperatorValue value, CancellationToken cancellationToken)
    {
        var pending = new Stack<(OperatorValue Value, int Depth)>();
        pending.Push((value, 1));
        var items = 0;
        long characters = 0;
        while (pending.TryPop(out var entry))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++items > Configuration.MaximumListItems
                || entry.Value is OperatorList or OperatorObject or OperatorTextList
                    && entry.Depth > Configuration.MaximumStructuredDataDepth)
            {
                throw Error("operator.resource.limit", "Selected values exceed the configured item or depth limit.");
            }
            switch (entry.Value)
            {
                case OperatorText text:
                    AddCharacters(text.Value.Length);
                    break;
                case OperatorSecretReference secret:
                    AddCharacters((long)secret.Provider.Length + secret.Key.Length);
                    break;
                case OperatorTextList texts:
                    Reserve(texts.Values.Length);
                    items += texts.Values.Length;
                    foreach (var text in texts.Values)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        AddCharacters(text.Length);
                    }
                    break;
                case OperatorList list:
                    Reserve(list.Values.Length);
                    foreach (var child in list.Values)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        pending.Push((child, entry.Depth + 1));
                    }
                    break;
                case OperatorObject obj:
                    Reserve(obj.Values.Count);
                    foreach (var child in obj.Values)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        AddCharacters(child.Key.Length);
                        pending.Push((child.Value, entry.Depth + 1));
                    }
                    break;
                case OperatorNumber or OperatorBoolean or OperatorDate or OperatorTime or OperatorDateTime:
                    break;
                default:
                    throw Error("operator.collection.invalid", "The selected value is unsupported.");
            }
        }

        var port = value switch
        {
            OperatorText => "text",
            OperatorTextList => "texts",
            OperatorSecretReference => "secret",
            OperatorNumber => "number",
            OperatorBoolean => "boolean",
            OperatorDate => "date",
            OperatorTime => "time",
            OperatorDateTime => "dateTime",
            OperatorList => "list",
            OperatorObject => "object",
            _ => throw Error("operator.collection.invalid", "The selected value is unsupported.")
        };
        return Output(port, value);

        void Reserve(int count)
        {
            if (count > Configuration.MaximumListItems - items - pending.Count)
            {
                throw Error("operator.resource.limit", "Selected values exceed the configured item limit.");
            }
        }

        void AddCharacters(long count)
        {
            characters += count;
            if (characters > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Selected values exceed the configured text limit.");
            }
        }
    }

    protected Option<OperatorValue> Field(OperatorObject value, string name, ref long work, CancellationToken cancellationToken)
    {
        Option<OperatorValue> result = None;
        foreach (var field in value.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            work += (long)field.Key.Length + 1;
            if (work > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Collection lookup exceeds the configured text limit.");
            }
            if (string.Equals(field.Key, name, StringComparison.Ordinal))
            {
                result = Some(field.Value);
            }
        }
        return result;
    }
}

internal abstract class CollectionBuilderExecutor(
    string key, ImmutableArray<OperatorPort> inputs, OperatorBuiltInNodeConfiguration configuration,
    OperatorPort output) : CollectionSelectorExecutor(key, inputs, configuration, [output])
{
    protected static readonly ImmutableArray<OperatorPort> ItemInputs =
    [
        Input("text", OperatorDataType.Text, false),
        Input("texts", OperatorDataType.TextList, false),
        Input("secret", OperatorDataType.Secret, false),
        Input("number", OperatorDataType.Number, false),
        Input("boolean", OperatorDataType.Boolean, false),
        Input("date", OperatorDataType.Date, false),
        Input("time", OperatorDataType.Time, false),
        Input("dateTime", OperatorDataType.DateTime, false),
        Input("list", OperatorDataType.List, false),
        Input("object", OperatorDataType.Object, false)
    ];

    protected static OperatorValue Item(OperatorNodeExecution execution)
    {
        Option<OperatorValue> selected = None;
        foreach (var port in ItemInputs)
        {
            if (!execution.Inputs.TryGetValue(port.Name, out var value))
            {
                continue;
            }
            if (value.Type != port.Type || selected.Match(() => false, _ => true))
            {
                throw Error("operator.collection.input", "Supply exactly one correctly typed item.");
            }
            selected = Some(value);
        }
        return selected.Match(
            () => throw Error("operator.collection.input", "Supply exactly one correctly typed item."), value => value);
    }
}

internal sealed class CollectionAppendExecutor : CollectionBuilderExecutor
{
    public CollectionAppendExecutor(OperatorBuiltInNodeConfiguration configuration) : base(
        "operator.transform.append-list",
        [Input("source", OperatorDataType.List, false), .. ItemInputs], configuration,
        new OperatorPort("list", OperatorDataType.List, true))
    {
    }

    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = execution.Inputs.ContainsKey("source")
            ? (OperatorList)Value(execution, "source", OperatorDataType.List)
            : new OperatorList([]);
        if (source.Values.Length >= Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "The list exceeds the configured item limit.");
        }
        var result = new OperatorList(source.Values.Add(Item(execution)));
        return ValueTask.FromResult(Selected(result, cancellationToken));
    }
}

internal sealed class CollectionAddFieldExecutor : CollectionBuilderExecutor
{
    public CollectionAddFieldExecutor(OperatorBuiltInNodeConfiguration configuration) : base(
        "operator.transform.add-object-field",
        [Input("source", OperatorDataType.Object, false), Input("field", OperatorDataType.Text), .. ItemInputs],
        configuration, new OperatorPort("object", OperatorDataType.Object, true))
    {
    }

    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var source = execution.Inputs.ContainsKey("source")
            ? (OperatorObject)Value(execution, "source", OperatorDataType.Object)
            : new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty);
        var name = Text(execution, "field").Value;
        CheckTextLength(name, "field name");
        if (source.Values.Count >= Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "The object exceeds the configured item limit.");
        }
        long work = 0;
        if (Field(source, name, ref work, cancellationToken).Match(() => false, _ => true))
        {
            throw Error("operator.collection.duplicate", "The object field already exists.");
        }
        var values = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
        foreach (var field in source.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            values.Add(field.Key, field.Value);
        }
        values.Add(name, Item(execution));
        return ValueTask.FromResult(Selected(new OperatorObject(values.ToImmutable()), cancellationToken));
    }
}

internal sealed class CollectionItemExecutor(OperatorBuiltInNodeConfiguration configuration) : CollectionSelectorExecutor(
    "operator.transform.list-item",
    [Input("value", OperatorDataType.List, false), Input("texts", OperatorDataType.TextList, false),
        Input("index", OperatorDataType.Number)], configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var hasList = execution.Inputs.ContainsKey("value");
        if (hasList == execution.Inputs.ContainsKey("texts"))
        {
            throw Error("operator.collection.input", "Supply exactly one list or text list.");
        }
        if (!execution.Inputs.ContainsKey("index"))
        {
            throw Error("operator.input.missing", "Input 'index' is required.");
        }
        var index = Number(execution, "index", -1).Value;
        if (index != decimal.Truncate(index) || index < 0 || index > int.MaxValue)
        {
            throw Error("operator.collection.index", "The list index must be a nonnegative integer.");
        }
        OperatorValue selected;
        if (hasList)
        {
            var list = (OperatorList)Value(execution, "value", OperatorDataType.List);
            if (list.Values.Length > Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "The list exceeds the configured item limit.");
            }
            if (index >= list.Values.Length)
            {
                throw Error("operator.collection.index", "The list index is out of range.");
            }
            selected = list.Values[(int)index];
        }
        else
        {
            var texts = (OperatorTextList)Value(execution, "texts", OperatorDataType.TextList);
            if (texts.Values.Length > Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "The list exceeds the configured item limit.");
            }
            if (index >= texts.Values.Length)
            {
                throw Error("operator.collection.index", "The list index is out of range.");
            }
            selected = new OperatorText(texts.Values[(int)index]);
        }
        return ValueTask.FromResult(Selected(selected, cancellationToken));
    }
}

internal sealed class CollectionFieldExecutor(OperatorBuiltInNodeConfiguration configuration) : CollectionSelectorExecutor(
    "operator.transform.object-field",
    [Input("value", OperatorDataType.Object), Input("field", OperatorDataType.Text)], configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = (OperatorObject)Value(execution, "value", OperatorDataType.Object);
        var field = Text(execution, "field").Value;
        CheckTextLength(field, "field name");
        if (value.Values.Count > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "The object exceeds the configured item limit.");
        }
        long work = 0;
        var selected = Field(value, field, ref work, cancellationToken)
            .Match(() => throw Error("operator.collection.missing", "The object field is unavailable."), item => item);
        return ValueTask.FromResult(Selected(selected, cancellationToken));
    }
}

internal sealed class CollectionFindExecutor(OperatorBuiltInNodeConfiguration configuration) : CollectionSelectorExecutor(
    "operator.transform.find-record",
    [Input("value", OperatorDataType.List), Input("field", OperatorDataType.Text), Input("match", OperatorDataType.Text)],
    configuration, [new OperatorPort("object", OperatorDataType.Object, true)])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var list = (OperatorList)Value(execution, "value", OperatorDataType.List);
        var field = Text(execution, "field").Value;
        var match = Text(execution, "match").Value;
        CheckTextLength(field, "field name");
        CheckTextLength(match, "match value");
        if (list.Values.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "The list exceeds the configured item limit.");
        }
        long work = 0;
        long fields = 0;
        Option<OperatorObject> selected = None;
        foreach (var item in list.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item is not OperatorObject record)
            {
                throw Error("operator.collection.input", "Every record must be an object.");
            }
            fields += record.Values.Count;
            if (fields > Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "Collection lookup exceeds the configured item limit.");
            }
            var found = Field(record, field, ref work, cancellationToken);
            found.ForEach(value =>
            {
                if (value is not OperatorText text)
                {
                    throw Error("operator.collection.input", "The matching field must contain text.");
                }
                work += text.Value.Length;
                if (work > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "Collection lookup exceeds the configured text limit.");
                }
                if (string.Equals(text.Value, match, StringComparison.Ordinal))
                {
                    if (selected.Match(() => false, _ => true))
                    {
                        throw Error("operator.collection.ambiguous", "Multiple records match the requested value.");
                    }
                    selected = Some(record);
                }
            });
        }
        var result = selected.Match(
            () => throw Error("operator.collection.missing", "The requested record is unavailable."), value => value);
        return ValueTask.FromResult(Selected(result, cancellationToken));
    }
}
