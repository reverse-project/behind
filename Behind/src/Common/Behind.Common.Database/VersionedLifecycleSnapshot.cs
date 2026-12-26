namespace Behind.Common.Database;

public sealed record VersionedLifecycleSnapshot(long Version, bool IsDeleted, long LifecycleToken);
