using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record PrivateMessageEmailDeliveryDto(
    VersionedKey<Guid> Id,
    Guid ConversationId,
    Guid MessageId,
    Guid UserId,
    string Email,
    string Status,
    int Attempts);
