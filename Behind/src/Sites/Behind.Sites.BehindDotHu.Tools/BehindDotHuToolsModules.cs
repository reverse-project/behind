using Behind.Common.Modules;
using Behind.Contact.WebApi;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.WebApi;
using Behind.Forum.WebApi;
using Behind.MarkdownViewer.WebApi;
using Behind.FanSub.WebApi;

namespace Behind.Sites.BehindDotHu.Tools;

public static class BehindDotHuToolsModules
{
    public static ModuleCatalog Catalog { get; } = ModuleCatalog.Create(
    [
        CoreModule.Descriptor,
        DatabaseMigratorModule.Descriptor,
        ContactModule.Descriptor,
        ForumModule.Descriptor,
        MarkdownViewerModule.Descriptor,
        FanSubModule.Descriptor
    ]).Match(
        errors => throw new InvalidOperationException($"Invalid modules: {string.Join("; ", errors)}"),
        catalog => catalog);
}
