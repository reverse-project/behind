using Behind.Common.Database;
using Behind.Core.Database;
using Behind.Core.Domain;

namespace Behind.Core.WebApi.Endpoints;

public static class RoleManagementResponseExtensions
{
    extension(IRoleQueries.RoleResult result)
    {
        public RoleItem ToItem(UserManagementActor actor, DeletionState state = DeletionState.Active) =>
            new(
                result.Id,
                result.Role.Name,
                BuiltInAccessPersistence.IsBuiltIn(result.Id),
                result.Role.GrantNames,
                result.Role.RestrictionNames,
                actor.CanEditRole(result.Role) && state == DeletionState.Active,
                actor.CanDeleteRole(result.Id, result.Role) && state == DeletionState.Active,
                state == DeletionState.Deleted,
                result.Role.IsDeveloperRole,
                actor.CanSetDeveloperFlag(result.Id) && state == DeletionState.Active,
                state == DeletionState.Active
                && BuiltInAccessPersistence.FindRole(actor.Catalog, result.Id).Match(
                    () => false,
                    builtIn => actor.CanResetRole(result.Role, builtIn.DefaultSelection(result.Role))));

        public AccessRoleItem ToAccessItem() =>
            new(
                result.Id,
                result.Role.Name,
                result.Role.GrantNames,
                result.Role.RestrictionNames,
                result.Id == BuiltInAccessPersistence.Users.Id);
    }

    extension(UserAccess access)
    {
        public UserAccessResponse ToResponse(
            Guid userId,
            bool canEdit,
            IReadOnlyList<IRoleQueries.RoleResult> allRoles,
            AccessCatalog catalog,
            long version = 0)
        {
            var assigned = access.Roles.Select(role => role.Name).ToHashSet(StringComparer.Ordinal);

            return new UserAccessResponse(
                userId,
                canEdit,
                allRoles.Where(role => assigned.Contains(role.Role.Name)).Select(role => role.ToAccessItem()).ToList(),
                allRoles.Select(role => role.ToAccessItem()).ToList(),
                access.Grants.Names,
                access.Restrictions.Names,
                access.CalculatedGrants.Names,
                catalog.GrantNames,
                version);
        }
    }
}
