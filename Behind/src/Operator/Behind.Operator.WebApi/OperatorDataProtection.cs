using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Domain;

namespace Behind.Operator.WebApi;

public sealed class OperatorDataProtection(OperatorPayloadProtection protection) : IOperatorDataStorage
{
    private const string KeyPrefix = "operator-data-key:v1:";
    private const string RecordPrefix = "operator-data-record:v1:";
    private static readonly JsonSerializerOptions Options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();

    public string ProtectKey(Guid modelKey, byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length != 32)
        {
            throw new ArgumentException("A 32-byte fingerprint key is required.", nameof(key));
        }
        var id = new VersionedKey<Guid>(modelKey, 1);
        return KeyPrefix + Convert.ToBase64String(protection.Protect(
            OperatorProtectedPayloadKind.FingerprintKey, id, id, key));
    }

    public byte[] UnprotectKey(Guid modelKey, string protectedKey)
    {
        var id = new VersionedKey<Guid>(modelKey, 1);
        var key = protection.Unprotect(OperatorProtectedPayloadKind.FingerprintKey, id, id,
            Decode(protectedKey, KeyPrefix));
        if (key.Length != 32)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new InvalidDataException("The Operator fingerprint key has an invalid length.");
        }
        return key;
    }

    public string ProtectValues(VersionedKey<Guid> recordId, VersionedKey<Guid> modelId,
        ImmutableDictionary<string, OperatorValue> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(values, Options);
        try
        {
            return RecordPrefix + Convert.ToBase64String(protection.Protect(
                OperatorProtectedPayloadKind.DataRecord, recordId, modelId, plaintext));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public ImmutableDictionary<string, OperatorValue> UnprotectValues(
        VersionedKey<Guid> recordId, VersionedKey<Guid> modelId, string protectedValues)
    {
        var plaintext = protection.Unprotect(OperatorProtectedPayloadKind.DataRecord, recordId, modelId,
            Decode(protectedValues, RecordPrefix));
        try
        {
            return JsonSerializer.Deserialize<ImmutableDictionary<string, OperatorValue>>(plaintext, Options)
                ?? throw new InvalidDataException("The Operator data record is empty.");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    private static byte[] Decode(string value, string prefix)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!value.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException("A protected Operator data value is required.");
        }
        try
        {
            return Convert.FromBase64String(value[prefix.Length..]);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("The protected Operator data value is malformed.", exception);
        }
    }
}
