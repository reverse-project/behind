namespace Behind.Common.Database;

public enum VersionedLifecycleResult
{
    Applied,
    NotFound,
    Conflict,
    Rejected
}
