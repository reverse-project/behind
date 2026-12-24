using Behind.Common.Database;
using Behind.Common.Modules;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubWorkSubscriptions(IFanSubContext context)
{
    private IQueryable<FanSubWorkSubscription> Subscriptions => context.Context.Set<FanSubWorkSubscription>();

    private static Guid Key(Guid userId, Guid workId) =>
        Guid.FromName("46414e53", $"{userId:D}:{workId:D}");

    public async Task<bool> IsSubscribed(Guid userId, Guid workId, CancellationToken cancellationToken = default) =>
        await Subscriptions.LatestOf(Subscriptions).OfKey(Key(userId, workId))
            .AnyAsync(item => item.Enabled
                              && EF.Property<Guid>(item, "UserId") == userId
                              && EF.Property<Guid>(item, "WorkId") == workId, cancellationToken);

    public async Task<bool> Set(
        Guid userId, Guid workId, bool enabled, CancellationToken cancellationToken = default)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("A user is required.", nameof(userId));
        }
        if (workId == Guid.Empty)
        {
            return !enabled;
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        if (enabled && !await context.IsVisibleCatalogLinkOwner(
                CatalogLinkOwnerScope.Work, workId, cancellationToken))
        {
            return false;
        }

        var key = Key(userId, workId);
        var current = await Subscriptions.LatestOf(Subscriptions).OfKey(key)
            .Select(item => new
            {
                Version = EF.Property<long>(item, VersionedColumns.Version),
                UserId = EF.Property<Guid>(item, "UserId"),
                WorkId = EF.Property<Guid>(item, "WorkId"),
                item.Enabled
            }).SingleOrDefaultAsync(cancellationToken);
        if (current is not null && (current.UserId != userId || current.WorkId != workId))
        {
            throw new InvalidOperationException("The subscription key belongs to a different user or work.");
        }
        if (current?.Enabled == enabled || current is null && !enabled)
        {
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        var subscription = new FanSubWorkSubscription(enabled);
        context.Context.Add(subscription);
        var entry = context.Context.Entry(subscription);
        entry.StampVersionedKey(key, (current?.Version ?? 0) + 1);
        entry.Property<Guid>("UserId").CurrentValue = userId;
        entry.Property<Guid>("WorkId").CurrentValue = workId;
        await context.Context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<Guid>> Recipients(Guid workId, CancellationToken cancellationToken = default) =>
        await Subscriptions.LatestOf(Subscriptions)
            .Where(item => item.Enabled && EF.Property<Guid>(item, "WorkId") == workId)
            .Select(item => EF.Property<Guid>(item, "UserId"))
            .ToListAsync(cancellationToken);
}
