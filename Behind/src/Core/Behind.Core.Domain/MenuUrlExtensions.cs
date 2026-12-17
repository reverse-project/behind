using Behind.Common;
using System.Text.RegularExpressions;

namespace Behind.Core.Domain;

public static partial class MenuUrlExtensions
{
    private static readonly IReadOnlySet<string> SafeSchemes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "http", "https", "mailto", "tel" };

    [GeneratedRegex(@"^([A-Za-z][A-Za-z0-9+.\-]*):")]
    private static partial Regex SchemePattern();

    extension(Option<string> url)
    {
        public bool IsSafeMenuUrl =>
            url.Match(
                () => false,
                value => value.Length > 0
                         && value.Length <= MenuItem.MaxUrlLength
                         && !value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character))
                         && SchemePattern().Match(value) is var scheme
                         && (!scheme.Success || SafeSchemes.Contains(scheme.Groups[1].Value)));
    }
}
