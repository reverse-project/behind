using System.Globalization;
using Behind.Common;
using Behind.Common.WebApi.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Operator.WebApi;

public enum OperatorProtectedPayloadKind
{
    Run,
    DataRecord,
    FingerprintKey,
    Secret
}

public sealed class OperatorPayloadProtection(IServiceProvider services)
{
    public byte[] Protect(
        OperatorProtectedPayloadKind kind,
        VersionedKey<Guid> id,
        VersionedKey<Guid> scope,
        byte[] plaintext) => Protector(kind, id, scope).Protect(plaintext);

    public byte[] Unprotect(
        OperatorProtectedPayloadKind kind,
        VersionedKey<Guid> id,
        VersionedKey<Guid> scope,
        byte[] ciphertext) => Protector(kind, id, scope).Unprotect(ciphertext);

    private IDataProtector Protector(
        OperatorProtectedPayloadKind kind, VersionedKey<Guid> id, VersionedKey<Guid> scope)
    {
        if (!Enum.IsDefined(kind) || id is null || id.Key == Guid.Empty || id.Version < 1
            || scope is null || scope.Key == Guid.Empty || scope.Version < 1)
        {
            throw new ArgumentException("Valid Operator payload identities and kind are required.");
        }
        if (services.GetService<CertificateProtectedDataProtection>() is null)
        {
            throw new InvalidOperationException("Operator protected storage requires certificate-protected data protection.");
        }

        var purpose = kind switch
        {
            OperatorProtectedPayloadKind.Run => "run",
            OperatorProtectedPayloadKind.DataRecord => "data-record",
            OperatorProtectedPayloadKind.FingerprintKey => "fingerprint-key",
            OperatorProtectedPayloadKind.Secret => "secret",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return services.GetRequiredService<IDataProtectionProvider>().CreateProtector(
            "Behind.Operator.Payload.v1",
            purpose,
            id.Key.ToString("D"),
            id.Version.ToString(CultureInfo.InvariantCulture),
            scope.Key.ToString("D"),
            scope.Version.ToString(CultureInfo.InvariantCulture));
    }
}
