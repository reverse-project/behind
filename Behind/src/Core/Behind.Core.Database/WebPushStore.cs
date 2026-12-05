using System.Security.Cryptography;
using System.Text;
using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public sealed class WebPushStore(AbstractCoreContext context)
{
    public static Guid EndpointKey(string endpoint) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(new Uri(endpoint).GetLeftPart(UriPartial.Path))).AsSpan(0, 16));

    public async Task<WebPushSubscription?> Find(Guid id, CancellationToken cancellationToken)
    {
        var row = (await context.WebPushSubscriptions.LatestOf(context.WebPushSubscriptions)
            .OfKey(id).AsNoTracking().ToKeyedAsync(cancellationToken)).SingleOrDefault();
        return row is null ? null : row.Entity with { Id = new(row.Key, row.Version) };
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

    public async Task<WebPushDelivery?> FindDelivery(Guid id, CancellationToken cancellationToken)
    {
        var row = (await context.WebPushDeliveries.LatestOf(context.WebPushDeliveries)
            .OfKey(id).AsNoTracking().ToKeyedAsync(cancellationToken)).SingleOrDefault();
        return row is null ? null : row.Entity with { Id = new(row.Key, row.Version) };
    }

    public async Task<DateTimeOffset?> DeliveryVersionTime(WebPushDelivery delivery, CancellationToken cancellationToken)
    {
        var key = $"{delivery.Id.Key}:{delivery.Id.Version}";
        return await context.AuditLogEntries.AsNoTracking()
            .Where(item => item.EntityName == nameof(WebPushDelivery) && item.EntityKey == key)
            .Select(item => (DateTimeOffset?)item.Timestamp).MaxAsync(cancellationToken);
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

    public async Task<WebPushSubscription?> Register(Guid userId, Guid sessionId, string endpoint, string p256dh,
        string auth, CancellationToken cancellationToken)
    {
        var id = EndpointKey(endpoint);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var old = await Find(id, cancellationToken);
            if (old is not null && (old.UserId != userId || old.Endpoint != endpoint))
            {
                return null;
            }
            var item = new WebPushSubscription(new(id, (old?.Id.Version ?? 0) + 1),
                userId, sessionId, endpoint, p256dh, auth, true);
            if (await Append(item, cancellationToken))
            {
                return item;
            }
        }
        return null;
    }

    public async Task<bool> Disable(Guid id, Guid userId, CancellationToken cancellationToken, long? expectedVersion = null)
    {
        var old = await Find(id, cancellationToken);
        if (old is null || old.UserId != userId || !old.Enabled
            || expectedVersion.HasValue && old.Id.Version != expectedVersion.Value)
        {
            return false;
        }
        return await Append(old with { Id = new(id, old.Id.Version + 1), Enabled = false }, cancellationToken);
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
