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
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
        var latest = await Rows.LatestVersionAsync(key, cancellationToken);

        var result = latest == 0
            ? new VersionedSaveResult.NotFound()
            : await AddVersion(key, latest, draft, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<VersionedSaveResult> Update(
        Guid key,
        long expectedVersion,
        TDraft draft,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
        var latest = await Rows.LatestVersionAsync(key, cancellationToken);

        var result = latest switch
        {
            0 => new VersionedSaveResult.NotFound(),
            _ when latest != expectedVersion => new VersionedSaveResult.VersionConflict(),
            _ => await AddVersion(key, expectedVersion, draft, cancellationToken)
        };
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<bool> Delete(Guid key, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
        if (!await CanDelete(key, cancellationToken))
        {
            return false;
        }

        var deleted = await Database.MarkSoftDeletedAsync(Rows.OfKey(key), cancellationToken);

        await Database.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return deleted > 0;
    }

    public virtual async Task<bool> Restore(Guid key, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
        if (!await CanRestore(key, cancellationToken))
        {
            return false;
        }

        var restored = await Database.MarkRestoredAsync(Rows.OfKey(key), cancellationToken);

        await Database.SaveChangesAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return restored > 0;
    }

    public virtual async Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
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

            await transaction.CommitAsync(cancellationToken);
            return HardDeleteResult.Deleted;
        }
        catch (DbUpdateException)
        {
            Database.ChangeTracker.Clear();

            return HardDeleteResult.Rejected;
        }
    }

    public async Task<VersionedLifecycleResult> DeleteObserved(
        Guid key,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        await MutateObservedLifecycle(
            key,
            expectedVersion,
            expectedLifecycleToken,
            DeletionState.Active,
            async () =>
            {
                if (!await CanDelete(key, cancellationToken))
                {
                    return VersionedLifecycleResult.Rejected;
                }

                return await Delete(key, cancellationToken)
                    ? VersionedLifecycleResult.Applied
                    : VersionedLifecycleResult.NotFound;
            },
            cancellationToken,
            saveAfterMutation: false);

    public virtual async Task<VersionedLifecycleResult> RestoreObserved(
        Guid key,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        await MutateObservedLifecycle(
            key,
            expectedVersion,
            expectedLifecycleToken,
            DeletionState.Deleted,
            async () =>
            {
                if (!await CanRestore(key, cancellationToken))
                {
                    return VersionedLifecycleResult.Rejected;
                }

                return await Restore(key, cancellationToken)
                    ? VersionedLifecycleResult.Applied
                    : VersionedLifecycleResult.NotFound;
            },
            cancellationToken,
            saveAfterMutation: false);

    public virtual async Task<VersionedLifecycleResult> HardDeleteObserved(
        Guid key,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        await MutateObservedLifecycle(
            key,
            expectedVersion,
            expectedLifecycleToken,
            DeletionState.Deleted,
            async () =>
            {
                var result = await HardDelete(key, cancellationToken);
                return result switch
                {
                    HardDeleteResult.Deleted => VersionedLifecycleResult.Applied,
                    HardDeleteResult.NotFound => VersionedLifecycleResult.NotFound,
                    _ => VersionedLifecycleResult.Rejected
                };
            },
            cancellationToken,
            saveAfterMutation: false);

    public async Task<VersionedLifecycleSnapshot?> ObserveLifecycle(
        Guid key,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
        using var includeDeleted = Module.SoftDelete.IncludeDeleted();
        var latestVersion = await Rows.OfKey(key)
            .MaxAsync(row => (long?)EF.Property<long>(row, VersionedColumns.Version), cancellationToken);
        if (latestVersion is null)
        {
            return null;
        }

        var isDeleted = await Module.InDeletionState(Rows, DeletionState.Deleted)
            .OfKey(key)
            .AnyAsync(row => EF.Property<long>(row, VersionedColumns.Version) == latestVersion, cancellationToken);
        var entityName = Database.Model.FindEntityType(typeof(TEntity))?.GetRootType().ClrType.Name
                         ?? typeof(TEntity).Name;
        var lifecycleToken = await Module.LifecycleTokenAsync(
            entityName, $"{key}:{latestVersion}", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedLifecycleSnapshot(latestVersion.Value, isDeleted, lifecycleToken);
    }

    private async Task<VersionedLifecycleResult> MutateObservedLifecycle(
        Guid key,
        long expectedVersion,
        long expectedLifecycleToken,
        DeletionState expectedState,
        Func<Task<VersionedLifecycleResult>> mutation,
        CancellationToken cancellationToken,
        bool saveAfterMutation = true)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
        using var includeDeleted = Module.SoftDelete.IncludeDeleted();
        var latestVersion = await Rows.OfKey(key)
            .MaxAsync(row => (long?)EF.Property<long>(row, VersionedColumns.Version), cancellationToken) ?? 0;
        if (latestVersion == 0)
        {
            return VersionedLifecycleResult.NotFound;
        }
        if (latestVersion != expectedVersion)
        {
            return VersionedLifecycleResult.Conflict;
        }

        var entityName = Database.Model.FindEntityType(typeof(TEntity))?.GetRootType().ClrType.Name
                         ?? typeof(TEntity).Name;
        if (await Module.LifecycleTokenAsync(
                entityName, $"{key}:{latestVersion}", cancellationToken) != expectedLifecycleToken)
        {
            return VersionedLifecycleResult.Conflict;
        }
        if (!await Module.InDeletionState(Rows, expectedState)
                .OfKey(key)
                .AnyAsync(row => EF.Property<long>(row, VersionedColumns.Version) == latestVersion, cancellationToken))
        {
            return VersionedLifecycleResult.NotFound;
        }

        var result = await mutation();
        if (result != VersionedLifecycleResult.Applied)
        {
            return result;
        }

        if (saveAfterMutation)
        {
            await Database.SaveChangesAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return VersionedLifecycleResult.Applied;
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
        await using var transaction = await DatabaseTransactions.BeginSerializable(Module, cancellationToken);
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
        await transaction.CommitAsync(cancellationToken);

        return new VersionedSaveResult.Saved(id);
    }
}
