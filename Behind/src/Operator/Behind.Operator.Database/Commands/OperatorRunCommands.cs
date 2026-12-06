using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Text.Json.Nodes;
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

public sealed class OperatorRunCommands(IOperatorContext context, IOperatorRunStorage storage, IModuleFiles files)
    : OperatorRevisionCommands<OperatorRunRecord>(context, "OperatorRuns")
{
    public Task<VersionedSaveResult> Save(
        OperatorRun state, long expectedVersion, CancellationToken cancellationToken = default)
    {
        if (state.Id.Key == Guid.Empty || state.Id.Version < 1 || state.GraphId.Key == Guid.Empty || state.GraphId.Version < 1)
        {
            return Task.FromResult<VersionedSaveResult>(new VersionedSaveResult.Rejected("operator.database.invalidRun"));
        }
        return SaveRevision(new OperatorRunRecord(storage.Protect(state)) { PendingRun = state },
            state.Id, expectedVersion, cancellationToken);
    }

    public new async Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default)
    {
        if (Context.Context.Database.CurrentTransaction is { } current
            && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Operator run permanent deletion requires a serializable transaction.");
        }

        await using var transaction = Context.Context.Database.CurrentTransaction is null
            ? await Context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        try
        {
            var result = await base.HardDelete(key, cancellationToken);
            if (result == HardDeleteResult.Deleted)
            {
                await files.DeleteScoped(OperatorFileTypes.RunFiles, key, cancellationToken);
            }
            if (result == HardDeleteResult.Deleted && transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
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

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = Context.SoftDelete.IncludeDeleted();
        var rows = await Context.OperatorRuns.AsNoTracking().Select(record => new
        {
            record.State,
            Key = EF.Property<Guid>(record, "Key"),
            Version = EF.Property<long>(record, "Version"),
            GraphKey = EF.Property<Guid>(record, "GraphKey"),
            GraphVersion = EF.Property<long>(record, "GraphVersion")
        }).ToListAsync(cancellationToken);
        return rows.Where(row => row.Key != key).Any(row => storage.Read(row.State,
            new VersionedKey<Guid>(row.Key, row.Version),
            new VersionedKey<Guid>(row.GraphKey, row.GraphVersion)).Scope?.RootRunId == key);
    }

    protected override async Task<Option<string>> Prepare(OperatorRunRecord record, CancellationToken cancellationToken)
    {
        var state = record.PendingRun.Match(
            () => throw new InvalidOperationException("A pending run is required."), value => value);
        if (state.GraphId.Key == Guid.Empty || state.GraphId.Version < 1
            || state.Context.IdentityId == Guid.Empty || string.IsNullOrWhiteSpace(state.Context.CorrelationId)
            || !Enum.IsDefined(state.Context.Trigger) || !Enum.IsDefined(state.Stage) || !Enum.IsDefined(state.Status)
            || state.Context.Clock.Offset != TimeSpan.Zero || state.Outcomes.IsDefault
            || state.EntityRevisions.IsDefault
            || state.EntityRevisions.Any(id => id.Key == Guid.Empty || id.Version < 1)
            || state.EntityRevisions.Select(id => id.Key).Distinct().Count() != state.EntityRevisions.Length
            || state.Scope is { } scopeMetadata && (scopeMetadata.RootRunId == Guid.Empty || scopeMetadata.RootRunId == state.Id.Key
                || scopeMetadata.InvocationPath.IsDefaultOrEmpty || scopeMetadata.InvocationPath.Any(id => id == Guid.Empty)))
        {
            return Some("operator.database.invalidRun");
        }
        using var scope = Context.SoftDelete.IncludeDeleted();
        var graph = await Context.OperatorGraphs.OfVersion(state.GraphId).SingleOrDefaultAsync(cancellationToken);
        if (graph is null)
        {
            return Some("operator.database.missingGraphRevision");
        }
        if (state.Scope is { } childScope && !await MatchesScope(state, childScope, cancellationToken))
        {
            return Some("operator.database.invalidRunScope");
        }
        var classificationEnabled = graph.Content.Graph.Classification.Match(() => false, _ => true);
        if (state.ClassificationEnabled != classificationEnabled)
        {
            return Some("operator.database.invalidRun");
        }
        var previous = await Context.OperatorRuns.OfKey(state.Id.Key)
            .OrderByDescending(row => EF.Property<long>(row, VersionedColumns.Version))
            .FirstOrDefaultAsync(cancellationToken);
        if (previous is not null)
        {
            var previousState = Read(previous);
            if (previousState.GraphId != state.GraphId || previousState.Context != state.Context)
            {
                return Some("operator.database.changedRunIdentity");
            }
            var prefix = state with
            {
                Id = previousState.Id,
                Stage = previousState.Stage,
                Status = previousState.Status,
                Outcomes = state.Outcomes.Take(previousState.Outcomes.Length).ToImmutableArray(),
                Outputs = previousState.Outputs,
                Classification = previousState.Classification,
                Diagnostic = previousState.Diagnostic
            };
            if (previousState.Status != OperatorRunStatus.Running || state.Stage < previousState.Stage
                || !JsonNode.DeepEquals(JsonNode.Parse(OperatorRunValueConverter.Serialize(previousState)),
                    JsonNode.Parse(OperatorRunValueConverter.Serialize(prefix))))
            {
                return Some("operator.database.invalidRunTransition");
            }
        }
        OperatorRunValueConverter.Serialize(state);
        return None;
    }

    protected override void Stamp(OperatorRunRecord record)
    {
        var entry = Context.Context.Entry(record);
        var run = record.PendingRun.Match(
            () => throw new InvalidOperationException("A pending run is required."), value => value);
        entry.Property("GraphKey").CurrentValue = run.GraphId.Key;
        entry.Property("GraphVersion").CurrentValue = run.GraphId.Version;
    }

    private OperatorRun Read(OperatorRunRecord record)
    {
        var entry = Context.Context.Entry(record);
        return storage.Read(record.State, entry.VersionedId,
            new VersionedKey<Guid>((Guid)entry.Property("GraphKey").CurrentValue!,
                (long)entry.Property("GraphVersion").CurrentValue!));
    }

    private async Task<bool> MatchesScope(
        OperatorRun state, OperatorRunScope scope, CancellationToken cancellationToken)
    {
        var rootRecord = await Context.InDeletionState(Context.OperatorRuns, DeletionState.Active).OfKey(scope.RootRunId)
            .OrderByDescending(row => EF.Property<long>(row, VersionedColumns.Version))
            .FirstOrDefaultAsync(cancellationToken);
        if (rootRecord is null)
        {
            return false;
        }
        var root = Read(rootRecord);
        if (root.Scope is not null || root.Context != state.Context
            || !root.EntityRevisions.SequenceEqual(state.EntityRevisions))
        {
            return false;
        }
        var graphId = root.GraphId;
        foreach (var invocationId in scope.InvocationPath)
        {
            var graph = await Context.OperatorGraphs.OfVersion(graphId).AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);
            if (graph is null)
            {
                return false;
            }
            var subgraphs = graph.Content.Graph.Subgraphs;
            var invocation = subgraphs.SingleOrDefault(item => item.Id == invocationId);
            if (invocation is null)
            {
                return false;
            }
            graphId = invocation.ChildGraphId;
        }
        return graphId == state.GraphId;
    }
}
