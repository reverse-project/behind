using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Database;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Database.Commands;

public sealed class OperatorGraphCommands(IOperatorContext context)
    : OperatorRevisionCommands<OperatorGraphRecord>(context, "OperatorGraphs")
{
    public Task<VersionedSaveResult> Save(
        OperatorGraphDocument document, long expectedVersion, CancellationToken cancellationToken = default) =>
        SaveRevision(new OperatorGraphRecord(document), document.Graph.Id, expectedVersion, cancellationToken);

    protected override async Task<Option<string>> Prepare(OperatorGraphRecord record, CancellationToken cancellationToken)
    {
        var children = new List<OperatorGraphRecord>();
        try
        {
            OperatorGraphValueConverter.Serialize(record.Document);
            using var scope = Context.SoftDelete.IncludeDeleted();
            foreach (var child in record.Document.ChildGraphs)
            {
                if (child.Id.Key == Guid.Empty || child.Id.Version < 1)
                {
                    return Some("operator.database.invalidChildRevision");
                }
                var document = OperatorGraphDocument.Create(child, record.Document.ChildGraphs)
                    .Match(errors => throw new JsonException(string.Join("; ", errors)), value => value);
                var existing = await Context.OperatorGraphs.OfVersion(child.Id).SingleOrDefaultAsync(cancellationToken);
                if (existing is not null && !JsonNode.DeepEquals(
                        JsonNode.Parse(OperatorGraphValueConverter.Serialize(existing.Document)),
                        JsonNode.Parse(OperatorGraphValueConverter.Serialize(document))))
                {
                    return Some("operator.database.conflictingChildRevision");
                }
                if (existing is null)
                {
                    if (await Context.InDeletionState(Context.OperatorGraphs.OfKey(child.Id.Key), DeletionState.Deleted)
                            .AnyAsync(cancellationToken))
                    {
                        return Some("operator.database.deletedChildGraph");
                    }
                    children.Add(new OperatorGraphRecord(document));
                }
            }
        }
        catch (JsonException)
        {
            return Some("operator.database.invalidGraph");
        }
        foreach (var child in children)
        {
            await Context.OperatorGraphs.AddAsync(child, cancellationToken);
            Context.Context.Entry(child).StampVersionedKey(child.Id.Key, child.Id.Version);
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
        return graphs.Any(record => record.Document.ChildGraphs.Any(child => child.Id.Key == key));
    }
}
