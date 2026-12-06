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
        var entities = (await context.OperatorEntities.OfKeys(ids).ToKeyedAsync(cancellationToken)).Latest().ToList();
        var runs = (await context.OperatorRuns.OfKeys(ids).Select(row => new
        {
            Key = EF.Property<Guid>(row, "Key"),
            Version = EF.Property<long>(row, "Version"),
            GraphKey = EF.Property<Guid>(row, "GraphKey"),
            GraphVersion = EF.Property<long>(row, "GraphVersion")
        }).ToListAsync(cancellationToken))
            .GroupBy(row => row.Key).Select(group => group.MaxBy(row => row.Version)!).ToList();
        var graphIds = runs.Select(row => new Behind.Common.VersionedKey<Guid>(row.GraphKey, row.GraphVersion)).ToHashSet();
        var graphKeys = graphIds.Select(id => id.Key).ToList();
        var definitions = await context.OperatorGraphs.OfKeys(graphKeys).ToListAsync(cancellationToken);
        var names = definitions.Where(record => graphIds.Contains(record.Id))
            .ToDictionary(record => record.Id, record => record.Content.Graph.Name);
        var records = (await context.OperatorDataRecords.OfKeys(ids).Select(row => new
        {
            Key = EF.Property<Guid>(row, "Key"),
            Version = EF.Property<long>(row, "Version"),
            row.ModelKey,
            row.ModelVersion
        }).ToListAsync(cancellationToken))
            .GroupBy(row => row.Key).Select(group => group.MaxBy(row => row.Version)!).ToList();
        var modelIds = records.Select(row => new Behind.Common.VersionedKey<Guid>(row.ModelKey, row.ModelVersion)).ToHashSet();
        var modelKeys = modelIds.Select(id => id.Key).ToList();
        var models = await context.OperatorEntities.OfKeys(modelKeys).ToListAsync(cancellationToken);
        var modelNames = models.Where(record => modelIds.Contains(record.Id))
            .ToDictionary(record => record.Id, record => record.Document.Name);
        return graphs.Select(row => new AuditLabel(row.Key, row.Entity.Content.Graph.Name))
            .Concat(entities.Select(row => new AuditLabel(row.Key, row.Entity.Document.Name)))
            .Concat(runs.Select(row => new AuditLabel(row.Key,
                $"Run of {names[new Behind.Common.VersionedKey<Guid>(row.GraphKey, row.GraphVersion)]}")))
            .Concat(records.Select(row => new AuditLabel(row.Key,
                $"Data of {modelNames[new Behind.Common.VersionedKey<Guid>(row.ModelKey, row.ModelVersion)]}")))
            .ToList();
    }
}
