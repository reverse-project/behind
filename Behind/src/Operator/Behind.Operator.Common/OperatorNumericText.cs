using System.Globalization;

namespace Behind.Operator.Common;

internal static class OperatorNumericText
{
    public static bool RepresentsExactly(string raw, decimal number) =>
        Normalize(raw, out var input) &&
        Normalize(number.ToString("G29", CultureInfo.InvariantCulture), out var converted) &&
        input == converted;

    private static bool Normalize(string value, out (bool Negative, string Digits, long Exponent) normalized)
    {
        normalized = default;
        var negative = value.StartsWith('-');
        var unsigned = negative ? value[1..] : value.StartsWith('+') ? value[1..] : value;
        var exponentIndex = unsigned.IndexOfAny(['e', 'E']);
        var mantissa = exponentIndex < 0 ? unsigned : unsigned[..exponentIndex];
        long exponent = 0;
        if (exponentIndex >= 0 && !long.TryParse(unsigned[(exponentIndex + 1)..], NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out exponent))
        {
            return false;
        }

        var point = mantissa.IndexOf('.');
        var fractionLength = point < 0 ? 0 : mantissa.Length - point - 1;
        var digits = mantissa.Replace(".", "", StringComparison.Ordinal).TrimStart('0');
        if (digits.Length == 0)
        {
            normalized = (false, "0", 0);
            return true;
        }

        var trimmed = digits.TrimEnd('0');
        try
        {
            normalized = (negative, trimmed, checked(exponent - fractionLength + digits.Length - trimmed.Length));
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }
}
