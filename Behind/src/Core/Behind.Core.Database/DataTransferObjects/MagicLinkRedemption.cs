using Behind.Core.Domain;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record MagicLinkRedemption(Guid UserId, MagicLinkFunction Function);
