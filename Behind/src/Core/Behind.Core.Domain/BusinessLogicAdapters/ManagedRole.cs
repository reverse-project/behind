using Behind.Common;
using Behind.Core.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain.BusinessLogicAdapters;

public sealed record ManagedRole(string Key, BuiltInRole Role, string RequiredGrant)
{
    public static readonly ManagedRole Administrator = new(
        "administrator",
        BuiltInAccess.Administrators,
        GrantName.Of(GrantArea.User, GrantAction.Manage));

    public static readonly ManagedRole Developer = new(
        "developer",
        BuiltInAccess.Developers,
        GrantName.Of(GrantArea.RawDatabase, GrantAction.Manage));

    public static readonly IReadOnlyList<ManagedRole> All = [Administrator, Developer];

    public static Option<ManagedRole> Parse(Option<string> key) =>
        key.Match(
            () => None,
            value => All.Find(role => string.Equals(role.Key, value, StringComparison.OrdinalIgnoreCase)));
}
