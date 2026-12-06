using System.Collections.Immutable;
using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.WebApi;

public sealed record OperatorDataItem(Guid Id, long Version, long ModelVersion);
public sealed record OperatorDataPage(long Total, int Page, long PageCount, int PageSize, IReadOnlyList<OperatorDataItem> Items);
public enum OperatorDataDeletionOperation { Delete, Restore, HardDelete }

public interface IOperatorDataManagement
{
    Task<OperatorDataPage?> List(Guid model, int? page, int? pageSize, DeletionState state, CancellationToken cancellationToken);
    Task<IReadOnlyList<OperatorDataItem>?> History(Guid model, Guid id, CancellationToken cancellationToken);
    Task<OperatorDataReadResult> Get(Guid model, VersionedKey<Guid> id, CancellationToken cancellationToken);
    Task<OperatorDataSaveResult> Save(VersionedKey<Guid> model, ImmutableDictionary<string, OperatorValue> values,
        long expectedVersion, Guid? expectedKey, CancellationToken cancellationToken);
    Task<HardDeleteResult> Delete(Guid model, Guid id, OperatorDataDeletionOperation operation, CancellationToken cancellationToken);
}

public sealed class OperatorDataManagement(IOperatorContext context, OperatorDataCommands commands) : IOperatorDataManagement
{
    public async Task<OperatorDataPage?> List(
        Guid model, int? page, int? pageSize, DeletionState state, CancellationToken cancellationToken)
    {
        using var deleted = state == DeletionState.Deleted ? context.SoftDelete.IncludeDeleted() : null;
        if (!await ModelAvailable(model, cancellationToken))
        {
            return null;
        }
        var query = context.InDeletionState(context.OperatorDataRecords, state)
            .Where(item => item.ModelKey == model).LatestOf(context.OperatorDataRecords);
        var total = await query.LongCountAsync(cancellationToken);
        var flipper = Flipper.Create(page, pageSize, ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize);
        var rows = await flipper.Apply(query.OrderBy(item => EF.Property<Guid>(item, "Key")))
            .Select(item => new OperatorDataItem(EF.Property<Guid>(item, "Key"),
                EF.Property<long>(item, "Version"), item.ModelVersion)).ToListAsync(cancellationToken);
        return new OperatorDataPage(total, flipper.Index, flipper.PageCount(total), flipper.Size, rows);
    }

    public async Task<IReadOnlyList<OperatorDataItem>?> History(Guid model, Guid id, CancellationToken cancellationToken)
    {
        if (!await ModelAvailable(model, cancellationToken))
        {
            return null;
        }
        var records = await context.InDeletionState(context.OperatorDataRecords, DeletionState.Active)
            .OfKey(id).Where(item => item.ModelKey == model)
            .OrderByDescending(item => EF.Property<long>(item, "Version"))
            .Select(item => new OperatorDataItem(EF.Property<Guid>(item, "Key"),
                EF.Property<long>(item, "Version"), item.ModelVersion)).ToListAsync(cancellationToken);
        return records.Count == 0 ? null : records;
    }

    public async Task<OperatorDataReadResult> Get(
        Guid model, VersionedKey<Guid> id, CancellationToken cancellationToken)
    {
        if (!await ModelAvailable(model, cancellationToken)
            || !await context.InDeletionState(context.OperatorDataRecords, DeletionState.Active)
                .OfVersion(id).AnyAsync(item => item.ModelKey == model, cancellationToken))
        {
            return new OperatorDataReadResult.NotFound();
        }
        return await commands.Get(id, cancellationToken);
    }

    public Task<OperatorDataSaveResult> Save(VersionedKey<Guid> model, ImmutableDictionary<string, OperatorValue> values,
        long expectedVersion, Guid? expectedKey, CancellationToken cancellationToken) =>
        commands.Save(model, values, cancellationToken, expectedVersion, expectedKey);

    public async Task<HardDeleteResult> Delete(Guid model, Guid id, OperatorDataDeletionOperation operation, CancellationToken cancellationToken)
    {
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        bool exists;
        using (context.SoftDelete.IncludeDeleted())
        {
            exists = await context.OperatorDataRecords.OfKey(id).AnyAsync(item => item.ModelKey == model, cancellationToken);
        }
        if (!exists)
        {
            return HardDeleteResult.NotFound;
        }
        var result = operation switch
        {
            OperatorDataDeletionOperation.Delete => await commands.Delete(id, cancellationToken) ? HardDeleteResult.Deleted : HardDeleteResult.NotFound,
            OperatorDataDeletionOperation.Restore => await commands.Restore(id, cancellationToken) ? HardDeleteResult.Deleted : HardDeleteResult.NotFound,
            OperatorDataDeletionOperation.HardDelete => await commands.HardDelete(id, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        if (result == HardDeleteResult.Deleted && transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    private async Task<bool> ModelAvailable(Guid model, CancellationToken cancellationToken)
    {
        var records = await context.InDeletionState(context.OperatorEntities, DeletionState.Active)
            .OfKey(model).AsNoTracking().ToListAsync(cancellationToken);
        return records.Any(item => item.Document.Definition is OperatorDataModelDefinition);
    }
}
