using Behind.Common;
using Behind.Operator.Domain;

namespace Behind.Operator.Database;

public interface IOperatorRunStorage
{
    string Protect(OperatorRun run);

    OperatorRun Read(string snapshot, VersionedKey<Guid> runId, VersionedKey<Guid> graphId);
}
