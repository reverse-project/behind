using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Domain;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record VfsFileVersion(VersionedKey<Guid> Id, VfsFile File, Option<Guid> ParentId)
{
    public string Type => File.Type;
    public string FileName => File.FileName;
    public string ContentType => File.ContentType;
    public long Length => File.Length;
    public string StorageKey => File.StorageKeyOf(Id.Key, ParentId);
}
