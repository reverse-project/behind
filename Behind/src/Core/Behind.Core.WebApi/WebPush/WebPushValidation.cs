using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Behind.Core.Common.Configuration;

namespace Behind.Core.WebApi.WebPush;

public static class WebPushValidation
{
    public static bool Endpoint(string value, WebPushConfiguration settings, out Uri endpoint)
    {
        endpoint = null!;
        if (string.IsNullOrWhiteSpace(value) || value.Length > Math.Min(4096, settings.EndpointMaxLength)
            || !Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort
            || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0
            || IPAddress.TryParse(uri.Host, out _))
        {
            return false;
        }

        var host = uri.IdnHost.TrimEnd('.');
        if (!settings.AllowedHosts.Any(pattern =>
                pattern.StartsWith("*.", StringComparison.Ordinal)
                    ? host.EndsWith(pattern[1..], StringComparison.OrdinalIgnoreCase)
                      && host.Length > pattern.Length - 1
                    : host.Equals(pattern, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }
        endpoint = new UriBuilder(uri) { Host = host }.Uri;
        return true;
    }

    public static bool Keys(string p256dh, string auth)
    {
        try
        {
            if (p256dh?.Length != 87 || auth?.Length != 22)
            {
                return false;
            }
            var point = Decode(p256dh);
            var secret = Decode(auth);
            if (point.Length != 65 || point[0] != 4 || secret.Length != 16)
            {
                return false;
            }

            using var key = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = point[1..33], Y = point[33..65] }
            });
            return true;
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    public static bool VapidKeys(string publicKey, string privateKey)
    {
        try
        {
            if (publicKey?.Length != 87 || privateKey?.Length != 43)
            {
                return false;
            }
            var point = Decode(publicKey);
            var scalar = Decode(privateKey);
            if (point.Length != 65 || point[0] != 4 || scalar.Length != 32)
            {
                return false;
            }
            var parameters = new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = point[1..33], Y = point[33..65] }
            };
            using var verifier = ECDsa.Create(parameters);
            parameters.D = scalar;
            using var signer = ECDsa.Create(parameters);
            var payload = new byte[] { 1 };
            return verifier.VerifyData(payload, signer.SignData(payload, HashAlgorithmName.SHA256), HashAlgorithmName.SHA256);
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    public static byte[] Decode(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Any(character =>
                !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_')))
        {
            throw new FormatException("Invalid base64url.");
        }
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized += new string('=', (4 - normalized.Length % 4) % 4);
        var bytes = Convert.FromBase64String(normalized);
        if (Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') != value)
        {
            throw new FormatException("Non-canonical base64url.");
        }
        return bytes;
    }

    public static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return PublicAddress(address.MapToIPv4());
        }
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return bytes[0] is not (0 or 10 or 127)
                   && !(bytes[0] == 168 && bytes[1] == 63 && bytes[2] == 129 && bytes[3] == 16)
                   && !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                   && !(bytes[0] == 169 && bytes[1] == 254)
                   && !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                   && !(bytes[0] == 192 && bytes[1] is 0 or 168)
                   && !(bytes[0] == 198 && bytes[1] is 18 or 19)
                   && !(bytes[0] == 198 && bytes[1] == 51 && bytes[2] == 100)
                   && !(bytes[0] == 203 && bytes[1] == 0 && bytes[2] == 113)
                   && bytes[0] < 224;
        }
        return address.AddressFamily == AddressFamily.InterNetworkV6
               && !IPAddress.IPv6Loopback.Equals(address)
               && !IPAddress.IPv6Any.Equals(address)
               && !address.IsIPv6LinkLocal && !address.IsIPv6SiteLocal && !address.IsIPv6Multicast
               && (bytes[0] & 0xe0) == 0x20
               && !(bytes[0] == 0x20 && bytes[1] == 0x02)
               && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] < 0x20)
               && !(bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0d && bytes[3] == 0xb8)
               && !(bytes[0] == 0x3f && bytes[1] == 0xff && (bytes[2] & 0xf0) == 0);
    }
}
