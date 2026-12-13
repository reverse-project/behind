using Behind.Common;

namespace Behind.Core.Domain;

public static class CarouselExtensions
{
    private static readonly string[] AllowedSchemes = [Uri.UriSchemeHttp, Uri.UriSchemeHttps, Uri.UriSchemeMailto];

    private static bool IsLocalCarouselLink(string value) =>
        value.StartsWith("#/", StringComparison.Ordinal)
        || (value.StartsWith('/') && !value.StartsWith("//", StringComparison.Ordinal) && !value.Contains('\\'));

    private static bool IsAllowedAbsoluteCarouselLink(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && AllowedSchemes.Contains(uri.Scheme);

    extension(Option<string> link)
    {
        public bool IsSafeCarouselLink =>
            link.Match(
                () => true,
                value => string.IsNullOrEmpty(value)
                         || (value.Length <= CarouselSlide.MaxLinkUrlLength
                             && value.Trim() == value
                             && (IsLocalCarouselLink(value) || IsAllowedAbsoluteCarouselLink(value))));

    }
}
