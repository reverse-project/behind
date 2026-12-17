using Behind.Common;

namespace Behind.MarkdownViewer.WebApi.Markdown;

public sealed record MarkdownLinkTarget(string Original, string Resolved, string Suffix, Option<string> Locale = default)
{
    public bool IsDocument => Resolved.EndsWith(MarkdownFileExtensions.Markdown, StringComparison.OrdinalIgnoreCase);
}
