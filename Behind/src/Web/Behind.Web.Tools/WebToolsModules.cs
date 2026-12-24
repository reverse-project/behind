using Behind.Common.Modules;
using Behind.Contact.WebApi;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.WebApi;
using Behind.Forum.WebApi;
using Behind.MarkdownViewer.WebApi;
using Behind.Quotes.WebApi;
using Behind.Sport.WebApi;
using Behind.FanSub.WebApi;

namespace Behind.Web.Tools;

public static class WebToolsModules
{
    public static ModuleCatalog Catalog { get; } = ModuleCatalog.Create(
    [
        CoreModule.Descriptor,
        DatabaseMigratorModule.Descriptor,
        ContactModule.Descriptor,
        ForumModule.Descriptor,
        MarkdownViewerModule.Descriptor,
        QuotesModule.Descriptor,
        SportModule.Descriptor,
        FanSubModule.Descriptor
    ]).Match(
        errors => throw new InvalidOperationException($"Invalid modules: {string.Join("; ", errors)}"),
        catalog => catalog);
}
