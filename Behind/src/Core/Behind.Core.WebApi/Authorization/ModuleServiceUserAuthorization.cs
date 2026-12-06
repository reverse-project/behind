using Behind.Common.WebApi;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Domain;
using Microsoft.Extensions.Options;

namespace Behind.Core.WebApi.Authorization;

public sealed class ModuleServiceUserAuthorization(
    IServiceUserStore users,
    IAccessQueries access,
    IWallOfShameQueries bans,
    IOptionsMonitor<AccountsConfiguration> accounts,
    TimeProvider clock) : IModuleServiceUserAuthorization
{
    public async Task<bool> HoldsGrants(
        Guid userId,
        IReadOnlyCollection<string> grants,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (userId == Guid.Empty || !accounts.CurrentValue.ServiceUser)
        {
            return false;
        }

        var user = await users.Find(userId, cancellationToken);
        if (!user.Match(() => false, entry => entry.User.Enabled)
            || (await bans.FindActiveBan(userId, clock.GetUtcNow(), cancellationToken)).Match(() => false, _ => true))
        {
            return false;
        }

        var current = await access.GetUserAccess(userId, cancellationToken);
        return grants.All(current.Holds);
    }
}
