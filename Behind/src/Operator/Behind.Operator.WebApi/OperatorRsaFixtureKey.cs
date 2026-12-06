using System.Security.Cryptography;
using System.Text;

namespace Behind.Operator.WebApi;

internal sealed class OperatorRsaFixtureKey(RSA key) : IDisposable
{
    public static OperatorRsaFixtureKey Generate() => new(RSA.Create(2048));

    public static OperatorRsaFixtureKey Import(string input, string? passphrase)
    {
        if (Encoding.UTF8.GetByteCount(input) > 65536) { throw new ArgumentException("Key is too large."); }
        var key = RSA.Create();
        try
        {
            if (input.Contains("-----BEGIN", StringComparison.Ordinal))
            {
                if (string.IsNullOrEmpty(passphrase)) { key.ImportFromPem(input); }
                else { key.ImportFromEncryptedPem(input, passphrase); }
            }
            else
            {
                var bytes = Convert.FromBase64String(input);
                try
                {
                    if (string.IsNullOrEmpty(passphrase)) { key.ImportPkcs8PrivateKey(bytes, out var read); if (read != bytes.Length) { throw new CryptographicException(); } }
                    else { key.ImportEncryptedPkcs8PrivateKey(passphrase, bytes, out var read); if (read != bytes.Length) { throw new CryptographicException(); } }
                }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            if (key.KeySize is < 2048 or > 8192) { throw new CryptographicException("Invalid RSA key size."); }
            var privateKey = key.ExportPkcs8PrivateKey();
            CryptographicOperations.ZeroMemory(privateKey);
            return new OperatorRsaFixtureKey(key);
        }
        catch
        {
            key.Dispose();
            throw;
        }
    }

    public string PublicKey() => key.ExportSubjectPublicKeyInfoPem();
    public string PrivateKey() => key.ExportPkcs8PrivateKeyPem();
    public void Dispose() => key.Dispose();
}
