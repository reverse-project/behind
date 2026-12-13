using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Domain;

public sealed record PrivateMessagingRecipient(Guid Id, bool IsRole, bool IsHidden);

public sealed record PrivateMessagingBlock(Guid UserId, Guid BlockedUserId);

public sealed record PrivateMessagingViewer(
    Guid UserId,
    IReadOnlySet<Guid> RoleIds,
    bool CanModerateSystemMessages,
    bool CanModerateReports = false);

public sealed record PrivateMessagingConversation(Guid Id, Guid SenderId, bool IsSystem, bool IsReport = false);

public sealed record PrivateMessagingMessage(
    Guid Id,
    Guid ConversationId,
    Guid AuthorId,
    Option<Guid> PrivateRecipientId,
    bool IsInitial);

public static class PrivateMessagingVisibility
{
    public static bool CanSendDirect(
        Guid senderId,
        Guid recipientId,
        bool isSystem,
        IReadOnlyCollection<PrivateMessagingBlock> blocks) =>
        isSystem || !blocks.Any(block =>
            block.UserId == senderId && block.BlockedUserId == recipientId
            || block.UserId == recipientId && block.BlockedUserId == senderId);

    public static bool CanReadConversation(
        PrivateMessagingConversation conversation,
        IReadOnlyCollection<PrivateMessagingRecipient> recipients,
        PrivateMessagingViewer viewer) =>
        viewer.UserId == conversation.SenderId
        || conversation.IsSystem && viewer.CanModerateSystemMessages
        || conversation.IsReport && viewer.CanModerateReports
        || recipients.Any(recipient => Matches(recipient, viewer));

    public static bool CanReadMessage(
        PrivateMessagingConversation conversation,
        IReadOnlyCollection<PrivateMessagingRecipient> recipients,
        PrivateMessagingMessage message,
        PrivateMessagingViewer viewer)
    {
        if (message.ConversationId != conversation.Id || !CanReadConversation(conversation, recipients, viewer))
        {
            return false;
        }

        if (conversation.IsSystem && message.PrivateRecipientId.IsNone()
            && (!message.IsInitial || message.AuthorId != conversation.SenderId))
        {
            return false;
        }

        return message.PrivateRecipientId.Match(
            () => true,
            privateRecipientId => viewer.UserId == conversation.SenderId
                                  || viewer.UserId == privateRecipientId
                                  || conversation.IsSystem && viewer.CanModerateSystemMessages
                                  || conversation.IsReport && viewer.CanModerateReports);
    }

    public static bool TryGetReplyRecipient(
        PrivateMessagingConversation conversation,
        IReadOnlyCollection<PrivateMessagingRecipient> recipients,
        PrivateMessagingViewer viewer,
        Option<PrivateMessagingMessage> replyTo,
        out Option<Guid> privateRecipientId)
    {
        privateRecipientId = None;

        if (viewer.UserId != conversation.SenderId
            && !(conversation.IsReport && viewer.CanModerateReports)
            && !recipients.Any(recipient => Matches(recipient, viewer))
            || replyTo.Match(
                () => false,
                message => !CanReadMessage(conversation, recipients, message, viewer)))
        {
            return false;
        }

        var inheritedRecipient = replyTo.Bind(message => message.PrivateRecipientId);
        if (inheritedRecipient.Match(() => false, _ => true))
        {
            privateRecipientId = inheritedRecipient;
            return true;
        }

        if (viewer.UserId == conversation.SenderId)
        {
            return !conversation.IsSystem;
        }

        var hidden = recipients.Any(recipient => recipient.IsHidden && Matches(recipient, viewer));
        if (conversation.IsSystem || hidden)
        {
            privateRecipientId = Some(viewer.UserId);
        }

        return true;
    }

    public static bool CanExposeRecipient(PrivateMessagingRecipient recipient) => !recipient.IsHidden;

    private static bool Matches(PrivateMessagingRecipient recipient, PrivateMessagingViewer viewer) =>
        recipient.IsRole ? viewer.RoleIds.Contains(recipient.Id) : recipient.Id == viewer.UserId;
}
