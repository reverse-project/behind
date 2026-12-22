namespace Behind.FanSub.Common;

public static class FanSubDeliveryAddress
{
    public static bool IsWebAddress(string? value)
    {
        var uri = Parse(value);
        return uri is not null
               && (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                || uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
               && !string.IsNullOrWhiteSpace(uri.Host)
               && string.IsNullOrEmpty(uri.UserInfo);
    }

    public static bool IsMagnetAddress(string? value)
    {
        var uri = Parse(value);
        if (uri is null || value is null
            || !uri.Scheme.Equals("magnet", StringComparison.OrdinalIgnoreCase)
            || !value.StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var query = value.AsSpan("magnet:?".Length);
        var fragment = query.IndexOf('#');
        if (fragment >= 0)
        {
            query = query[..fragment];
        }

        foreach (var range in query.Split('&'))
        {
            var parameter = query[range];
            var equals = parameter.IndexOf('=');
            if (equals > 0 && equals < parameter.Length - 1)
            {
                return true;
            }
        }
        return false;
    }

    private static Uri? Parse(string? value)
    {
        return !string.IsNullOrWhiteSpace(value)
               && !value.Any(char.IsWhiteSpace)
               && !value.Any(char.IsControl)
               && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            ? uri
            : null;
    }
}
