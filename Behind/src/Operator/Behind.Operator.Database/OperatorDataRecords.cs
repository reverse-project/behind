using Behind.Common;

namespace Behind.Operator.Database;

public sealed record OperatorDataKey(Guid ModelKey, [property: Sensible] string ProtectedKey)
{
    public override string ToString() => nameof(OperatorDataKey);
}

public sealed record OperatorDataRecord(
    Guid ModelKey,
    long ModelVersion,
    [property: Sensible] string IdentityFingerprint,
    [property: Sensible] string DataFingerprint,
    [property: Sensible] string ProtectedValues)
{
    public override string ToString() => nameof(OperatorDataRecord);
}
