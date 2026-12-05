using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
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
        if (await Exists(key, cancellationToken))
        {
            return key;
        }

        var entity = new Notification(new(key, 1), notification.ModuleKey, notification.EventKey,
            notification.TitleKey, notification.Link, recipient, notification.RequiredGrant.Match(() => (string?)null, value => value));
        context.Notifications.Add(entity);
        context.Entry(entity).StampVersionedKey(key, 1);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            context.Entry(entity).State = EntityState.Detached;
            DetachPendingAudit(nameof(Notification), key, 1);
            if (!await Exists(key, cancellationToken))
            {
                throw;
            }
        }

        return key;
    }

    public async Task<IReadOnlyList<Row>> Candidates(Guid userId, CancellationToken cancellationToken = default)
    {
        var rows = await context.Notifications.LatestOf(context.Notifications).AsNoTracking()
            .Where(item => item.RecipientId == null || item.RecipientId == userId)
            .Select(item => new
            {
                Id = EF.Property<Guid>(item, VersionedColumns.Key),
                item.ModuleKey, item.EventKey, item.TitleKey, item.Link, item.RecipientId, item.RequiredGrant
            }).ToListAsync(cancellationToken);
        var receipts = await context.NotificationReceipts.LatestOf(context.NotificationReceipts).AsNoTracking()
            .Where(item => item.UserId == userId)
            .Select(item => new
            {
                item.NotificationId,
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

        var entity = new NotificationReceipt(new(key, latest + 1), row.Id, userId,
            action == "read" || row.IsRead,
            action == "archive" || action != "restore" && row.IsArchived);
        context.NotificationReceipts.Add(entity);
        context.Entry(entity).StampVersionedKey(key, latest + 1);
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
}
