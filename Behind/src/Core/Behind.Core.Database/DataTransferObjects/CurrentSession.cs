using Behind.Common;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record CurrentSession(
    Guid SessionId,
    Guid UserId,
    bool IsImpersonated = false,
    Option<Guid> FamilyPrimaryUserId = default,
    Option<Guid> FamilyManagerUserId = default);
