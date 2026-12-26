using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Storage;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database.Commands;

public sealed class VfsCommands(AbstractCoreContext context, IContentStore store) : IVfsCommands
{
    private sealed record Move(VfsFileVersion From, VfsFileVersion To);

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

        context.AddVfsFile(file);
        var entry = context.Entry(file);
        entry.StampVersionedKey(key, VersionedColumns.FirstVersion);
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
            .Where(file => file.ParentId.IsNone())
            .Select(file => new Move(
                file,
                file with
                {
                    Id = file.Id.Key.AtVersion(file.Id.Version + 1),
                    File = file.File with { Type = type },
                    ParentId = Some(parentId)
                }))
            .ToList();

        foreach (var move in moves)
        {
            await store.Copy(move.From.StorageKey, move.To.StorageKey, cancellationToken);
        }

        foreach (var move in moves)
        {
            context.AddVfsFile(move.To.File, move.To.ParentId);
            var entry = context.Entry(move.To.File);
            entry.StampVersionedKey(move.To.Id.Key, move.To.Id.Version);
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

    public async Task<bool> DeleteUnscopedFile(
        string type, Guid key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        if (key == Guid.Empty)
        {
            throw new ArgumentException("An unscoped VFS file key is required.", nameof(key));
        }
        if (context.Database.CurrentTransaction is { } current
            && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Unscoped VFS deletion requires a serializable transaction.");
        }

        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        await VfsFileLock.Acquire(context, key, cancellationToken);
        var source = context.VfsFiles.IgnoreQueryFilters();
        var matches = await source.LatestOf(source).OfKey(key)
            .AnyAsync(file => file.Type == type
                              && EF.Property<Guid?>(file, VfsFileConfiguration.ParentIdProperty) == null,
                cancellationToken);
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
        return source.LatestOf(source).Where(file => file.Type == type
            && EF.Property<Guid?>(file, VfsFileConfiguration.ParentIdProperty) == parentId);
    }
}
