using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public static class OperatorClassificationExtensions
{
    public static Validation<string> MatchKey(OperatorObject item, ImmutableArray<string> matchingKeys)
    {
        if (matchingKeys.IsDefaultOrEmpty)
        {
            return Invalid<string>(Error("operator.classification.matchKeysRequired"));
        }

        var parts = new List<string>();
        foreach (var key in matchingKeys)
        {
            if (!item.Values.TryGetValue(key, out var value))
            {
                return Invalid<string>(Error("operator.classification.missingMatchKey"));
            }

            Option<string> part = value switch
            {
                OperatorText text => $"text:{text.Value}",
                OperatorNumber number => $"number:{number.Value.ToString("G29", CultureInfo.InvariantCulture)}",
                OperatorBoolean boolean => $"boolean:{boolean.Value}",
                OperatorDate date => $"date:{date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
                OperatorTime time => $"time:{time.Value.ToString("HH:mm:ss.fffffff", CultureInfo.InvariantCulture)}",
                OperatorDateTime dateTime => $"datetime:{dateTime.Value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)}",
                _ => None
            };
            if (part.Match(() => true, _ => false))
            {
                return Invalid<string>(Error("operator.classification.invalidMatchKeyType"));
            }

            part.ForEach(parts.Add);
        }

        return JsonSerializer.Serialize(parts);
    }

    internal static Validation<OperatorClassificationReport> Classify(
        OperatorExecutionPlan plan,
        OperatorValue expected,
        OperatorValue observed,
        Func<Guid, Option<OperatorNodeOutcome>> outcome)
    {
        var definition = plan.Graph.Classification.Match(
            () => throw new InvalidOperationException("Classification is disabled."),
            value => value);
        if (expected is not OperatorList expectedList || observed is not OperatorList observedList)
        {
            return Invalid<OperatorClassificationReport>(Error("operator.classification.expectedLists"));
        }

        var errors = new List<Error>();
        var expectedItems = Index(expectedList);
        var observedItems = Index(observedList);
        if (errors.Count > 0)
        {
            return Invalid<OperatorClassificationReport>(errors.ToImmutableArray());
        }

        var rules = new List<(Guid Id, bool Ignore, OperatorValue Value)>();
        foreach (var id in definition.RuleNodes)
        {
            var result = outcome(id);
            if (result.Match(() => true, value => value.Status != OperatorNodeStatus.Succeeded))
            {
                return new OperatorClassificationReport([], []) { IsComplete = false };
            }

            var nodeOutcome = result.Match(() => throw new InvalidOperationException(), value => value);
            if (!nodeOutcome.Outputs.TryGetValue("result", out var value) || value is not (OperatorBoolean or OperatorObject))
            {
                return Invalid<OperatorClassificationReport>(Error("operator.classification.invalidRuleResult"));
            }

            rules.Add((id, plan.Nodes.Single(node => node.Node.Id == id).Capability.Kind == OperatorNodeKind.Ignore, value));
        }

        var items = ImmutableArray.CreateBuilder<OperatorClassifiedItem>();
        var violations = ImmutableArray.CreateBuilder<OperatorRuleViolation>();
        foreach (var key in expectedItems.Keys.Union(observedItems.Keys).Order(StringComparer.Ordinal))
        {
            var ignored = false;
            foreach (var rule in rules.Where(rule => rule.Ignore))
            {
                ReadRule(rule.Value, key, true).Match(failures => errors.AddRange(failures), value => ignored |= value);
            }

            if (ignored)
            {
                items.Add(new OperatorClassifiedItem(key, OperatorClassificationStatus.Ignored, "Explicit ignore rule."));
            }
            else if (!observedItems.ContainsKey(key))
            {
                items.Add(new OperatorClassifiedItem(key, OperatorClassificationStatus.Missing, "Expected item is absent."));
            }
            else if (!expectedItems.ContainsKey(key))
            {
                items.Add(new OperatorClassifiedItem(key, OperatorClassificationStatus.Extra, "Observed item was not expected."));
            }
            else
            {
                var passed = true;
                foreach (var rule in rules.Where(rule => !rule.Ignore))
                {
                    ReadRule(rule.Value, key, false).Match(
                        failures => errors.AddRange(failures),
                        value =>
                        {
                            if (!value)
                            {
                                passed = false;
                                violations.Add(new OperatorRuleViolation(rule.Id, key, "Rule predicate was false."));
                            }
                        });
                }

                if (passed)
                {
                    items.Add(new OperatorClassifiedItem(key, OperatorClassificationStatus.Passed, "All applicable rules passed."));
                }
            }
        }

        return errors.Count > 0
            ? Invalid<OperatorClassificationReport>(errors.ToImmutableArray())
            : new OperatorClassificationReport(items.ToImmutable(), violations.ToImmutable());

        Dictionary<string, OperatorObject> Index(OperatorList list)
        {
            var index = new Dictionary<string, OperatorObject>(StringComparer.Ordinal);
            foreach (var item in list.Values)
            {
                if (item is not OperatorObject record)
                {
                    errors.Add(Error("operator.classification.expectedObjects"));
                    continue;
                }

                MatchKey(record, definition.MatchingKeys).Match(
                    failures => errors.AddRange(failures),
                    key =>
                    {
                        if (!index.TryAdd(key, record))
                        {
                            errors.Add(Error("operator.classification.duplicateMatchKey"));
                        }
                    });
            }

            return index;
        }
    }

    private static Validation<bool> ReadRule(OperatorValue result, string key, bool ignore) => result switch
    {
        OperatorBoolean boolean => boolean.Value,
        OperatorObject map when map.Values.TryGetValue(key, out var value) && value is OperatorBoolean boolean => boolean.Value,
        OperatorObject map when ignore && !map.Values.ContainsKey(key) => false,
        _ => Invalid<bool>(Error("operator.classification.missingOrInvalidPredicate"))
    };
}
