using Behind.Common;

namespace Behind.MarkdownViewer.Domain;

public sealed record MarkdownNavigation(
    Option<string> Home,
    IReadOnlyList<MarkdownEntry> Entries,
    IReadOnlyList<MarkdownSection> Sections);
