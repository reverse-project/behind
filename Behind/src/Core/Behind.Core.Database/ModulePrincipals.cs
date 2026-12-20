using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public sealed class ModulePrincipals(AbstractCoreContext context) : IModulePrincipals
{
    public async Task<IReadOnlyList<IModulePrincipals.Principal>> FindAsync(
        Option<string> search, int limit, CancellationToken cancellationToken)
    {
        var term = search.Match(() => string.Empty, value => value.Trim().ToLowerInvariant());
        var users = ActiveUsers()
            .Where(user => term.Length == 0 || user.DisplayName.ToLower().Contains(term))
            .Select(user => new { Id = EF.Property<Guid>(user, "Id"), Kind = "user", Name = user.DisplayName });
        var serviceUsers = ActiveServiceUsers()
            .Where(user => term.Length == 0 || user.Name.ToLower().Contains(term))
            .Select(user => new { Id = EF.Property<Guid>(user, "Id"), Kind = "user", Name = user.Name });
        var roles = ActiveRoles()
            .Where(role => term.Length == 0 || role.Name.ToLower().Contains(term))
            .Select(role => new { Id = EF.Property<Guid>(role, "Id"), Kind = "role", Name = role.Name });
        var principals = await users.Concat(serviceUsers).Concat(roles).OrderBy(item => item.Name).ThenBy(item => item.Kind)
            .ThenBy(item => item.Id).Take(limit).AsNoTracking().ToListAsync(cancellationToken);
        return principals.Select(item => new IModulePrincipals.Principal(item.Id, item.Kind,
            item.Kind == "user" ? item.Id.ToUserLabel(item.Name) : item.Name)).ToList();
    }

    public async Task<bool> ExistsAsync(string kind, Guid id, CancellationToken cancellationToken) =>
        kind switch
        {
            "user" => await ActiveUsers().AnyAsync(user => EF.Property<Guid>(user, "Id") == id, cancellationToken)
                || await ActiveServiceUsers().AnyAsync(user => EF.Property<Guid>(user, "Id") == id, cancellationToken),
            "role" => await ActiveRoles().AnyAsync(role => EF.Property<Guid>(role, "Id") == id, cancellationToken),
            _ => false
        };

    public Task<bool> IsMemberAsync(Guid userId, Guid roleId, CancellationToken cancellationToken) =>
        context.Set<Dictionary<string, object>>("UserRoles").AnyAsync(row =>
            EF.Property<Guid>(row, "UserId") == userId && EF.Property<Guid>(row, "RoleId") == roleId
            && (ActiveUsers().Any(user => EF.Property<Guid>(user, "Id") == userId)
                || ActiveServiceUsers().Any(user => EF.Property<Guid>(user, "Id") == userId))
            && ActiveRoles().Any(role => EF.Property<Guid>(role, "Id") == roleId), cancellationToken);

    private IQueryable<HumanUser> ActiveUsers() =>
        context.Users.InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Active)
            .Where(user => EF.Property<Guid>(user, "Id") != BuiltInEntityIds.SystemUserId
                && EF.Property<Guid>(user, "Id") != BuiltInEntityIds.GuestUserId);

    private IQueryable<ServiceUser> ActiveServiceUsers() =>
        context.ServiceUsers.InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Active)
            .Where(user => user.Enabled);

    private IQueryable<UserRole> ActiveRoles() =>
        context.Roles.InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Active);
}
