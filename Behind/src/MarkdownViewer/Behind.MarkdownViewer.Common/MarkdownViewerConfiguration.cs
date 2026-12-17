using Behind.Common;

namespace Behind.MarkdownViewer.Common;

public sealed record MarkdownViewerConfiguration
{
    public const string SectionName = "MarkdownViewer";
    public const string DefaultTitle = "Documentation";
    public const string DefaultDocumentName = "README.md";
    public const string SiteDefaultLocalePath = "Frontend:Site:DefaultLocale";

    public Option<string> SourceDirectory { get; init; }

    public Option<string> OutputDirectory { get; init; }

    public Option<string> Title { get; init; }

    public Option<string> DefaultDocument { get; init; }
}
