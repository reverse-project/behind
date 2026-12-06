using System.Text.Json;
using System.Data;
using System.Data.Common;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Database.Commands;

public sealed class OperatorGraphCommands(IOperatorContext context, IModuleFiles files)
    : OperatorRevisionCommands<OperatorGraphRecord>(context, "OperatorGraphs")
{
    public const string ActiveEntityType = "OperatorGraph";

    public Task<VersionedSaveResult> Save(
        OperatorGraphMapDocument document, long expectedVersion, CancellationToken cancellationToken = default)
    {
        if (document is null || document.Graph is null || document.Graph.Id is null
            || (expectedVersion == 0 && document.Graph.Id.Version != 1))
        {
            return Task.FromResult<VersionedSaveResult>(new VersionedSaveResult.Rejected("operator.database.invalidRevision"));
        }
        return SaveRevision(new OperatorGraphRecord(document), document.Graph.Id, expectedVersion, cancellationToken);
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
            if (!await Context.InDeletionState(Context.OperatorGraphs, DeletionState.Active)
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
        if (Context.Context.Database.CurrentTransaction is { } current
            && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Operator graph permanent deletion requires a serializable transaction.");
        }

        await using var transaction = Context.Context.Database.CurrentTransaction is null
            ? await Context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            var result = await base.HardDelete(key, cancellationToken);
            if (result == HardDeleteResult.Deleted)
            {
                await files.DeleteScoped(OperatorFileTypes.GraphFiles, key, cancellationToken);
                await Context.Context.ClearActiveVersionAsync(ActiveEntityType, key.ToString(), cancellationToken);
                await Context.Context.SaveChangesAsync(cancellationToken);
                if (transaction is not null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }
            }
            return result;
        }
        catch (Exception exception) when (
            transaction is not null
            && (exception is DbException { SqlState: "40001" }
                || exception is DbUpdateException { InnerException: DbException { SqlState: "40001" } }))
        {
            Context.Context.ChangeTracker.Clear();
            return HardDeleteResult.Rejected;
        }
    }

    protected override async Task<Option<string>> Prepare(OperatorGraphRecord record, CancellationToken cancellationToken)
    {
        try
        {
            OperatorGraphValueConverter.Serialize(record.Content);
            foreach (var child in record.Content.Graph.Subgraphs)
            {
                if (child.ChildGraphId.Key == record.Id.Key
                    || !await Context.InDeletionState(Context.OperatorGraphs, DeletionState.Active)
                        .OfVersion(child.ChildGraphId).AnyAsync(cancellationToken))
                {
                    return Some("operator.database.invalidChildRevision");
                }
            }
        }
        catch (JsonException)
        {
            return Some("operator.database.invalidGraph");
        }
        return None;
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = Context.SoftDelete.IncludeDeleted();
        if (await Context.OperatorRuns.AnyAsync(
                record => EF.Property<Guid>(record, "GraphKey") == key, cancellationToken))
        {
            return true;
        }
        var graphs = await Context.OperatorGraphs.ToListAsync(cancellationToken);
        return graphs.Any(record => record.Content.Graph.Subgraphs.Any(child => child.ChildGraphId.Key == key));
    }
}
