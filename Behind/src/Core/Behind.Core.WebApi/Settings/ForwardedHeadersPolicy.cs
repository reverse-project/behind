using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Behind.Common;
using Behind.Core.Common.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Primitives;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public sealed class ForwardedHeadersPolicy
{
    private readonly IPNetwork[] _networks;
    private readonly int _forwardLimit;

    private ForwardedHeadersPolicy(IPNetwork[] networks, int forwardLimit)
    {
        _networks = networks;
        _forwardLimit = forwardLimit;
    }

    private static readonly ForwardedHeadersPolicy Disabled = new([], 0);

    public static ForwardedHeadersPolicy Read(IConfiguration configuration)
    {
        try
        {
            var settings = configuration.GetSection(ForwardedHeadersConfiguration.SectionName)
                .Get<ForwardedHeadersConfiguration>();
            return settings.ToOption().Bind(TryCreate).GetOrElse(Disabled);
        }
        catch (InvalidOperationException)
        {
            return Disabled;
        }
    }

    public static Option<ForwardedHeadersPolicy> TryCreate(ForwardedHeadersConfiguration configuration)
    {
        if (configuration.ForwardLimit < 1 || configuration.KnownForwarders is null ||
            (configuration.Enabled && configuration.KnownForwarders.Length == 0))
        {
            return None;
        }

        var networks = new List<IPNetwork>();
        foreach (var entry in configuration.KnownForwarders)
        {
            if (!TryNetwork(entry.ToOption()).Match(
                    () => false,
                    network =>
                    {
                        networks.Add(network);
                        return true;
                    }))
            {
                return None;
            }
        }

        return Some(new ForwardedHeadersPolicy(
            configuration.Enabled ? networks.ToArray() : [],
            configuration.ForwardLimit));
    }

    private static Option<IPNetwork> TryNetwork(Option<string> entry) =>
        entry.Match<Option<IPNetwork>>(
            () => None,
            value =>
            {
                var parts = value.Trim().Split('/');
                if (parts.Length is 0 or > 2)
                {
                    return None;
                }

                return TryAddress(parts[0]).Match<Option<IPNetwork>>(
                    () => None,
                    address =>
                    {
                        var width = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
                        var prefix = width;
                        if (parts.Length == 2 && (!int.TryParse(parts[1], NumberStyles.None,
                                CultureInfo.InvariantCulture, out prefix) || prefix > width))
                        {
                            return None;
                        }

                        if (address.IsIPv4MappedToIPv6)
                        {
                            address = address.MapToIPv4();
                            prefix -= 96;
                            width = 32;
                        }

                        if (prefix < (width == 32 ? 24 : 64)
                            || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any))
                        {
                            return None;
                        }

                        var bytes = address.GetAddressBytes();
                        for (var bit = prefix; bit < width; bit++)
                        {
                            if ((bytes[bit / 8] & (128 >> (bit % 8))) != 0)
                            {
                                return None;
                            }
                        }

                        return Some(new IPNetwork(address, prefix));
                    });
            });

    private static Option<IPAddress> TryAddress(ReadOnlySpan<char> value)
    {
        if (value.ContainsAny('%', '[', ']') || !IPAddress.TryParse(value, out var address) || address is null)
        {
            return None;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return value.SequenceEqual(address.ToString()) ? Some(address) : None;
        }

        if (value.Contains('.'))
        {
            var suffix = value[(value.LastIndexOf(':') + 1)..];
            return IPAddress.TryParse(suffix, out var v4) && v4 is not null && suffix.SequenceEqual(v4.ToString())
                ? Some(address)
                : None;
        }

        return Some(address);
    }

    internal Option<IPAddress> Resolve(Option<IPAddress> peer, StringValues forwardedFor)
    {
        var current = peer.Map(Normalize);
        Option<IPAddress> resolved = None;
        var remaining = _forwardLimit;
        for (var line = forwardedFor.Count - 1; line >= 0; line--)
        {
            var values = forwardedFor[line].AsSpan();
            while (remaining > 0 && current.Match(
                       () => false,
                       address => _networks.Any(network => network.Contains(address))))
            {
                var comma = values.LastIndexOf(',');
                var candidate = TryAddress(values[(comma + 1)..].Trim());
                if (!candidate.Match(() => false, _ => true))
                {
                    return resolved;
                }
                current = candidate.Map(Normalize);
                resolved = current;
                remaining--;
                if (comma < 0)
                {
                    break;
                }
                values = values[..comma];
            }
        }
        return resolved;
    }

    private static IPAddress Normalize(IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    internal Option<string> ResolveScheme(Option<IPAddress> peer, StringValues forwardedProto) =>
        peer.Match<Option<string>>(
            () => None,
            address =>
            {
                var current = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
                if (!_networks.Any(network => network.Contains(current)) || forwardedProto.Count == 0)
                {
                    return None;
                }

                var value = forwardedProto[^1].AsSpan();
                var comma = value.LastIndexOf(',');
                value = value[(comma + 1)..].Trim();
                if (value.Equals("https", StringComparison.OrdinalIgnoreCase))
                {
                    return "https";
                }
                if (value.Equals("http", StringComparison.OrdinalIgnoreCase))
                {
                    return "http";
                }
                return None;
            });
}
