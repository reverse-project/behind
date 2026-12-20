using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record SessionActor(
    Guid UserId,
    Option<Guid> ImpersonatorId,
    bool IsRestrictedAdult = false,
    Option<Guid> FamilyPrimaryUserId = default,
    Option<Guid> FamilyManagerUserId = default);
