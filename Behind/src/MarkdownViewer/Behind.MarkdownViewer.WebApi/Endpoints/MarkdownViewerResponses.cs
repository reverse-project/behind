using Behind.Common;
using Behind.MarkdownViewer.Domain;

namespace Behind.MarkdownViewer.WebApi.Endpoints;

public sealed record MarkdownPageResponse(string Path, string Title, string Html, string? Locale)
{
    public static MarkdownPageResponse From(MarkdownPage page) =>
        new(page.Path, page.Title, page.Html, page.Locale.Match<string?>(() => null, locale => locale));
}

public sealed record MarkdownSectionResponse(
    string Title, string? Path, IReadOnlyList<MarkdownEntry> Entries)
{
    public static MarkdownSectionResponse From(MarkdownSection section) =>
        new(section.Title, section.Path.Match<string?>(() => null, path => path), section.Entries);
}

public sealed record MarkdownDocumentsResponse(
    bool Configured,
    string Title,
    string DefaultDocument,
    IReadOnlyList<string> Locales,
    string? Locale,
    string? Home,
    IReadOnlyList<MarkdownEntry> Entries,
    IReadOnlyList<MarkdownSectionResponse> Sections,
    IReadOnlyList<string> Errors);

public sealed record MarkdownProblemsResponse(IReadOnlyList<string> Errors);
