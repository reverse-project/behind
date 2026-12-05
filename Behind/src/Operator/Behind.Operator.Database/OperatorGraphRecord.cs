using Behind.Common;
using Behind.Operator.Domain;

namespace Behind.Operator.Database;

public sealed record OperatorGraphRecord([property: Sensible] OperatorGraphDocument Document)
{
    public VersionedKey<Guid> Id => Document.Graph.Id;
}
