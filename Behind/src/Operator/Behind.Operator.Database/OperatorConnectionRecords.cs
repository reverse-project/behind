using Behind.Common;

namespace Behind.Operator.Database;

public sealed record OperatorSecretRecord(Guid Id, string Name, [property: Sensible] string ProtectedValue,
    string Kind, string? PublicKey, string OwnersJson, long Version)
{
    public override string ToString() => nameof(OperatorSecretRecord);
}

public sealed record OperatorConnectionRecord(
    Guid Id, string Name, string Provider, string Account, string User, string Warehouse,
    string Database, string Schema, string Role, string Authentication, Guid? SecretId, Guid? PassphraseSecretId);
