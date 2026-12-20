using Behind.Core.Domain;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record SubaccountLinkActor(
    Guid UserId,
    HumanUser User,
    Guid? PendingParentId,
    Guid? PendingLinkRequestId);
