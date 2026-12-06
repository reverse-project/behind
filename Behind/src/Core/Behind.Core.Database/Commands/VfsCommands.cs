using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Storage;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Behind.Core.Database.Commands;

public sealed class VfsCommands(AbstractCoreContext context, IContentStore store) : IVfsCommands
{
    private sealed record Move(VfsFile From, VfsFile To);

    public async Task<Guid> Add(IVfsCommands.Upload upload, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(upload);

        var key = Guid.CreateVersion7();
        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        await VfsFileLock.Acquire(context, key, cancellationToken);
        var file = new VfsFile(upload.Type, upload.FileName, upload.ContentType, upload.Content.LongLength);
        var storageKey = file.StorageKeyOf(key);

        await store.Write(storageKey, upload.Content, cancellationToken);

        await context.VfsFiles.AddAsync(file, cancellationToken);
        context.Entry(file).StampVersionedKey(key, VersionedColumns.FirstVersion);
        await context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return key;
    }

    public async Task Attach(
        string type,
        Guid parentId,
        IReadOnlyCollection<Guid> keys,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        if (keys.Count == 0)
        {
            return;
        }

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        foreach (var key in keys.Where(key => key != Guid.Empty).Distinct().Order())
        {
            await VfsFileLock.Acquire(context, key, cancellationToken);
        }
        var moves = (await context.VfsFiles.InSameKindAs(type).OfKeys(keys).ToFilesAsync(cancellationToken))
            .Latest()
            .Where(file => file.ParentId is null)
            .Select(file => new Move(
                file,
                file with
                {
                    Id = new VersionedKey<Guid>(file.Id.Key, file.Id.Version + 1),
                    Type = type,
                    ParentId = parentId
                }))
            .ToList();

        foreach (var move in moves)
        {
            await store.Copy(move.From.StorageKey, move.To.StorageKey, cancellationToken);
        }

        foreach (var move in moves)
        {
            await context.VfsFiles.AddAsync(move.To, cancellationToken);
            context.Entry(move.To).StampVersionedKey(move.To.Id.Key, move.To.Id.Version);
        }
        await context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task DeleteScoped(string type, Guid parentId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        if (parentId == Guid.Empty)
        {
            throw new ArgumentException("A scoped VFS parent is required.", nameof(parentId));
        }
        if (context.Database.CurrentTransaction is { } current
            && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Scoped VFS deletion requires a serializable transaction.");
        }

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var keys = await LatestScoped(type, parentId)
            .Select(file => EF.Property<Guid>(file, VersionedColumns.Key))
            .Distinct()
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);
        foreach (var key in keys)
        {
            await VfsFileLock.Acquire(context, key, cancellationToken);
        }

        var currentKeys = await LatestScoped(type, parentId)
            .Select(file => EF.Property<Guid>(file, VersionedColumns.Key))
            .Distinct()
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);
        List<VfsFile> files = [];
        if (currentKeys.Count > 0)
        {
            files = await context.VfsFiles.IgnoreQueryFilters().OfKeys(currentKeys).ToListAsync(cancellationToken);
        }
        context.VfsFiles.RemoveRange(files);
        await context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task Delete(IReadOnlyCollection<Guid> keys, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(keys);

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        foreach (var key in keys.Where(key => key != Guid.Empty).Distinct().Order())
        {
            await VfsFileLock.Acquire(context, key, cancellationToken);
        }
        var files = await context.VfsFiles.OfKeys(keys).ToListAsync(cancellationToken);
        context.VfsFiles.RemoveRange(files);
        await context.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task<bool> DeleteScopedFile(
        string type, Guid parentId, Guid key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        if (parentId == Guid.Empty || key == Guid.Empty)
        {
            throw new ArgumentException("A scoped VFS parent and file key are required.");
        }
        if (context.Database.CurrentTransaction is { } current
            && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Scoped VFS deletion requires a serializable transaction.");
        }

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        await VfsFileLock.Acquire(context, key, cancellationToken);
        var matches = await LatestScoped(type, parentId).OfKey(key).AnyAsync(cancellationToken);
        if (matches)
        {
            var files = await context.VfsFiles.IgnoreQueryFilters().OfKey(key).ToListAsync(cancellationToken);
            context.VfsFiles.RemoveRange(files);
            await context.SaveChangesAsync(cancellationToken);
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return matches;
    }

    private IQueryable<VfsFile> LatestScoped(string type, Guid parentId)
    {
        var source = context.VfsFiles.IgnoreQueryFilters();
        return source.LatestOf(source).Where(file => file.Type == type && file.ParentId == parentId);
    }
}
