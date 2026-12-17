using Behind.Common;

namespace Behind.MarkdownViewer.Domain;

public sealed record MarkdownSection(string Title, Option<string> Path, IReadOnlyList<MarkdownEntry> Entries);
