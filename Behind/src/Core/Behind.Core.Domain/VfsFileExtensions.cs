using Behind.Common;

namespace Behind.Core.Domain;

public static class VfsFileExtensions
{
    extension(Option<string> fileName)
    {
        public string ToVfsFileName(string fallback) =>
            fileName.ToSafeFileName(fallback, VfsFile.MaxFileNameLength);
    }

    extension(VfsFile file)
    {
        public string StorageKeyOf(Guid key, Option<Guid> parentId = default) =>
            parentId.Match(
                () => $"{file.Type}/{key:D}",
                parent => $"{file.Type}/{parent:D}/{key:D}");
    }
}
