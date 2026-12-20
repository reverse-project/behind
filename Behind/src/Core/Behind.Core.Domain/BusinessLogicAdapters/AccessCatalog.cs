using Behind.Common;
using Behind.Common.Modules;
using Behind.Core.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain.BusinessLogicAdapters;

public sealed record BuiltInGrant(Grant Grant, string Area, string Action);

public sealed record BuiltInRestriction(Restriction Restriction);

public sealed record BuiltInRole(UserRole Role)
{
    public IReadOnlyList<BuiltInGrant> Grants { get; init; } = [];
}

public sealed record AccessCatalog(
    IReadOnlyList<BuiltInGrant> Grants,
    IReadOnlyList<BuiltInRole> Roles,
    IReadOnlyList<string> DeveloperGrantNames)
{
    public static AccessCatalog Core { get; } = new(
        BuiltInAccess.Grants,
        BuiltInAccess.Roles,
        BuiltInAccess.DeveloperGrantNames);

    public static Validation<AccessCatalog> From(ModuleCatalog modules)
    {
        var problems = modules.Conflicts.Concat(modules.UnknownAdministrationGrants).ToList();

        return problems.Count == 0
            ? Valid(Extend(modules))
            : Invalid<AccessCatalog>(problems.Select(problem => Error(problem)));
    }

    public IReadOnlyList<BuiltInRestriction> Restrictions => [..Grants.Select(BuiltInAccess.RestrictionOf)];

    public IReadOnlyList<string> GrantNames => [..Grants.Select(grant => grant.Grant.Name)];

    public bool IsKnownGrant(string name) => Grants.Any(grant => grant.Grant.Name == name);

    public bool IsDeveloperGrant(string name) => DeveloperGrantNames.Contains(name);

    public bool GrantsDeveloperAccess(Role role) => role.GrantNames.Any(IsDeveloperGrant);

    public bool GrantsDeveloperAccess(AccessSelection selection) => selection.Grants.Any(IsDeveloperGrant);

    public bool IsValid(AccessSelection selection) =>
        selection.Grants.Concat(selection.Restrictions).All(IsKnownGrant)
        && !selection.Grants.Intersect(selection.Restrictions, StringComparer.Ordinal).Any();

    public bool IsBuiltIn(string roleName) =>
        Roles.Any(role => string.Equals(role.Role.Name, roleName, StringComparison.Ordinal));

    public Option<BuiltInRole> FindRole(string roleName) =>
        Roles.Find(role => string.Equals(role.Role.Name, roleName, StringComparison.Ordinal));

    private static AccessCatalog Extend(ModuleCatalog modules)
    {
        var granted = modules.GrantAreas
            .SelectMany(area => area.Actions.Select(action => new ModuleGrant(area.Audience, ToGrant(area.Area, action))))
            .ToList();

        return new AccessCatalog(
            [..BuiltInAccess.Grants, ..granted.Select(grant => grant.Grant)],
            [..BuiltInAccess.Roles.Select(role => role.Including(granted.Where(grant => grant.IsFor(role)).Select(grant => grant.Grant).ToList()))],
            [..BuiltInAccess.DeveloperGrantNames, ..granted.Where(grant => grant.Audience == ModuleAudience.Developer).Select(grant => grant.Grant.Grant.Name)]);
    }

    private static BuiltInGrant ToGrant(string area, string action) =>
        new(new Grant(GrantName.Of(area, action)), area, action);

    private sealed record ModuleGrant(ModuleAudience Audience, BuiltInGrant Grant)
    {
        public bool IsFor(BuiltInRole role) =>
            role.Role.Name == DomainConstants.AdministratorsRole && Audience != ModuleAudience.Developer
            || role.Role.Name == DomainConstants.UsersRole && Audience == ModuleAudience.Everyone && Grant.Action == GrantAction.Read
            || role.Role.Name == DomainConstants.DevelopersRole && Audience == ModuleAudience.Developer
                                                        && Grant.Action is GrantAction.Read or GrantAction.Manage;
    }
}
