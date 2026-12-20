using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Storage;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database.Queries;

public sealed class VfsQueries(AbstractCoreContext context, IContentStore store) : IVfsQueries
{
    public async Task<Option<IVfsQueries.Content>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        int maximumBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        return await ReadLocked(key, async () =>
        {
            var files = await ScopedFiles(type, parentId, key).ToFilesAsync(cancellationToken);
            return await files.Head().Match(
                () => Task.FromResult<Option<IVfsQueries.Content>>(None),
                async file => (await store.Read(file.StorageKey, maximumBytes, cancellationToken))
                    .Map(bytes => new IVfsQueries.Content(file.File, bytes)));
        }, cancellationToken);
    }

    public async Task<Option<IVfsQueries.Content>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        CancellationToken cancellationToken = default)
    {
        return await ReadLocked(key, async () =>
        {
            var files = await ScopedFiles(type, parentId, key).ToFilesAsync(cancellationToken);
            return await files.Head().Match(
                () => Task.FromResult<Option<IVfsQueries.Content>>(None),
                async file => (await store.Read(file.StorageKey, cancellationToken))
                    .Map(bytes => new IVfsQueries.Content(file.File, bytes)));
        }, cancellationToken);
    }

    private IQueryable<VfsFile> ScopedFiles(string type, Guid parentId, Guid key)
    {
        var source = context.VfsFiles;
        return source.OfKey(key).LatestOf(source)
            .Where(file => file.Type == type
                           && EF.Property<Guid?>(file, VfsFileConfiguration.ParentIdProperty) == parentId);
    }

    public async Task<Option<IVfsQueries.Content>> Open(
        IReadOnlyList<string> types,
        Guid key,
        CancellationToken cancellationToken = default)
    {
        return await ReadLocked(key, async () =>
        {
            var files = await context.VfsFiles
                .InTypes(types)
                .OfKey(key)
                .ToFilesAsync(cancellationToken);
            return await files.Latest().Head().Match(
                () => Task.FromResult<Option<IVfsQueries.Content>>(None),
                async file => (await store.Read(file.StorageKey, cancellationToken))
                    .Map(bytes => new IVfsQueries.Content(file.File, bytes)));
        }, cancellationToken);
    }

    private async Task<Option<IVfsQueries.Content>> ReadLocked(
        Guid key, Func<Task<Option<IVfsQueries.Content>>> read, CancellationToken cancellationToken)
    {
        if (key == Guid.Empty)
        {
            return None;
        }
        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await VfsFileLock.Acquire(context, key, cancellationToken);
        var result = await read();
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }
}
