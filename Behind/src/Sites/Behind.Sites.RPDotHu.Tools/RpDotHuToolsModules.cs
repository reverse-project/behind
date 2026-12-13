using Behind.Common.Modules;
using Behind.Contact.WebApi;
using Behind.Core.WebApi;

namespace Behind.Sites.RPDotHu.Tools;

public static class RpDotHuToolsModules
{
    public static ModuleCatalog Catalog { get; } = ModuleCatalog.Create(
    [
        CoreModule.Descriptor,
        ContactModule.Descriptor
    ]).Match(
        errors => throw new InvalidOperationException($"Invalid modules: {string.Join("; ", errors)}"),
        catalog => catalog);
}
