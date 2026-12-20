using Behind.Common;
using Behind.Common.Modules;
using Behind.Core.Domain;
using Behind.Core.Domain.BusinessLogicAdapters;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record BuiltInGrantDto(Guid Id, BuiltInGrant Grant);

public sealed record BuiltInRestrictionDto(Guid Id, Restriction Restriction);

public sealed record BuiltInRoleDto(
    Guid Id,
    BuiltInRole Role,
    IReadOnlyList<BuiltInGrantDto> Grants);

public static class BuiltInAccessPersistence
{
    private const string ModuleGrantPrefix = "61000000";

    public static BuiltInAccessCatalog Core { get; } = From(AccessCatalog.Core);
    public static IReadOnlyList<BuiltInGrantDto> Grants => Core.Grants;
    public static IReadOnlyList<BuiltInRestrictionDto> Restrictions => Core.Restrictions;
    public static IReadOnlyList<BuiltInRoleDto> Roles => Core.Roles;

    public static BuiltInRoleDto Administrators =>
        Core.Roles.Single(role => role.Role.Role.Name == DomainConstants.AdministratorsRole);

    public static BuiltInRoleDto Users =>
        Core.Roles.Single(role => role.Role.Role.Name == DomainConstants.UsersRole);

    public static BuiltInRoleDto Developers =>
        Core.Roles.Single(role => role.Role.Role.Name == DomainConstants.DevelopersRole);

    public static BuiltInGrantDto RawDatabaseManage =>
        Core.Grants.Single(grant => grant.Grant.Grant.Name == GrantName.Of(GrantArea.RawDatabase, GrantAction.Manage));

    public static bool IsBuiltIn(Guid roleId) => Core.Roles.Any(role => role.Id == roleId);

    public static Option<BuiltInRoleDto> FindRole(Guid roleId) =>
        Core.Roles.Find(role => role.Id == roleId);

    public static Option<BuiltInRole> FindRole(AccessCatalog catalog, Guid roleId) =>
        FindRole(roleId).Bind(persisted => catalog.FindRole(persisted.Role.Role.Name));

    public static BuiltInAccessCatalog From(AccessCatalog catalog)
    {
        var grants = catalog.Grants
            .Select(grant => new BuiltInGrantDto(GrantId(grant), grant))
            .ToList();
        var grantsByName = grants.ToDictionary(grant => grant.Grant.Grant.Name, StringComparer.Ordinal);
        var roles = catalog.Roles
            .Select(role => new BuiltInRoleDto(
                RoleId(role.Role.Name),
                role,
                role.Grants.Select(grant => grantsByName[grant.Grant.Name]).ToList()))
            .ToList();
        var restrictions = catalog.Restrictions
            .Select(restriction =>
            {
                var name = restriction.Restriction.Name;
                var grant = grantsByName[name];
                return new BuiltInRestrictionDto(RestrictionId(grant.Id), restriction.Restriction);
            })
            .ToList();

        return new BuiltInAccessCatalog(grants, restrictions, roles, catalog.DeveloperGrantNames);
    }

    public static Guid RoleId(string roleName) =>
        roleName switch
        {
            DomainConstants.AdministratorsRole => Guid.Parse("30000000-0000-0000-0000-000000000000"),
            DomainConstants.UsersRole => Guid.Parse("40000000-0000-0000-0000-000000000000"),
            DomainConstants.DevelopersRole => Guid.Parse("50000000-0000-0000-0000-000000000000"),
            _ => throw new ArgumentOutOfRangeException(nameof(roleName))
        };

    public static Guid GrantId(BuiltInGrant grant)
    {
        if (grant.Area == GrantArea.RawDatabase)
        {
            return Guid.Parse("60000000-0000-0000-0000-000000000100");
        }

        var areaIndex = Array.IndexOf(GrantArea.All.ToArray(), grant.Area);
        if (areaIndex >= 0)
        {
            var actionIndex = Array.IndexOf(GrantAction.All.ToArray(), grant.Action);
            if (actionIndex >= 0)
            {
                return Guid.Parse($"60000000-0000-0000-0000-{areaIndex * 10 + actionIndex + 1:D12}");
            }
        }

        return Guid.FromName(ModuleGrantPrefix, grant.Grant.Name);
    }

    private static Guid RestrictionId(Guid grantId) =>
        Guid.Parse($"70000000-{grantId.ToString()[9..]}");
}

public sealed record BuiltInAccessCatalog(
    IReadOnlyList<BuiltInGrantDto> Grants,
    IReadOnlyList<BuiltInRestrictionDto> Restrictions,
    IReadOnlyList<BuiltInRoleDto> Roles,
    IReadOnlyList<string> DeveloperGrantNames);
