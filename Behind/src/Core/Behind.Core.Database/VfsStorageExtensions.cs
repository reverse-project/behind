using Behind.Common;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public static class VfsStorageExtensions
{
    extension(AbstractCoreContext context)
    {
        public void AddVfsFile(VfsFile file, Option<Guid> parentId = default)
        {
            context.VfsFiles.Add(file);
            context.Entry(file).Property<Guid?>(VfsFileConfiguration.ParentIdProperty).CurrentValue =
                parentId.Match<Guid?>(() => null, parent => parent);
        }
    }
}
