using System.Collections.Immutable;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Database;

public sealed record OperatorResolvedGraph(
    OperatorGraphDocument Document,
    ImmutableArray<VersionedKey<Guid>> EntityRevisions)
{
    public ImmutableArray<OperatorEntityDocument> Entities { get; init; } = [];
}

public sealed class OperatorGraphMaterializer(IOperatorContext context, OperatorEntityCommands entities)
{
    public async Task<Validation<OperatorResolvedGraph>> Resolve(
        VersionedKey<Guid> id, CancellationToken cancellationToken = default)
    {
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var root = await context.InDeletionState(context.OperatorGraphs, DeletionState.Active)
            .OfVersion(id).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        if (root is null)
        {
            return Invalid<OperatorResolvedGraph>(Error("operator.map.graphUnavailable"));
        }

        var result = await ResolveCore(root, [], cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    public async Task<Validation<OperatorResolvedGraph>> Resolve(
        OperatorGraphMapDocument document, CancellationToken cancellationToken = default,
        IReadOnlyCollection<OperatorEntityDocument>? drafts = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var result = await ResolveCore(new OperatorGraphRecord(document), drafts ?? [], cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    private async Task<Validation<OperatorResolvedGraph>> ResolveCore(
        OperatorGraphRecord root, IReadOnlyCollection<OperatorEntityDocument> drafts, CancellationToken cancellationToken)
    {
        var graphs = new Dictionary<VersionedKey<Guid>, OperatorGraph>();
        var activeEntities = new Dictionary<Guid, OperatorEntityDocument>();
        foreach (var draft in drafts)
        {
            if (draft?.Id is null || draft.Id.Key == Guid.Empty || draft.Id.Version != 1
                || !activeEntities.TryAdd(draft.Id.Key, draft))
            {
                return Invalid<OperatorResolvedGraph>(Error("operator.database.invalidEntity"));
            }
        }
        var errors = new List<Error>();
        using var scope = context.SoftDelete.IncludeDeleted();

        async Task Visit(OperatorGraphRecord record, ImmutableHashSet<Guid> ancestors)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (ancestors.Contains(record.Id.Key))
            {
                errors.Add(Error($"operator.map.recursiveGraph: {record.Id.Key}"));
                return;
            }
            if (graphs.ContainsKey(record.Id))
            {
                return;
            }
            var map = record.Content.Graph;
            var keys = map.Nodes.Select(item => item.EntityId)
                .Concat(map.Fixtures.Select(item => item.EntityId))
                .Concat(map.Inputs.Select(item => item.EntityId))
                .Concat(map.Outputs.Select(item => item.EntityId))
                .Concat(map.Triggers.Select(item => item.EntityId))
                .Distinct();
            foreach (var key in keys)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (activeEntities.ContainsKey(key))
                {
                    continue;
                }
                var entity = await entities.ResolveActive(key, cancellationToken);
                entity.ForEach(value => activeEntities.Add(key, value));
            }

            map.Materialize(activeEntities).Match(
                failures => errors.AddRange(failures),
                Add);
            foreach (var invocation in map.Subgraphs)
            {
                var child = await context.OperatorGraphs.OfVersion(invocation.ChildGraphId)
                    .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
                if (child is null)
                {
                    errors.Add(Error($"operator.map.childUnavailable: {invocation.ChildGraphId}"));
                }
                else
                {
                    await Visit(child, ancestors.Add(record.Id.Key));
                }
            }
        }

        void Add(OperatorGraph graph)
        {
            if (graphs.TryGetValue(graph.Id, out var existing))
            {
                var options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();
                if (!JsonNode.DeepEquals(JsonSerializer.SerializeToNode(existing, options), JsonSerializer.SerializeToNode(graph, options)))
                {
                    errors.Add(Error($"operator.map.conflictingGraph: {graph.Id}"));
                }
                return;
            }
            graphs.Add(graph.Id, graph);
        }

        await Visit(root, []);
        if (errors.Count != 0 || !graphs.TryGetValue(root.Id, out var rootGraph))
        {
            return Invalid<OperatorResolvedGraph>(errors.Count == 0
                ? [Error("operator.map.graphUnavailable")]
                : errors.ToImmutableArray());
        }
        return OperatorGraphDocument.Create(rootGraph, graphs.Values)
            .Map(document => new OperatorResolvedGraph(document,
                activeEntities.Values.Select(entity => entity.Id).OrderBy(value => value.Key).ToImmutableArray())
            {
                Entities = activeEntities.Values.OrderBy(entity => entity.Id.Key).ToImmutableArray()
            });
    }
}
