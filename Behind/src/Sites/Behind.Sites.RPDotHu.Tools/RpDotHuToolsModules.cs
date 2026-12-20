using Behind.Common.Modules;
using Behind.Contact.WebApi;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.WebApi;

namespace Behind.Sites.RPDotHu.Tools;

public static class RpDotHuToolsModules
{
    public static ModuleCatalog Catalog { get; } = ModuleCatalog.Create(
    [
        CoreModule.Descriptor,
        DatabaseMigratorModule.Descriptor,
        ContactModule.Descriptor
    ]).Match(
        errors => throw new InvalidOperationException($"Invalid modules: {string.Join("; ", errors)}"),
        catalog => catalog);
}
