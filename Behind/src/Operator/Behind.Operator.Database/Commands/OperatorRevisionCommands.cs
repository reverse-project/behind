using System.Data;
using System.Data.Common;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Database.Commands;

public abstract class OperatorRevisionCommands<TEntity>(IOperatorContext context, string table)
    where TEntity : class
{
    protected IOperatorContext Context => context;

    protected virtual Task<Option<string>> Prepare(TEntity record, CancellationToken cancellationToken) =>
        Task.FromResult<Option<string>>(None);

    protected virtual void Stamp(TEntity record)
    {
    }

    protected async Task<VersionedSaveResult> SaveRevision(
        TEntity record, VersionedKey<Guid> id, long expectedVersion, CancellationToken cancellationToken)
    {
        if (id.Key == Guid.Empty || id.Version < 1 || expectedVersion < 0
            || (expectedVersion > 0 && (expectedVersion == long.MaxValue || id.Version != expectedVersion + 1)))
        {
            return new VersionedSaveResult.Rejected("operator.database.invalidRevision");
        }

        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            var rows = context.Context.Set<TEntity>().OfKey(id.Key);
            long latest;
            bool active;
            using (context.SoftDelete.IncludeDeleted())
            {
                latest = await rows.LatestVersionAsync(id.Key, cancellationToken);
                active = latest > 0 && await context.InDeletionState(rows, DeletionState.Active).AnyAsync(cancellationToken);
            }
            if (latest == 0 && expectedVersion > 0)
            {
                return new VersionedSaveResult.NotFound();
            }
            if (latest != expectedVersion)
            {
                return new VersionedSaveResult.VersionConflict();
            }
            if (latest > 0 && !active)
            {
                return new VersionedSaveResult.NotFound();
            }

            var rejection = await Prepare(record, cancellationToken);
            if (rejection.Match(() => false, _ => true))
            {
                return rejection.Match<VersionedSaveResult>(
                    () => throw new InvalidOperationException("A rejection reason is required."),
                    reason => new VersionedSaveResult.Rejected(reason));
            }
            await context.Context.Set<TEntity>().AddAsync(record, cancellationToken);
            context.Context.Entry(record).StampVersionedKey(id.Key, id.Version);
            Stamp(record);
            await context.Context.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return new VersionedSaveResult.Saved(id);
        }
        catch (Exception exception) when (
            UniqueConstraintViolation.Matches(exception, $"PK_{table}", $"{table}.Key, {table}.Version")
            || UniqueConstraintViolation.Matches(exception, "PK_OperatorGraphs", "OperatorGraphs.Key, OperatorGraphs.Version")
            || exception is DbException { SqlState: "40001" }
            || exception is DbUpdateException { InnerException: DbException { SqlState: "40001" } })
        {
            context.Context.ChangeTracker.Clear();
            return new VersionedSaveResult.VersionConflict();
        }
    }

    public Task<bool> Delete(Guid key, CancellationToken cancellationToken = default) =>
        new Lifecycle(context, this).Delete(key, cancellationToken);

    public Task<bool> Restore(Guid key, CancellationToken cancellationToken = default) =>
        new Lifecycle(context, this).Restore(key, cancellationToken);

    public Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default) =>
        new Lifecycle(context, this).HardDelete(key, cancellationToken);

    protected virtual Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    private sealed class Lifecycle(IOperatorContext context, OperatorRevisionCommands<TEntity> owner)
        : VersionedCommands<TEntity, TEntity>(context)
    {
        protected override TEntity Build(TEntity draft) => draft;

        protected override Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
            owner.IsReferenced(key, cancellationToken);
    }
}
