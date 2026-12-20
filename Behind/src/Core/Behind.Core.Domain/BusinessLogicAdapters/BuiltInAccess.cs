using Behind.Core.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain.BusinessLogicAdapters;

public static partial class BuiltInAccess
{
    public static readonly IReadOnlyList<BuiltInGrant> AreaGrants =
    [
        ..GrantArea.All.SelectMany(area =>
            GrantAction.All
                .Select((action, actionIndex) => (action, actionIndex))
                .Where(entry => GrantArea.ActionsOf(area).Contains(entry.action))
                .Select(entry => NewGrant(area, entry.action)))
    ];

    public static readonly BuiltInGrant RawDatabaseManage =
        NewGrant(GrantArea.RawDatabase, GrantAction.Manage);

    public static readonly IReadOnlyList<BuiltInGrant> Grants = [..AreaGrants, RawDatabaseManage];

    public static readonly IReadOnlyList<BuiltInRestriction> Restrictions = [..Grants.Select(RestrictionOf)];

    public static readonly BuiltInRole Administrators = NewRole(
        DomainConstants.AdministratorsRole,
        AreaGrants.Where(grant => !grant.IsDeveloperOnly).ToList(),
        false);

    public static readonly BuiltInRole Users = NewRole(
        DomainConstants.UsersRole,
        AreaGrants.Where(grant => (grant.Action == GrantAction.Read
            || grant.Area == GrantArea.Chat && grant.Action == GrantAction.Write
            || grant.Area == GrantArea.PrivateMessage
            || grant.Area == GrantArea.Report && grant.Action == GrantAction.Write)
            && !grant.IsDeveloperOnly && !grant.IsAdministrationOnly).ToList(),
        false);

    public static readonly BuiltInRole Developers = NewRole(
        DomainConstants.DevelopersRole,
        [..AreaGrants.Where(grant => grant.IsDeveloperOnly && grant.Action is GrantAction.Read or GrantAction.Manage), RawDatabaseManage],
        true);

    public static readonly IReadOnlyList<BuiltInRole> Roles = [Administrators, Users, Developers];

    public static readonly IReadOnlyList<string> DeveloperGrantNames =
    [
        ..Grants.Where(grant => grant.IsDeveloperOnly || grant == RawDatabaseManage).Select(grant => grant.Grant.Name)
    ];

    public static BuiltInRestriction RestrictionOf(BuiltInGrant grant) => new(new Restriction(grant.Grant.Name));

    public static bool IsDeveloperGrant(string name) => DeveloperGrantNames.Contains(name);

    public static IReadOnlyList<string> GrantNames { get; } = [..Grants.Select(grant => grant.Grant.Name)];

    public static bool IsKnownGrant(string name) => GrantNames.Contains(name);

    private static BuiltInGrant NewGrant(string area, string action) =>
        new(new Grant(GrantName.Of(area, action)), area, action);

    private static BuiltInRole NewRole(string name, IReadOnlyList<BuiltInGrant> grants, bool isDeveloper) =>
        new(
            new UserRole(name, Some<IEnumerable<Grant>>(grants.Select(grant => grant.Grant).ToList()))
            {
                IsDeveloper = isDeveloper
            })
        {
            Grants = grants
        };
}
