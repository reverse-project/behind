using System.Collections.Immutable;

namespace Behind.Operator.Domain;

public sealed record OperatorClassification(
    OperatorInput Expected,
    OperatorInput Observed,
    ImmutableArray<string> MatchingKeys,
    ImmutableArray<Guid> RuleNodes);

public enum OperatorClassificationStatus
{
    Passed,
    Ignored,
    Missing,
    Extra
}

public sealed record OperatorClassifiedItem(
    string MatchKey,
    OperatorClassificationStatus Status,
    string Reason);

public sealed record OperatorRuleViolation(Guid RuleNodeId, string MatchKey, string Reason);

public sealed record OperatorClassificationReport(
    ImmutableArray<OperatorClassifiedItem> Items,
    ImmutableArray<OperatorRuleViolation> Violations)
{
    public bool IsComplete { get; init; } = true;

    public bool IsValid =>
        !Items.IsDefault
        && !Violations.IsDefault
        && Items.All(item => Enum.IsDefined(item.Status)
            && !string.IsNullOrWhiteSpace(item.MatchKey) && !string.IsNullOrWhiteSpace(item.Reason))
        && Violations.All(violation => violation.RuleNodeId != Guid.Empty
            && !string.IsNullOrWhiteSpace(violation.MatchKey) && !string.IsNullOrWhiteSpace(violation.Reason));

    public bool IsSatisfied =>
        IsValid && IsComplete
        && Violations.IsEmpty
        && Items.All(item => item.Status is OperatorClassificationStatus.Passed or OperatorClassificationStatus.Ignored);
}
