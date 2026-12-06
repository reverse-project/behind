using Behind.Common;
using Behind.Operator.Domain;

namespace Behind.Operator.Database;

public sealed record OperatorRunRecord([property: Sensible] string State)
{
    [Sensible]
    public Option<OperatorRun> PendingRun { get; init; }

    public override string ToString() => nameof(OperatorRunRecord);
}
