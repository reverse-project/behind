using System.Collections.Immutable;
using System.Text.RegularExpressions;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public sealed class OperatorClassificationMappingExecutor : IOperatorNodeExecutor
{
    public const string RecordsInput = "records";
    public const string FieldsInput = "fields";
    public const string RecordsOutput = "records";

    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference("operator.classification.mapping", new Version(1, 0, 0)),
        "operator.classification.mapping",
        OperatorNodeKind.EntityOperation,
        OperatorStage.Execution,
        [
            new OperatorPort(RecordsInput, OperatorDataType.List, true),
            new OperatorPort(FieldsInput, OperatorDataType.Object, true)
        ],
        [new OperatorPort(RecordsOutput, OperatorDataType.List, true)],
        ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console),
        ["Operator.Read"],
        false,
        OperatorRetrySafety.Idempotent);

    public ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (execution.Inputs.Count != 2
            || !execution.Inputs.TryGetValue(RecordsInput, out var recordsValue)
            || recordsValue is not OperatorList records
            || records.Values.IsDefault
            || records.Values.Any(item => item is not OperatorObject)
            || !execution.Inputs.TryGetValue(FieldsInput, out var fieldsValue)
            || fieldsValue is not OperatorObject fields
            || fields.Values.IsEmpty
            || fields.Values.Any(field => field.Value is not OperatorText text
                || !OperatorClassificationValueReader.IsFieldPath(text.Value))
            || fields.Values.Keys.Any(string.IsNullOrWhiteSpace))
        {
            return new(Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.classification.mapping.input.invalid")));
        }

        var mappedRecords = ImmutableArray.CreateBuilder<OperatorValue>(records.Values.Length);
        foreach (var item in records.Values.Cast<OperatorObject>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var mapped = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
            foreach (var (target, sourceValue) in fields.Values)
            {
                var source = ((OperatorText)sourceValue).Value;
                var selected = OperatorClassificationValueReader.ReadPath(item, source);
                if (selected.IsNone())
                {
                    return new(Invalid<ImmutableDictionary<string, OperatorValue>>(
                        Error("operator.classification.mapping.source.missing")));
                }

                mapped.Add(target, selected.Match(() => throw new InvalidOperationException(), value => value));
            }

            mappedRecords.Add(new OperatorObject(mapped.ToImmutable()));
        }

        return new(ImmutableDictionary<string, OperatorValue>.Empty
            .Add(RecordsOutput, new OperatorList(mappedRecords.ToImmutable())));
    }

}

internal static class OperatorClassificationValueReader
{
    public static bool IsFieldPath(string path) =>
        path.Length > 0
        && path.Split('.').All(part => !string.IsNullOrWhiteSpace(part));

    public static Option<OperatorValue> ReadPath(OperatorObject item, string path)
    {
        OperatorObject current = item;
        var parts = path.Split('.');
        for (var index = 0; index < parts.Length; index++)
        {
            if (!current.Values.TryGetValue(parts[index], out var value))
            {
                return None;
            }

            if (index < parts.Length - 1)
            {
                if (value is not OperatorObject child)
                {
                    return None;
                }

                current = child;
            }
        }

        return Some(current.Values[parts[^1]]);
    }
}

public abstract class OperatorClassificationPredicateExecutor : IOperatorNodeExecutor
{
    private readonly TimeSpan _regexTimeout;

    protected OperatorClassificationPredicateExecutor(
        string key,
        string nameKey,
        OperatorNodeKind kind,
        OperatorClassificationExecutionOptions options)
    {
        if (options.RegexTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Regex timeout must be positive.");
        }

        _regexTimeout = options.RegexTimeout;
        Capability = new OperatorCapability(
            new OperatorCapabilityReference(key, new Version(1, 0, 0)),
            nameKey,
            kind,
            OperatorStage.Classification,
            [
                new OperatorPort("items", OperatorDataType.List, true),
                new OperatorPort("matchingKeys", OperatorDataType.TextList, true),
                new OperatorPort("predicate", OperatorDataType.Object, true)
            ],
            [new OperatorPort("result", OperatorDataType.Object, true)],
            ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console),
            ["Operator.Read"],
            false,
            OperatorRetrySafety.Idempotent);
    }

    public OperatorCapability Capability { get; }

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (execution.Inputs.Count != 3
            || !execution.Inputs.TryGetValue("items", out var itemsValue)
            || itemsValue is not OperatorList items
            || items.Values.IsDefault
            || items.Values.Any(item => item is not OperatorObject)
            || !execution.Inputs.TryGetValue("matchingKeys", out var keysValue)
            || keysValue is not OperatorTextList matchingKeys
            || matchingKeys.Values.IsDefaultOrEmpty
            || matchingKeys.Values.Any(string.IsNullOrWhiteSpace)
            || matchingKeys.Values.Distinct(StringComparer.Ordinal).Count() != matchingKeys.Values.Length
            || !execution.Inputs.TryGetValue("predicate", out var predicateValue)
            || predicateValue is not OperatorObject predicate)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.classification.predicate.input.invalid"));
        }

        var parsed = ParsePredicate(predicate, _regexTimeout);
        if (!parsed.IsValid)
        {
            return parsed.Match(
                errors => Invalid<ImmutableDictionary<string, OperatorValue>>(errors),
                _ => throw new InvalidOperationException());
        }

        var rule = parsed.Match(_ => throw new InvalidOperationException(), value => value);
        var results = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
        foreach (var item in items.Values.Cast<OperatorObject>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var keyResult = OperatorClassificationExtensions.MatchKey(item, matchingKeys.Values);
            if (!keyResult.IsValid)
            {
                return keyResult.Match(
                    errors => Invalid<ImmutableDictionary<string, OperatorValue>>(errors),
                    _ => throw new InvalidOperationException());
            }

            var key = keyResult.Match(_ => throw new InvalidOperationException(), value => value);
            if (results.ContainsKey(key))
            {
                return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.classification.predicate.duplicateMatchKey"));
            }

            var matched = Evaluate(item, rule);
            if (!matched.IsValid)
            {
                return matched.Match(
                    errors => Invalid<ImmutableDictionary<string, OperatorValue>>(errors),
                    _ => throw new InvalidOperationException());
            }

            results.Add(key, new OperatorBoolean(matched.Match(
                _ => throw new InvalidOperationException(), value => value)));
        }

        return ImmutableDictionary<string, OperatorValue>.Empty
            .Add("result", new OperatorObject(results.ToImmutable()));
    }

    private static Validation<Predicate> ParsePredicate(
        OperatorObject predicate,
        TimeSpan regexTimeout)
    {
        if (predicate.Values.Keys.Any(key => key is not ("field" or "operator" or "value"))
            || !predicate.Values.TryGetValue("field", out var fieldValue)
            || fieldValue is not OperatorText field
            || !OperatorClassificationValueReader.IsFieldPath(field.Value)
            || !predicate.Values.TryGetValue("operator", out var operationValue)
            || operationValue is not OperatorText operation)
        {
            return Invalid<Predicate>(Error("operator.classification.predicate.definition.invalid"));
        }

        var requiresValue = operation.Value != "exists";
        var expected = predicate.Values.TryGetValue("value", out var expectedValue)
            ? Some(expectedValue)
            : (Option<OperatorValue>)None;
        if (requiresValue == expected.IsNone()
            || (requiresValue && expected.Match(
                () => true,
                value => value is OperatorSecretReference || !IsComparable(value))))
        {
            return Invalid<Predicate>(Error("operator.classification.predicate.value.invalid"));
        }

        if (operation.Value is not ("exists" or "equals" or "notEquals" or "contains" or "startsWith" or "endsWith" or "regex"))
        {
            return Invalid<Predicate>(Error("operator.classification.predicate.operator.unsupported"));
        }

        if (operation.Value is "contains" or "startsWith" or "endsWith" or "regex"
            && expected.Match(() => true, value => value is not OperatorText))
        {
            return Invalid<Predicate>(Error("operator.classification.predicate.textValueRequired"));
        }

        var regex = (Option<Regex>)None;
        if (operation.Value == "regex")
        {
            var pattern = ((OperatorText)expected.Match(() => throw new InvalidOperationException(), value => value)).Value;
            try
            {
                regex = Some(new Regex(pattern, RegexOptions.CultureInvariant, regexTimeout));
            }
            catch (ArgumentException)
            {
                return Invalid<Predicate>(Error("operator.classification.predicate.regex.invalid"));
            }
        }

        return new Predicate(field.Value, operation.Value, expected, regex);
    }

    private Validation<bool> Evaluate(OperatorObject item, Predicate predicate)
    {
        var selected = OperatorClassificationValueReader.ReadPath(item, predicate.Field);
        if (selected.IsNone())
        {
            return false;
        }

        var actual = selected.Match(() => throw new InvalidOperationException(), value => value);
        if (predicate.Operation == "exists")
        {
            return true;
        }

        var expected = predicate.Expected.Match(() => throw new InvalidOperationException(), value => value);
        return predicate.Operation switch
        {
            "equals" => AreEqual(actual, expected),
            "notEquals" => !AreEqual(actual, expected),
            "contains" => actual is OperatorText contains
                ? contains.Value.Contains(((OperatorText)expected).Value, StringComparison.Ordinal)
                : Invalid<bool>(Error("operator.classification.predicate.actualTextRequired")),
            "startsWith" => actual is OperatorText starts
                ? starts.Value.StartsWith(((OperatorText)expected).Value, StringComparison.Ordinal)
                : Invalid<bool>(Error("operator.classification.predicate.actualTextRequired")),
            "endsWith" => actual is OperatorText ends
                ? ends.Value.EndsWith(((OperatorText)expected).Value, StringComparison.Ordinal)
                : Invalid<bool>(Error("operator.classification.predicate.actualTextRequired")),
            "regex" => EvaluateRegex(actual, predicate.Regex.Match(
                () => throw new InvalidOperationException(), value => value)),
            _ => Invalid<bool>(Error("operator.classification.predicate.operator.unsupported"))
        };
    }

    private static Validation<bool> EvaluateRegex(OperatorValue actual, Regex regex)
    {
        if (actual is not OperatorText text)
        {
            return Invalid<bool>(Error("operator.classification.predicate.actualTextRequired"));
        }

        try
        {
            return regex.IsMatch(text.Value);
        }
        catch (RegexMatchTimeoutException)
        {
            return Invalid<bool>(Error("operator.classification.predicate.regex.timeout"));
        }
    }

    private static bool AreEqual(OperatorValue left, OperatorValue right) =>
        (left, right) switch
        {
            (OperatorText a, OperatorText b) => a.Value == b.Value,
            (OperatorTextList a, OperatorTextList b) => a.Values.SequenceEqual(b.Values, StringComparer.Ordinal),
            (OperatorNumber a, OperatorNumber b) => a.Value == b.Value,
            (OperatorBoolean a, OperatorBoolean b) => a.Value == b.Value,
            (OperatorDate a, OperatorDate b) => a.Value == b.Value,
            (OperatorTime a, OperatorTime b) => a.Value == b.Value,
            (OperatorDateTime a, OperatorDateTime b) => a.Value == b.Value,
            (OperatorList a, OperatorList b) => a.Values.Length == b.Values.Length
                && a.Values.Zip(b.Values).All(pair => AreEqual(pair.First, pair.Second)),
            (OperatorObject a, OperatorObject b) => a.Values.Count == b.Values.Count
                && a.Values.All(pair => b.Values.TryGetValue(pair.Key, out var value) && AreEqual(pair.Value, value)),
            _ => false
        };

    private static bool IsComparable(OperatorValue value) => value switch
    {
        OperatorSecretReference => false,
        OperatorList list => list.Values.All(IsComparable),
        OperatorObject item => item.Values.Values.All(IsComparable),
        _ => true
    };

    private sealed record Predicate(
        string Field,
        string Operation,
        Option<OperatorValue> Expected,
        Option<Regex> Regex);
}

public sealed record OperatorClassificationExecutionOptions(TimeSpan RegexTimeout)
{
    public static OperatorClassificationExecutionOptions Default { get; } =
        new(TimeSpan.FromMilliseconds(100));
}

public sealed class OperatorClassificationRuleExecutor(OperatorClassificationExecutionOptions options)
    : OperatorClassificationPredicateExecutor(
        "operator.classification.rule", "operator.classification.rule",
        OperatorNodeKind.ClassificationRule, options)
{
    public OperatorClassificationRuleExecutor() : this(OperatorClassificationExecutionOptions.Default)
    {
    }
}

public sealed class OperatorClassificationIgnoreExecutor(OperatorClassificationExecutionOptions options)
    : OperatorClassificationPredicateExecutor(
        "operator.classification.ignore", "operator.classification.ignore",
        OperatorNodeKind.Ignore, options)
{
    public OperatorClassificationIgnoreExecutor() : this(OperatorClassificationExecutionOptions.Default)
    {
    }
}
