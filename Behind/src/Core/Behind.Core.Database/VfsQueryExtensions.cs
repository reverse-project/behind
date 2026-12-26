using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public static class VfsQueryExtensions
{
    extension(IQueryable<VfsFile> files)
    {
        public IQueryable<VfsFile> InTypes(IReadOnlyList<string> types) =>
            files.Where(file => types.Contains(file.Type));

        public IQueryable<VfsFile> InSameKindAs(string type) =>
            files.InTypes(VfsTypes.SameKindAs(type));

        public async Task<IReadOnlyList<VfsFileVersion>> ToFilesAsync(CancellationToken cancellationToken = default)
        {
            var rows = await files
                .Select(file => new
                {
                    File = file,
                    Key = EF.Property<Guid>(file, VersionedColumns.Key),
                    Version = EF.Property<long>(file, VersionedColumns.Version),
                    ParentId = EF.Property<Guid?>(file, VfsFileConfiguration.ParentIdProperty)
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return rows
                .Select(row => new VfsFileVersion(
                    row.Key.AtVersion(row.Version),
                    row.File,
                    row.ParentId.ToOption()))
                .ToList();
        }
    }

    extension(IEnumerable<VfsFileVersion> files)
    {
        public IEnumerable<VfsFileVersion> Latest() =>
            files
                .GroupBy(file => file.Id.Key)
                .Select(versions => versions.MaxBy(file => file.Id.Version)!);
    }
}
