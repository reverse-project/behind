using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.Database;

public sealed class OperatorAuditLabelSource(IOperatorContext context) : IAuditLabelSource
{
    public async Task<IReadOnlyList<AuditLabel>> LabelsAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        var graphs = (await context.OperatorGraphs.OfKeys(ids).ToKeyedAsync(cancellationToken)).Latest().ToList();
        var runs = (await context.OperatorRuns.OfKeys(ids).ToKeyedAsync(cancellationToken)).Latest().ToList();
        var graphIds = runs.Select(row => row.Entity.State.GraphId).ToHashSet();
        var graphKeys = graphIds.Select(id => id.Key).ToList();
        var definitions = await context.OperatorGraphs.OfKeys(graphKeys).ToListAsync(cancellationToken);
        var names = definitions.Where(record => graphIds.Contains(record.Id))
            .ToDictionary(record => record.Id, record => record.Document.Graph.Name);
        return graphs.Select(row => new AuditLabel(row.Key, row.Entity.Document.Graph.Name))
            .Concat(runs.Select(row => new AuditLabel(row.Key, $"Run of {names[row.Entity.State.GraphId]}")))
            .ToList();
    }
}
