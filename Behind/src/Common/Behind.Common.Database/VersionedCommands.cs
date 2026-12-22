using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Database;

public abstract class VersionedCommands<TEntity, TDraft>(IModuleContext context) : IVersionedCommands<TDraft>
    where TEntity : class
{
    protected DbContext Database => context.Context;

    protected IModuleContext Module => context;

    protected IQueryable<TEntity> Rows => Database.Set<TEntity>();

    protected abstract TEntity Build(TDraft draft);

    protected virtual void Stamp(TEntity entity, TDraft draft)
    {
    }

    protected virtual bool ClearTrackerOnVersionConflict => true;

    protected virtual Task<Option<string>> Validate(
        Guid key,
        TDraft draft,
        CancellationToken cancellationToken) =>
        Task.FromResult<Option<string>>(None);

    protected virtual Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    protected virtual Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(true);

    protected virtual Task<bool> CanRestore(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(true);

    protected virtual Task Saved(VersionedKey<Guid> id, TDraft draft, CancellationToken cancellationToken) =>
        Task.CompletedTask;

    public virtual Task<VersionedSaveResult> Create(TDraft draft, CancellationToken cancellationToken = default) =>
        AddVersion(Guid.CreateVersion7(), 0, draft, cancellationToken);

    public async Task<VersionedSaveResult> Update(
        Guid key,
        TDraft draft,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = Database.Database.CurrentTransaction is null
            ? await Database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        var latest = await Rows.LatestVersionAsync(key, cancellationToken);

        var result = latest == 0
            ? new VersionedSaveResult.NotFound()
            : await AddVersion(key, latest, draft, cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    public async Task<VersionedSaveResult> Update(
        Guid key,
        long expectedVersion,
        TDraft draft,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = Database.Database.CurrentTransaction is null
            ? await Database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        var latest = await Rows.LatestVersionAsync(key, cancellationToken);

        var result = latest switch
        {
            0 => new VersionedSaveResult.NotFound(),
            _ when latest != expectedVersion => new VersionedSaveResult.VersionConflict(),
            _ => await AddVersion(key, expectedVersion, draft, cancellationToken)
        };
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    public async Task<bool> Delete(Guid key, CancellationToken cancellationToken = default)
    {
        await using var transaction = Database.Database.CurrentTransaction is null
            ? await Database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        if (!await CanDelete(key, cancellationToken))
        {
            return false;
        }

        var deleted = await Database.MarkSoftDeletedAsync(Rows.OfKey(key), cancellationToken);

        await Database.SaveChangesAsync(cancellationToken);

        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return deleted > 0;
    }

    public virtual async Task<bool> Restore(Guid key, CancellationToken cancellationToken = default)
    {
        if (!await CanRestore(key, cancellationToken))
        {
            return false;
        }

        var restored = await Database.MarkRestoredAsync(Rows.OfKey(key), cancellationToken);

        await Database.SaveChangesAsync(cancellationToken);

        return restored > 0;
    }

    public virtual async Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default)
    {
        if (!await Database.HasDeletedRowsAsync(Rows.OfKey(key), cancellationToken))
        {
            return HardDeleteResult.NotFound;
        }

        if (await IsReferenced(key, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }

        await Database.MarkHardDeletedAsync(Rows.OfKey(key), cancellationToken);

        try
        {
            await Database.SaveChangesAsync(cancellationToken);

            return HardDeleteResult.Deleted;
        }
        catch (DbUpdateException)
        {
            Database.ChangeTracker.Clear();

            return HardDeleteResult.Rejected;
        }
    }

    public async Task<bool> Ensure(Guid key, TDraft draft, CancellationToken cancellationToken = default) =>
        !await ExistsInAnyState(key, cancellationToken)
        && await AddVersion(key, 0, draft, cancellationToken) is VersionedSaveResult.Saved;

    private async Task<bool> ExistsInAnyState(Guid key, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted();

        return await Rows.OfKey(key).AnyAsync(cancellationToken);
    }

    private async Task<VersionedSaveResult> AddVersion(
        Guid key,
        long previousVersion,
        TDraft draft,
        CancellationToken cancellationToken) =>
        await (await Validate(key, draft, cancellationToken)).Match(
            () => Persist(key, previousVersion, draft, cancellationToken),
            reason => Task.FromResult<VersionedSaveResult>(new VersionedSaveResult.Rejected(reason)));

    private async Task<VersionedSaveResult> Persist(
        Guid key,
        long previousVersion,
        TDraft draft,
        CancellationToken cancellationToken)
    {
        await using var transaction = Database.Database.CurrentTransaction is null
            ? await Database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        var id = new VersionedKey<Guid>(key, previousVersion + 1);
        var entity = Build(draft);

        await Database.Set<TEntity>().AddAsync(entity, cancellationToken);
        Database.Entry(entity).StampVersionedKey(id.Key, id.Version);
        Stamp(entity, draft);
        if (Database is IContentLocaleStore { ContentLocaleSpecified: true } locales)
        {
            await locales.StageContentLocale(typeof(TEntity).Name, key, locales.SelectedContentLocale, cancellationToken);
        }

        try
        {
            await Database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            if (ClearTrackerOnVersionConflict)
            {
                Database.ChangeTracker.Clear();
            }

            return new VersionedSaveResult.VersionConflict();
        }

        await Saved(id, draft, cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new VersionedSaveResult.Saved(id);
    }
}
