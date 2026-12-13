using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class WebPushStore(AbstractCoreContext context)
{
    public static Guid EndpointKey(string endpoint) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)).AsSpan(0, 16));

    public async Task<Option<WebPushSubscription>> Find(Guid id, CancellationToken cancellationToken)
    {
        var row = (await context.WebPushSubscriptions.LatestOf(context.WebPushSubscriptions)
            .OfKey(id).AsNoTracking().ToKeyedAsync(cancellationToken)).SingleOrDefault();
        return row is null ? None : Some(row.Entity with { Id = new(row.Key, row.Version) });
    }

    public async Task<IReadOnlyList<WebPushSubscription>> ForUser(Guid userId, CancellationToken cancellationToken)
    {
        var rows = await context.WebPushSubscriptions.LatestOf(context.WebPushSubscriptions)
            .AsNoTracking().Where(item => item.UserId == userId && item.Enabled).ToKeyedAsync(cancellationToken);
        return rows.Select(row => row.Entity with { Id = new(row.Key, row.Version) }).ToArray();
    }

    public async Task<IReadOnlyList<WebPushSubscription>> Enabled(int offset, int limit, CancellationToken cancellationToken)
    {
        var rows = await context.WebPushSubscriptions.LatestOf(context.WebPushSubscriptions)
            .AsNoTracking().Where(item => item.Enabled)
            .OrderBy(item => EF.Property<Guid>(item, VersionedColumns.Key))
            .Skip(offset).Take(limit).ToKeyedAsync(cancellationToken);
        return rows.Select(row => row.Entity with { Id = new(row.Key, row.Version) }).ToArray();
    }

    public async Task<Option<WebPushDelivery>> FindDelivery(Guid id, CancellationToken cancellationToken)
    {
        var row = (await context.WebPushDeliveries.LatestOf(context.WebPushDeliveries)
            .OfKey(id).AsNoTracking().ToKeyedAsync(cancellationToken)).SingleOrDefault();
        return row is null ? None : Some(row.Entity with { Id = new(row.Key, row.Version) });
    }

    public async Task<Option<DateTimeOffset>> DeliveryVersionTime(WebPushDelivery delivery, CancellationToken cancellationToken)
    {
        var key = $"{delivery.Id.Key}:{delivery.Id.Version}";
        return (await context.AuditLogEntries.AsNoTracking()
            .Where(item => item.EntityName == nameof(WebPushDelivery) && item.EntityKey == key)
            .Select(item => (DateTimeOffset?)item.Timestamp).MaxAsync(cancellationToken)).ToOption();
    }

    public async Task<bool> AppendDelivery(WebPushDelivery item, CancellationToken cancellationToken)
    {
        context.WebPushDeliveries.Add(item);
        context.Entry(item).StampVersionedKey(item.Id.Key, item.Id.Version);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            context.Entry(item).State = EntityState.Detached;
            DetachAudit(nameof(WebPushDelivery), item.Id.Key, item.Id.Version);
            if (await context.WebPushDeliveries.OfKey(item.Id.Key)
                    .AnyAsync(row => EF.Property<long>(row, VersionedColumns.Version) == item.Id.Version, cancellationToken))
            {
                return false;
            }
            throw;
        }
    }

    public async Task<Option<WebPushSubscription>> Register(Guid userId, Guid sessionId, string endpoint, string p256dh,
        string auth, CancellationToken cancellationToken)
    {
        var id = EndpointKey(endpoint);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var old = await Find(id, cancellationToken);
            var conflict = old.Match(
                () => false,
                subscription => subscription.UserId != userId || subscription.Endpoint != endpoint);
            if (conflict)
            {
                return None;
            }
            var version = old.Match(() => 1L, subscription => subscription.Id.Version + 1);
            var item = new WebPushSubscription(new(id, version),
                userId, sessionId, endpoint, p256dh, auth, true);
            if (await Append(item, cancellationToken))
            {
                return Some(item);
            }
        }
        return None;
    }

    public async Task<bool> Disable(Guid id, Guid userId, CancellationToken cancellationToken, long? expectedVersion = null)
    {
        var old = await Find(id, cancellationToken);
        if (old.IsNone())
        {
            return false;
        }
        var subscription = old.Match(() => throw new InvalidOperationException(), value => value);
        if (subscription.UserId != userId || !subscription.Enabled
            || expectedVersion.HasValue && subscription.Id.Version != expectedVersion.Value)
        {
            return false;
        }
        return await Append(subscription with { Id = new(id, subscription.Id.Version + 1), Enabled = false }, cancellationToken);
    }

    public async Task<bool> Append(WebPushSubscription item, CancellationToken cancellationToken)
    {
        context.WebPushSubscriptions.Add(item);
        context.Entry(item).StampVersionedKey(item.Id.Key, item.Id.Version);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            context.Entry(item).State = EntityState.Detached;
            DetachAudit(nameof(WebPushSubscription), item.Id.Key, item.Id.Version);
            if (await context.WebPushSubscriptions.OfKey(item.Id.Key)
                    .AnyAsync(row => EF.Property<long>(row, VersionedColumns.Version) == item.Id.Version, cancellationToken))
            {
                return false;
            }
            throw;
        }
    }

    private void DetachAudit(string entity, Guid key, long version)
    {
        var entityKey = $"{key}:{version}";
        foreach (var entry in context.ChangeTracker.Entries<AuditLogEntry>()
                     .Where(entry => entry.State == EntityState.Added
                                     && entry.Entity.EntityName == entity && entry.Entity.EntityKey == entityKey))
        {
            entry.State = EntityState.Detached;
        }
    }
}
