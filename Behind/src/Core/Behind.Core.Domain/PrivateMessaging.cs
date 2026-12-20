using Behind.Common;

namespace Behind.Core.Domain;

public sealed record PrivateConversation(
    [property: Sensible] string Subject,
    bool IsGroup,
    bool IsSystem,
    bool IsReport);

public sealed record PrivateConversationRecipient(
    bool IsRole,
    bool IsHidden);

public sealed record PrivateMessage(
    [property: Sensible] string Content,
    bool IsInitial);

public sealed record PrivateMailbox(
    bool Deleted,
    bool Left);

public sealed record PrivateMessageRead;

public sealed record PrivateUserBlock(
    bool Active);
