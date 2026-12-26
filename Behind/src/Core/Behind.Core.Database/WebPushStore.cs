using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class WebPushStore(AbstractCoreContext context)
{
    private sealed record SubscriptionRow(
        Guid Key,
        long Version,
        Guid UserId,
        Guid SessionId,
        string Endpoint,
        string P256dh,
        string Auth,
        bool Enabled)
    {
        public WebPushSubscriptionDto ToDto() =>
            new(Key.AtVersion(Version), UserId, SessionId, Endpoint, P256dh, Auth, Enabled);
    }

    private sealed record DeliveryRow(
        Guid Key,
        long Version,
        Guid NotificationId,
        Guid SubscriptionId,
        string Status,
        int Attempts)
    {
        public WebPushDeliveryDto ToDto() =>
            new(Key.AtVersion(Version), NotificationId, SubscriptionId, Status, Attempts);
    }

    public static Guid EndpointKey(string endpoint) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(endpoint)).AsSpan(0, 16));

    public async Task<Option<WebPushSubscriptionDto>> Find(Guid id, CancellationToken cancellationToken)
    {
        var row = await SubscriptionRows(context.WebPushSubscriptions.LatestOf(context.WebPushSubscriptions)
            .OfKey(id)).SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row.ToDto());
    }

    public async Task<IReadOnlyList<WebPushSubscriptionDto>> ForUser(Guid userId, CancellationToken cancellationToken)
    {
        var rows = await SubscriptionRows(context.WebPushSubscriptions.LatestOf(context.WebPushSubscriptions)
            .Where(item => EF.Property<Guid>(item, WebPushSubscriptionConfiguration.UserIdProperty) == userId
                           && item.Enabled)).ToListAsync(cancellationToken);
        return rows.Select(row => row.ToDto()).ToArray();
    }

    public async Task<IReadOnlyList<WebPushSubscriptionDto>> Enabled(
        int offset,
        int limit,
        CancellationToken cancellationToken)
    {
        var rows = await SubscriptionRows(context.WebPushSubscriptions.LatestOf(context.WebPushSubscriptions)
            .Where(item => item.Enabled)
            .OrderBy(item => EF.Property<Guid>(item, VersionedColumns.Key))
            .Skip(offset)
            .Take(limit)).ToListAsync(cancellationToken);
        return rows.Select(row => row.ToDto()).ToArray();
    }

    public async Task<Option<WebPushDeliveryDto>> FindDelivery(Guid id, CancellationToken cancellationToken)
    {
        var row = await DeliveryRows(context.WebPushDeliveries.LatestOf(context.WebPushDeliveries)
            .OfKey(id)).SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row.ToDto());
    }

    public async Task<Option<DateTimeOffset>> DeliveryVersionTime(
        WebPushDeliveryDto delivery,
        CancellationToken cancellationToken)
    {
        var key = $"{delivery.Id.Key}:{delivery.Id.Version}";
        return (await context.AuditLogEntries.AsNoTracking()
            .Where(item => item.EntityName == nameof(WebPushDelivery) && item.EntityKey == key)
            .Select(item => (DateTimeOffset?)item.Timestamp).MaxAsync(cancellationToken)).ToOption();
    }

    public async Task<bool> AppendDelivery(WebPushDeliveryDto item, CancellationToken cancellationToken)
    {
        var entity = new WebPushDelivery(item.Status, item.Attempts);
        context.WebPushDeliveries.Add(entity);
        var entry = context.Entry(entity);
        entry.StampVersionedKey(item.Id.Key, item.Id.Version);
        entry.Property<Guid>(WebPushDeliveryConfiguration.NotificationIdProperty).CurrentValue = item.NotificationId;
        entry.Property<Guid>(WebPushDeliveryConfiguration.SubscriptionIdProperty).CurrentValue = item.SubscriptionId;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            DetachAudit(nameof(WebPushDelivery), item.Id.Key, item.Id.Version);
            if (await context.WebPushDeliveries.OfKey(item.Id.Key)
                    .AnyAsync(row => EF.Property<long>(row, VersionedColumns.Version) == item.Id.Version, cancellationToken))
            {
                return false;
            }
            throw;
        }
    }

    public async Task<Option<WebPushSubscriptionDto>> Register(
        Guid userId,
        Guid sessionId,
        string endpoint,
        string p256dh,
        string auth,
        CancellationToken cancellationToken)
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
            var item = new WebPushSubscriptionDto(new(id, version), userId, sessionId, endpoint, p256dh, auth, true);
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
        return await Append(subscription with
        {
            Id = id.AtVersion(subscription.Id.Version + 1),
            Enabled = false
        }, cancellationToken);
    }

    public async Task<bool> Append(WebPushSubscriptionDto item, CancellationToken cancellationToken)
    {
        var entity = item.ToDomain();
        context.WebPushSubscriptions.Add(entity);
        var entry = context.Entry(entity);
        entry.StampVersionedKey(item.Id.Key, item.Id.Version);
        entry.Property<Guid>(WebPushSubscriptionConfiguration.UserIdProperty).CurrentValue = item.UserId;
        entry.Property<Guid>(WebPushSubscriptionConfiguration.SessionIdProperty).CurrentValue = item.SessionId;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            DetachAudit(nameof(WebPushSubscription), item.Id.Key, item.Id.Version);
            if (await context.WebPushSubscriptions.OfKey(item.Id.Key)
                    .AnyAsync(row => EF.Property<long>(row, VersionedColumns.Version) == item.Id.Version, cancellationToken))
            {
                return false;
            }
            throw;
        }
    }

    private IQueryable<SubscriptionRow> SubscriptionRows(IQueryable<WebPushSubscription> subscriptions) =>
        subscriptions.Select(item => new SubscriptionRow(
            EF.Property<Guid>(item, VersionedColumns.Key),
            EF.Property<long>(item, VersionedColumns.Version),
            EF.Property<Guid>(item, WebPushSubscriptionConfiguration.UserIdProperty),
            EF.Property<Guid>(item, WebPushSubscriptionConfiguration.SessionIdProperty),
            item.Endpoint,
            item.P256dh,
            item.Auth,
            item.Enabled));

    private IQueryable<DeliveryRow> DeliveryRows(IQueryable<WebPushDelivery> deliveries) =>
        deliveries.Select(item => new DeliveryRow(
            EF.Property<Guid>(item, VersionedColumns.Key),
            EF.Property<long>(item, VersionedColumns.Version),
            EF.Property<Guid>(item, WebPushDeliveryConfiguration.NotificationIdProperty),
            EF.Property<Guid>(item, WebPushDeliveryConfiguration.SubscriptionIdProperty),
            item.Status,
            item.Attempts));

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
