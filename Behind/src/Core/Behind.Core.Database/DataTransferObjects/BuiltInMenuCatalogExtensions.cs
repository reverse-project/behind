using Behind.Common.Modules;
using Behind.Core.Domain;

namespace Behind.Core.Database.DataTransferObjects;

public static class BuiltInMenuCatalogExtensions
{
    extension(ModuleMenuItem item)
    {
        public BuiltInMenuItem ToBuiltIn() =>
            new(
                item.Id,
                item.Title,
                item.Url,
                item.Kind == ModuleMenuKind.User ? MenuItemKind.User : MenuItemKind.Link,
                item.Position,
                item.Audience.RoleIds);
    }

    extension(ModuleAudience audience)
    {
        private IReadOnlyList<Guid> RoleIds =>
            audience switch
            {
                ModuleAudience.Administration => [BuiltInAccessPersistence.Administrators.Id, BuiltInAccessPersistence.Developers.Id],
                ModuleAudience.Developer => [BuiltInAccessPersistence.Developers.Id],
                _ => []
            };
    }
}
