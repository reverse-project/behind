using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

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
