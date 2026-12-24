namespace Behind.Core.Domain;

public sealed record NewsThank(Guid NewsId, Guid ReleaseId, long ReleaseVersion, Guid UserId);
