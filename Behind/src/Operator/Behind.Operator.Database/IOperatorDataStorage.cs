using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;

namespace Behind.Operator.Database;

public interface IOperatorDataStorage
{
    string ProtectKey(Guid modelKey, byte[] key);
    byte[] UnprotectKey(Guid modelKey, string protectedKey);
    string ProtectValues(VersionedKey<Guid> recordId, VersionedKey<Guid> modelId,
        ImmutableDictionary<string, OperatorValue> values);
    ImmutableDictionary<string, OperatorValue> UnprotectValues(
        VersionedKey<Guid> recordId, VersionedKey<Guid> modelId, string protectedValues);
}
