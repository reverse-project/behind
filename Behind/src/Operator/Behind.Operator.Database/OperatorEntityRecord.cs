using Behind.Common;
using Behind.Operator.Domain;

namespace Behind.Operator.Database;

public sealed record OperatorEntityRecord([property: Sensible] OperatorEntityDocument Document)
{
    public VersionedKey<Guid> Id => Document.Id;
}
