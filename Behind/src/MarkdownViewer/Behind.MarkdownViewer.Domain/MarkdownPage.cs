using Behind.Common;

namespace Behind.MarkdownViewer.Domain;

public sealed record MarkdownPage(string Path, string Title, string Html, Option<string> Locale = default);
