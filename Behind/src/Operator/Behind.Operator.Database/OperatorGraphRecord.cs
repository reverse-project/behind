using Behind.Common;
using Behind.Operator.Domain;

namespace Behind.Operator.Database;

public sealed record OperatorGraphRecord([property: Sensible] OperatorGraphMapDocument Content)
{
    public VersionedKey<Guid> Id => Content.Graph.Id;
}
