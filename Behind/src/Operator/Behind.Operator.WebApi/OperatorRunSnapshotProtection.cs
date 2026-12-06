using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;

namespace Behind.Operator.WebApi;

public sealed class OperatorRunSnapshotProtection(OperatorPayloadProtection protection) : IOperatorRunStorage
{
    internal const string Prefix = "operator-run:v1:";

    public string Protect(OperatorRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        var plaintext = Encoding.UTF8.GetBytes(OperatorRunValueConverter.Serialize(run));
        try
        {
            return Prefix + Convert.ToBase64String(protection.Protect(
                OperatorProtectedPayloadKind.Run, run.Id, run.GraphId, plaintext));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public OperatorRun Unprotect(string snapshot, VersionedKey<Guid> runId, VersionedKey<Guid> graphId)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException("A protected Operator run snapshot is required.");
        }
        byte[] ciphertext;
        try
        {
            ciphertext = Convert.FromBase64String(snapshot[Prefix.Length..]);
        }
        catch (FormatException exception)
        {
            throw new InvalidDataException("The protected Operator run snapshot is malformed.", exception);
        }
        var plaintext = protection.Unprotect(
            OperatorProtectedPayloadKind.Run, runId, graphId, ciphertext);
        try
        {
            var run = OperatorRunValueConverter.Deserialize(Encoding.UTF8.GetString(plaintext));
            if (run.Id != runId || run.GraphId != graphId)
            {
                throw new InvalidDataException("The protected Operator run snapshot identity does not match.");
            }
            return run;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plaintext);
        }
    }

    public OperatorRun Read(string snapshot, VersionedKey<Guid> runId, VersionedKey<Guid> graphId) =>
        Unprotect(snapshot, runId, graphId);
}
