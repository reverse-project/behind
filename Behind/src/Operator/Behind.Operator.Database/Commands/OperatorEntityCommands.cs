using System.Data;
using System.Data.Common;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Database.Commands;

public sealed class OperatorEntityCommands(IOperatorContext context, IOperatorRunStorage storage)
    : OperatorRevisionCommands<OperatorEntityRecord>(context, "OperatorEntities")
{
    public const string ActiveEntityType = "OperatorEntity";

    public Task<VersionedSaveResult> Save(
        OperatorEntityDocument document, long expectedVersion, CancellationToken cancellationToken = default)
    {
        if (document is null || document.Id is null || (expectedVersion == 0 && document.Id.Version != 1))
        {
            return Task.FromResult<VersionedSaveResult>(new VersionedSaveResult.Rejected("operator.database.invalidRevision"));
        }
        return SaveRevision(new OperatorEntityRecord(document), document.Id, expectedVersion, cancellationToken);
    }

    public async Task<Option<OperatorEntityDocument>> ResolveActive(Guid key, CancellationToken cancellationToken = default)
    {
        var records = await Context.InDeletionState(Context.OperatorEntities, DeletionState.Active)
            .OfKey(key).AsNoTracking().ToListAsync(cancellationToken);
        if (records.Count == 0)
        {
            return None;
        }
        var active = await Context.Context.ActiveVersionsAsync(ActiveEntityType, [key.ToString()], cancellationToken);
        var record = active.TryGetValue(key.ToString(), out var version)
            ? records.SingleOrDefault(item => item.Id.Version == version)
            : records.MaxBy(item => item.Id.Version);
        return record is null ? None : Some(record.Document);
    }

    public async Task<VersionedSaveResult> Activate(
        VersionedKey<Guid> id, CancellationToken cancellationToken = default)
    {
        if (id.Key == Guid.Empty || id.Version < 1)
        {
            return new VersionedSaveResult.Rejected("operator.database.invalidRevision");
        }

        await using var transaction = Context.Context.Database.CurrentTransaction is null
            ? await Context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            if (!await Context.InDeletionState(Context.OperatorEntities, DeletionState.Active)
                    .OfVersion(id).AnyAsync(cancellationToken))
            {
                return new VersionedSaveResult.NotFound();
            }
            await Context.Context.SetActiveVersionAsync(ActiveEntityType, id.Key.ToString(), id.Version, cancellationToken);
            await Context.Context.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return new VersionedSaveResult.Saved(id);
        }
        catch (Exception exception) when (
            UniqueConstraintViolation.Matches(exception, "PK_ActiveVersions", "ActiveVersions.EntityType, ActiveVersions.EntityKey")
            || exception is DbException { SqlState: "40001" }
            || exception is DbUpdateException { InnerException: DbException { SqlState: "40001" } })
        {
            Context.Context.ChangeTracker.Clear();
            return new VersionedSaveResult.VersionConflict();
        }
    }

    public new async Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default)
    {
        await using var transaction = Context.Context.Database.CurrentTransaction is null
            ? await Context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var result = await base.HardDelete(key, cancellationToken);
        if (result == HardDeleteResult.Deleted)
        {
            var secret = await Context.Context.Set<OperatorSecretRecord>()
                .SingleOrDefaultAsync(item => item.Id == key, cancellationToken);
            if (secret is not null)
            {
                Context.Context.Set<OperatorSecretRecord>().Remove(secret);
            }
            var dataKey = await Context.OperatorDataKeys.SingleOrDefaultAsync(item => item.ModelKey == key, cancellationToken);
            if (dataKey is not null)
            {
                Context.OperatorDataKeys.Remove(dataKey);
            }
            await Context.Context.ClearActiveVersionAsync(ActiveEntityType, key.ToString(), cancellationToken);
            await Context.Context.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
        }
        return result;
    }

    protected override Task<Option<string>> Prepare(OperatorEntityRecord record, CancellationToken cancellationToken)
    {
        try
        {
            OperatorEntityValueConverter.Serialize(record.Document);
            return Task.FromResult<Option<string>>(None);
        }
        catch (JsonException)
        {
            return Task.FromResult<Option<string>>(Some("operator.database.invalidEntity"));
        }
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = Context.SoftDelete.IncludeDeleted();
        if (await Context.Context.Set<OperatorConnectionRecord>()
                .AnyAsync(item => item.SecretId == key || item.PassphraseSecretId == key, cancellationToken))
        {
            return true;
        }
        if (await Context.OperatorDataRecords.AnyAsync(record => record.ModelKey == key, cancellationToken))
        {
            return true;
        }
        var graphs = await Context.OperatorGraphs.AsNoTracking().ToListAsync(cancellationToken);
        if (graphs.Any(record => record.Content.Graph.Nodes.Any(item => item.EntityId == key)
                || record.Content.Graph.Fixtures.Any(item => item.EntityId == key)
                || record.Content.Graph.Inputs.Any(item => item.EntityId == key)
                || record.Content.Graph.Outputs.Any(item => item.EntityId == key)
                || record.Content.Graph.Triggers.Any(item => item.EntityId == key)))
        {
            return true;
        }
        var runs = await Context.OperatorRuns.AsNoTracking().Select(record => new
        {
            record.State,
            Key = EF.Property<Guid>(record, "Key"),
            Version = EF.Property<long>(record, "Version"),
            GraphKey = EF.Property<Guid>(record, "GraphKey"),
            GraphVersion = EF.Property<long>(record, "GraphVersion")
        }).ToListAsync(cancellationToken);
        return runs.Any(record => storage.Read(record.State,
                new VersionedKey<Guid>(record.Key, record.Version),
                new VersionedKey<Guid>(record.GraphKey, record.GraphVersion))
            .EntityRevisions.Any(id => id.Key == key));
    }
}
