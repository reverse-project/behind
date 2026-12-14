using Behind.Common;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public partial class AbstractCoreContext
{
    public DbSet<UserAgent> UserAgents => Set<UserAgent>();

    private async Task<Guid> GetOrAddUserAgentKeyAsync(UserAgent userAgent, CancellationToken cancellationToken)
    {
        var tracked = FindTrackedUserAgentKey(userAgent);
        if (tracked.IsNone())
        {
            return (await FindUserAgentKeyQuery(userAgent).FirstOrDefaultAsync(cancellationToken))
                .ToOption()
                .GetOrElse(() => AddUserAgent(userAgent));
        }

        return tracked.Match(() => throw new InvalidOperationException(), key => key);
    }

    private Guid GetOrAddUserAgentKey(UserAgent userAgent) =>
        FindTrackedUserAgentKey(userAgent).GetOrElse(() =>
            FindUserAgentKeyQuery(userAgent).FirstOrDefault().ToOption()
                .GetOrElse(() => AddUserAgent(userAgent)));

    private Option<Guid> FindTrackedUserAgentKey(UserAgent userAgent) =>
        UserAgents.Local
            .Where(tracked => tracked.Value == userAgent.Value)
            .Select(tracked => Entry(tracked).Property<Guid>("Id").CurrentValue)
            .Head();

    private IQueryable<Guid?> FindUserAgentKeyQuery(UserAgent userAgent)
    {
        var value = userAgent.Value;
        return UserAgents
            .Where(stored => stored.Value == value)
            .Select(stored => (Guid?)EF.Property<Guid>(stored, "Id"));
    }

    private Guid AddUserAgent(UserAgent userAgent) =>
        UserAgents.Add(userAgent).Property<Guid>("Id").CurrentValue;
}
