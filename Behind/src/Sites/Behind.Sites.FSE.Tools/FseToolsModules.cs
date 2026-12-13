using Behind.Common.Modules;
using Behind.Core.WebApi;
using Behind.Sport.WebApi;

namespace Behind.Sites.FSE.Tools;

public static class FseToolsModules
{
    public static ModuleCatalog Catalog { get; } = ModuleCatalog.Create(
    [
        CoreModule.Descriptor,
        SportModule.Descriptor
    ]).Match(
        errors => throw new InvalidOperationException($"Invalid modules: {string.Join("; ", errors)}"),
        catalog => catalog);
}
