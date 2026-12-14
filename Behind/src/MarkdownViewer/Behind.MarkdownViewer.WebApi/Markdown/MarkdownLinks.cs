using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.MarkdownViewer.WebApi.Markdown;

public sealed record MarkdownLinks(
    Func<MarkdownLinkTarget, string> Document,
    Func<MarkdownLinkTarget, string> Asset,
    Option<string> Locale,
    IReadOnlyList<string> Locales)
{
    public const string FilesRoute = "/markdownviewer/files/";
    public const string DocumentsRoute = "#/docs/";
    public const string SharedPrefix = "~/";

    public static MarkdownLinks Viewer { get; } = ViewerFor(None, []);

    public static MarkdownLinks Static { get; } = StaticFor(None);

    public static MarkdownLinks StaticFor(Option<string> locale) => new(
        target => target.Original.ToHtmlPath() + target.Suffix,
        target => target.Original + target.Suffix,
        locale,
        []);

    public static MarkdownLinks ViewerFor(Option<string> locale, IReadOnlyList<string> locales) => new(
        target => DocumentsRoute + Uri.EscapeDataString(target.Resolved) + LocaleQuery(target.Locale),
        target => FilesRoute
            + string.Join('/', target.Resolved.Split('/').Select(Uri.EscapeDataString))
            + LocaleQuery(target.Locale.Match(() => locale, code => Some(code))),
        locale,
        locales);

    private static string LocaleQuery(Option<string> locale) =>
        locale.Match(() => string.Empty, code => "?locale=" + Uri.EscapeDataString(code));
}
