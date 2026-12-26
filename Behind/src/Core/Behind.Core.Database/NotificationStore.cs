using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class NotificationStore(AbstractCoreContext context) : IModuleNotifications
{
    public sealed record Row(Guid Id, string ModuleKey, string EventKey, string TitleKey, string Link,
        Guid? RecipientId, string? RequiredGrant, long Version, bool IsRead, bool IsArchived);

    public async Task<Guid> Raise(ModuleNotification notification, CancellationToken cancellationToken = default)
    {
        var entry = Prepare(notification);
        if (await Exists(entry.Key, cancellationToken))
        {
            return entry.Key;
        }

        Add(entry);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            context.Entry(entry.Entity).State = EntityState.Detached;
            DetachPendingAudit(nameof(Notification), entry.Key, 1);
            if (!await Exists(entry.Key, cancellationToken))
            {
                throw;
            }
        }

        return entry.Key;
    }

    public async Task<IReadOnlyList<Guid>> RaiseMany(
        IEnumerable<ModuleNotification> notifications,
        CancellationToken cancellationToken = default)
    {
        var entries = notifications.Select(Prepare).DistinctBy(entry => entry.Key).ToArray();
        if (entries.Length == 0)
        {
            return [];
        }

        var added = await AddMissing(entries, cancellationToken);
        if (added.Length == 0)
        {
            return entries.Select(entry => entry.Key).ToArray();
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            foreach (var entry in added)
            {
                context.Entry(entry.Entity).State = EntityState.Detached;
                DetachPendingAudit(nameof(Notification), entry.Key, 1);
            }

            foreach (var entry in added)
            {
                if (!await Exists(entry.Key, cancellationToken))
                {
                    throw;
                }
            }
        }

        return entries.Select(entry => entry.Key).ToArray();
    }

    internal async Task StageMany(
        IEnumerable<ModuleNotification> notifications,
        CancellationToken cancellationToken = default)
    {
        var entries = notifications.Select(Prepare).DistinctBy(entry => entry.Key).ToArray();
        await AddMissing(entries, cancellationToken);
    }

    public async Task<IReadOnlyList<Row>> Candidates(Guid userId, CancellationToken cancellationToken = default)
    {
        var rows = await context.Notifications.LatestOf(context.Notifications).AsNoTracking()
            .Where(item => EF.Property<Guid?>(item, NotificationConfiguration.RecipientIdProperty) == null
                           || EF.Property<Guid?>(item, NotificationConfiguration.RecipientIdProperty) == userId)
            .Select(item => new
            {
                Id = EF.Property<Guid>(item, VersionedColumns.Key),
                item.ModuleKey, item.EventKey, item.TitleKey, item.Link,
                RecipientId = EF.Property<Guid?>(item, NotificationConfiguration.RecipientIdProperty),
                item.RequiredGrant
            }).ToListAsync(cancellationToken);
        var receipts = await context.NotificationReceipts.LatestOf(context.NotificationReceipts).AsNoTracking()
            .Where(item => EF.Property<Guid>(item, NotificationReceiptConfiguration.UserIdProperty) == userId)
            .Select(item => new
            {
                NotificationId = EF.Property<Guid>(item, NotificationReceiptConfiguration.NotificationIdProperty),
                Version = EF.Property<long>(item, VersionedColumns.Version),
                item.IsRead, item.IsArchived
            }).ToListAsync(cancellationToken);
        var byNotification = receipts.ToDictionary(item => item.NotificationId);
        return rows.Select(item =>
        {
            var receipt = byNotification.GetValueOrDefault(item.Id);
            return new Row(item.Id, item.ModuleKey, item.EventKey, item.TitleKey, item.Link,
                item.RecipientId, item.RequiredGrant, receipt?.Version ?? 0,
                receipt?.IsRead ?? false, receipt?.IsArchived ?? false);
        }).ToArray();
    }

    public async Task<bool> Change(Row row, Guid userId, long expectedVersion, string action,
        CancellationToken cancellationToken = default)
    {
        if (expectedVersion < 0 || expectedVersion == long.MaxValue || action is not ("read" or "archive" or "restore"))
        {
            return false;
        }

        var key = Key("receipt", row.Id.ToString("D"), userId.ToString("D"));
        var latest = await context.NotificationReceipts.OfKey(key).LatestVersionAsync(key, cancellationToken);
        if (latest != expectedVersion)
        {
            return false;
        }

        var entity = new NotificationReceipt(
            action == "read" || row.IsRead,
            action == "archive" || action != "restore" && row.IsArchived);
        context.NotificationReceipts.Add(entity);
        var entityEntry = context.Entry(entity);
        entityEntry.StampVersionedKey(key, latest + 1);
        entityEntry.Property<Guid>(NotificationReceiptConfiguration.NotificationIdProperty).CurrentValue = row.Id;
        entityEntry.Property<Guid>(NotificationReceiptConfiguration.UserIdProperty).CurrentValue = userId;
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            DetachPendingAudit(nameof(NotificationReceipt), key, latest + 1);
            if (await context.NotificationReceipts.OfKey(key).LatestVersionAsync(key, cancellationToken) != expectedVersion)
            {
                return false;
            }

            throw;
        }
    }

    private static Guid Key(params string[] parts)
    {
        var text = string.Concat(parts.Select(part => $"{Encoding.UTF8.GetByteCount(part)}:{part}"));
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 16));
    }

    private sealed record Entry(Guid Key, Notification Entity, Guid? RecipientId);

    private static Entry Prepare(ModuleNotification notification)
    {
        if (!ValidField(notification.ModuleKey, Notification.ModuleKeyMaxLength)
            || !ValidField(notification.EventKey, Notification.EventKeyMaxLength)
            || !ValidField(notification.TitleKey, Notification.TitleKeyMaxLength)
            || !ValidLink(notification.Link)
            || notification.RecipientId == None && notification.RequiredGrant == None
            || notification.RequiredGrant.Match(() => false, grant => !ValidField(grant, Notification.RequiredGrantMaxLength)))
        {
            throw new ArgumentException("A notification requires a module, event, title, link and recipient or grant.", nameof(notification));
        }

        var recipient = notification.RecipientId.Match(() => (Guid?)null, id => id);
        var key = Key("notification", notification.ModuleKey, notification.EventKey, recipient?.ToString("D") ?? "");
        var entity = new Notification(notification.ModuleKey, notification.EventKey,
            notification.TitleKey, notification.Link,
            notification.RequiredGrant.Match(() => (string?)null, value => value));
        return new Entry(key, entity, recipient);
    }

    private async Task<Entry[]> AddMissing(Entry[] entries, CancellationToken cancellationToken)
    {
        if (entries.Length == 0)
        {
            return [];
        }

        var keys = entries.Select(entry => entry.Key).ToArray();
        var existing = await context.Notifications.LatestOf(context.Notifications).AsNoTracking()
            .Where(item => keys.Contains(EF.Property<Guid>(item, VersionedColumns.Key)))
            .Select(item => EF.Property<Guid>(item, VersionedColumns.Key))
            .ToArrayAsync(cancellationToken);
        var known = existing.Concat(context.Notifications.Local.Select(item =>
            context.Entry(item).Property<Guid>(VersionedColumns.Key).CurrentValue)).ToHashSet();
        var added = entries.Where(entry => !known.Contains(entry.Key)).ToArray();
        foreach (var entry in added)
        {
            Add(entry);
        }

        return added;
    }

    private static bool ValidField(string value, int maxLength) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && !value.Any(char.IsControl);

    private static bool ValidLink(string value)
    {
        if (!ValidField(value, Notification.LinkMaxLength)
            || !value.StartsWith("#/", StringComparison.Ordinal)
            || value.Any(character => char.IsWhiteSpace(character) || character == '\\' || char.IsControl(character)))
        {
            return false;
        }

        for (var index = 0; index < value.Length; index++)
        {
            if (value[index] == '%' && (index + 2 >= value.Length
                || !Uri.IsHexDigit(value[index + 1]) || !Uri.IsHexDigit(value[index + 2])))
            {
                return false;
            }
        }

        var decoded = Uri.UnescapeDataString(value);
        return !decoded.Any(character => char.IsControl(character) || char.IsWhiteSpace(character) || character == '\\');
    }

    private async Task<bool> Exists(Guid key, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        return await context.Notifications.OfKey(key).AnyAsync(cancellationToken);
    }

    private void DetachPendingAudit(string entityName, Guid key, long version)
    {
        var entityKey = $"{key}:{version}";
        foreach (var entry in context.ChangeTracker.Entries<AuditLogEntry>()
                     .Where(entry => entry.State == EntityState.Added
                                     && entry.Entity.EntityName == entityName && entry.Entity.EntityKey == entityKey))
        {
            entry.State = EntityState.Detached;
        }
    }

    private void Add(Entry entry)
    {
        context.Notifications.Add(entry.Entity);
        var entity = context.Entry(entry.Entity);
        entity.StampVersionedKey(entry.Key, 1);
        entity.Property<Guid?>(NotificationConfiguration.RecipientIdProperty).CurrentValue = entry.RecipientId;
    }
}
