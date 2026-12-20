namespace Behind.Common.Database;

public static class VersionedKeyExtensions
{
    extension(Guid key)
    {
        public VersionedKey<Guid> AtVersion(long version) => new(key, version);
    }
}
