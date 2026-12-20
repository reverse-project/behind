using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class PrivateMessageEmailStore(AbstractCoreContext context)
{
    public async Task Enqueue(Guid messageId, CancellationToken cancellationToken)
    {
        var message = await context.PrivateMessages.LatestOf(context.PrivateMessages).OfKey(messageId)
            .AsNoTracking()
            .Select(item => new
            {
                ConversationId = EF.Property<Guid>(item, PrivateMessagingProperties.ConversationId),
                AuthorId = EF.Property<Guid>(item, PrivateMessagingProperties.AuthorId),
                PrivateRecipientId = EF.Property<Guid?>(item, PrivateMessagingProperties.PrivateRecipientId),
                item.IsInitial
            }).SingleAsync(cancellationToken);
        var conversation = await context.PrivateConversations.LatestOf(context.PrivateConversations)
            .OfKey(message.ConversationId).AsNoTracking()
            .Select(item => new
            {
                SenderId = EF.Property<Guid>(item, PrivateMessagingProperties.SenderId),
                item.IsSystem,
                item.IsReport
            }).SingleAsync(cancellationToken);
        var recipients = await context.PrivateConversationRecipients.LatestOf(context.PrivateConversationRecipients)
            .AsNoTracking().Where(recipient =>
                EF.Property<Guid>(recipient, PrivateMessagingProperties.ConversationId) == message.ConversationId)
            .Select(recipient => new PrivateMessagingRecipient(
                EF.Property<Guid>(recipient, PrivateMessagingProperties.RecipientId), recipient.IsRole, recipient.IsHidden))
            .ToListAsync(cancellationToken);
        var roleIds = recipients.Where(recipient => recipient.IsRole).Select(recipient => recipient.Id).ToArray();
        var activeRoles = await context.Roles.Where(role => roleIds.Contains(EF.Property<Guid>(role, "Id")))
            .Select(role => EF.Property<Guid>(role, "Id")).ToArrayAsync(cancellationToken);
        var memberships = await context.Set<Dictionary<string, object>>("UserRoles")
            .Where(row => activeRoles.Contains(EF.Property<Guid>(row, "RoleId")))
            .Select(row => new { UserId = EF.Property<Guid>(row, "UserId"), RoleId = EF.Property<Guid>(row, "RoleId") })
            .ToListAsync(cancellationToken);
        var rolesByUser = memberships.ToLookup(member => member.UserId, member => member.RoleId);
        var candidates = recipients.Where(recipient => !recipient.IsRole).Select(recipient => recipient.Id)
            .Concat(memberships.Select(member => member.UserId)).Append(conversation.SenderId)
            .Where(id => id != message.AuthorId && id != BuiltInEntityIds.SystemUserId && id != BuiltInEntityIds.GuestUserId)
            .Distinct().ToArray();
        var left = await context.PrivateMailboxes.LatestOf(context.PrivateMailboxes)
            .Where(mailbox => EF.Property<Guid>(mailbox, PrivateMessagingProperties.ConversationId) == message.ConversationId
                              && mailbox.Left)
            .Select(mailbox => EF.Property<Guid>(mailbox, PrivateMessagingProperties.UserId)).ToArrayAsync(cancellationToken);
        var departed = left.ToHashSet();
        var audience = candidates.Where(id => !departed.Contains(id) && PrivateMessagingVisibility.CanReadMessage(
            new(message.ConversationId, conversation.SenderId, conversation.IsSystem, conversation.IsReport), recipients,
            new(messageId, message.ConversationId, message.AuthorId, message.PrivateRecipientId.ToOption(), message.IsInitial),
            new(id, rolesByUser[id].ToHashSet(), false)))
            .ToArray();
        var notifications = new NotificationStore(context);
        var notices = audience.Select(recipient => new ModuleNotification(
                "core", $"private-message:{messageId}", "notifications.privateMessage",
                $"#/private-messages/{message.ConversationId}", Some(recipient),
                Some(GrantName.Of(GrantArea.PrivateMessage, GrantAction.Read))))
            .ToList();
        if (conversation.IsReport || conversation.IsSystem)
        {
            notices.Add(new ModuleNotification(
                "core", $"private-moderation:{messageId}", "notifications.privateMessage",
                conversation.IsReport ? "#/manage/reports" : $"#/private-messages/{message.ConversationId}",
                None, Some(GrantName.Of(
                    conversation.IsReport ? GrantArea.Report : GrantArea.PrivateMessageModeration,
                    GrantAction.Manage))));
        }
        await notifications.StageMany(notices, cancellationToken);
        var destinations = await (from user in context.Users
                                  join email in context.Emails on EF.Property<Guid>(user, "Id") equals EF.Property<Guid>(email, "UserId")
                                  where audience.Contains(EF.Property<Guid>(user, "Id")) && email.ConfirmedAt != null
                                  select new { UserId = EF.Property<Guid>(user, "Id"), email.Value })
            .AsNoTracking().ToListAsync(cancellationToken);
        foreach (var destination in destinations.DistinctBy(destination => (destination.UserId, destination.Value.ToLowerInvariant())))
        {
            Stage(new(new(Guid.NewGuid(), 1), message.ConversationId, messageId, destination.UserId, destination.Value, "pending", 0));
        }
        await context.SaveChangesAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PrivateMessageEmailDeliveryDto>> Pending(CancellationToken cancellationToken)
    {
        if (await context.Set<PrivateMessageEmailDelivery>().LatestOf(context.Set<PrivateMessageEmailDelivery>())
                .AnyAsync(delivery => delivery.Attempts < 0
                    || (delivery.Status != "pending" && delivery.Status != "sending" && delivery.Status != "failed"
                        && delivery.Status != "sent" && delivery.Status != "cancelled"), cancellationToken))
        {
            throw new InvalidOperationException("Invalid private message email delivery state.");
        }
        return await context.Set<PrivateMessageEmailDelivery>().LatestOf(context.Set<PrivateMessageEmailDelivery>()).AsNoTracking()
            .Where(delivery => (delivery.Status == "pending" || delivery.Status == "failed") && delivery.Attempts < 3)
            .OrderBy(delivery => EF.Property<Guid>(delivery, VersionedColumns.Key)).Take(100)
            .Select(delivery => new PrivateMessageEmailDeliveryDto(
                new(EF.Property<Guid>(delivery, VersionedColumns.Key), EF.Property<long>(delivery, VersionedColumns.Version)),
                EF.Property<Guid>(delivery, PrivateMessageEmailDeliveryConfiguration.ConversationIdProperty),
                EF.Property<Guid>(delivery, PrivateMessageEmailDeliveryConfiguration.MessageIdProperty),
                EF.Property<Guid>(delivery, PrivateMessageEmailDeliveryConfiguration.UserIdProperty),
                delivery.Email, delivery.Status, delivery.Attempts))
            .ToListAsync(cancellationToken);
    }

    public async Task<Option<PrivateMessageEmailDeliveryDto>> Find(Guid id, CancellationToken cancellationToken)
    {
        var row = await context.Set<PrivateMessageEmailDelivery>().LatestOf(context.Set<PrivateMessageEmailDelivery>())
            .AsNoTracking().OfKey(id)
            .Select(delivery => new PrivateMessageEmailDeliveryDto(
                new(EF.Property<Guid>(delivery, VersionedColumns.Key), EF.Property<long>(delivery, VersionedColumns.Version)),
                EF.Property<Guid>(delivery, PrivateMessageEmailDeliveryConfiguration.ConversationIdProperty),
                EF.Property<Guid>(delivery, PrivateMessageEmailDeliveryConfiguration.MessageIdProperty),
                EF.Property<Guid>(delivery, PrivateMessageEmailDeliveryConfiguration.UserIdProperty),
                delivery.Email, delivery.Status, delivery.Attempts))
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public void Stage(PrivateMessageEmailDeliveryDto delivery)
    {
        var entity = new PrivateMessageEmailDelivery(delivery.Email, delivery.Status, delivery.Attempts);
        var entry = context.Add(entity);
        entry.StampVersionedKey(delivery.Id.Key, delivery.Id.Version);
        entry.Property<Guid>(PrivateMessageEmailDeliveryConfiguration.ConversationIdProperty).CurrentValue = delivery.ConversationId;
        entry.Property<Guid>(PrivateMessageEmailDeliveryConfiguration.MessageIdProperty).CurrentValue = delivery.MessageId;
        entry.Property<Guid>(PrivateMessageEmailDeliveryConfiguration.UserIdProperty).CurrentValue = delivery.UserId;
    }
}
