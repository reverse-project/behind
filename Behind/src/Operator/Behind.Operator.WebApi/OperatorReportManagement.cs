using System.Data;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Operator.Database;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.WebApi;

/// <summary>Summary of one protected Operator run.</summary>
public sealed record OperatorReportItem(
    Guid Id, long Version, Guid GraphId, long GraphVersion, string GraphName,
    string Status, string Stage, DateTimeOffset Clock);

/// <summary>Page of protected root runs.</summary>
public sealed record OperatorReportListResponse(PageResponse<OperatorReportItem> Reports);

/// <summary>Recorded node outcome with protected output values.</summary>
public sealed record OperatorReportOutcome(
    Guid NodeId, string Stage, string Status, [property: Sensible] JsonElement Inputs,
    [property: Sensible] JsonElement Outputs, string DiagnosticCode);

/// <summary>Recorded run state without provider diagnostic details.</summary>
public sealed record OperatorReportRun(
    VersionedKey<Guid> Id, VersionedKey<Guid> GraphId, string Stage, string Status, DateTimeOffset Clock,
    OperatorRunScope? Scope, IReadOnlyList<OperatorReportOutcome> Outcomes,
    [property: Sensible] JsonElement Inputs, [property: Sensible] JsonElement Outputs,
    [property: Sensible] JsonElement Classification);

/// <summary>One run scope and the graph as it was materialized for that run.</summary>
public sealed record OperatorReportScope(
    [property: Sensible] OperatorReportRun Run, [property: Sensible] JsonElement Graph);

/// <summary>Protected root run and its child invocation scopes.</summary>
public sealed record OperatorReportResponse(OperatorReportScope Root, IReadOnlyList<OperatorReportScope> Children);

public interface IOperatorReportManagement
{
    Task<OperatorReportListResponse> List(int? page, int? pageSize, CancellationToken cancellationToken);
    Task<OperatorReportResponse?> Get(Guid id, CancellationToken cancellationToken);
}

public sealed class OperatorReportManagement(
    IOperatorContext context, IOperatorRunStorage storage, IModuleCreationOrder ordering) : IOperatorReportManagement
{
    private static readonly JsonSerializerOptions JsonOptions = OperatorGraphDocumentJsonConverterFactory.CreateOptions();

    private sealed record StoredRun(string State, Guid Key, long Version, Guid GraphKey, long GraphVersion);

    public async Task<OperatorReportListResponse> List(int? page, int? pageSize, CancellationToken cancellationToken)
    {
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var rows = await ProtectedRuns().ToListAsync(cancellationToken);
        var roots = rows.Select(Read).Where(run => run.Scope is null).ToList();
        var flipper = Flipper.Create(page, pageSize, ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize);
        var items = new List<OperatorReportItem>();
        using (context.SoftDelete.IncludeDeleted())
        {
            foreach (var run in roots.Skip(flipper.Skip).Take(flipper.Size))
            {
                var graph = await context.OperatorGraphs.OfVersion(run.GraphId).AsNoTracking()
                    .SingleOrDefaultAsync(cancellationToken)
                    ?? throw new InvalidDataException("A retained Operator run references a missing graph revision.");
                items.Add(new OperatorReportItem(run.Id.Key, run.Id.Version, run.GraphId.Key, run.GraphId.Version,
                    graph.Content.Graph.Name, Format(run.Status), Format(run.Stage), run.Context.Clock));
            }
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new OperatorReportListResponse(new PageResponse<OperatorReportItem>(
            roots.Count, flipper.Index, flipper.PageCount(roots.Count), flipper.Size, items));
    }

    public async Task<OperatorReportResponse?> Get(Guid id, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty)
        {
            return null;
        }
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var rows = await ProtectedRuns().ToListAsync(cancellationToken);
        var rootRow = rows.SingleOrDefault(row => row.Key == id);
        if (rootRow is null)
        {
            return null;
        }
        var root = Read(rootRow);
        if (root.Scope is not null)
        {
            return null;
        }
        var children = rows.Where(row => row.Key != id).Select(Read).Where(run => run.Scope?.RootRunId == id)
            .OrderBy(run => string.Join("/", run.Scope!.InvocationPath)).ToList();
        if (children.Select(run => string.Join("/", run.Scope!.InvocationPath)).Distinct().Count() != children.Count)
        {
            throw new InvalidDataException("The Operator report contains duplicate invocation paths.");
        }
        OperatorReportScope rootResult;
        var childResults = new List<OperatorReportScope>();
        using (context.SoftDelete.IncludeDeleted())
        {
            rootResult = await Scope(root, cancellationToken);
            foreach (var child in children)
            {
                childResults.Add(await Scope(child, cancellationToken));
            }
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return new OperatorReportResponse(rootResult, childResults);
    }

    private IQueryable<StoredRun> ProtectedRuns()
    {
        var query = context.InDeletionState(context.OperatorRuns, DeletionState.Active)
            .LatestOf(context.OperatorRuns);
        return ordering.NewestFirst(query).AsNoTracking().Select(record => new StoredRun(
            record.State, EF.Property<Guid>(record, "Key"), EF.Property<long>(record, "Version"),
            EF.Property<Guid>(record, "GraphKey"), EF.Property<long>(record, "GraphVersion")));
    }

    private OperatorRun Read(StoredRun row) => storage.Read(row.State,
        new VersionedKey<Guid>(row.Key, row.Version), new VersionedKey<Guid>(row.GraphKey, row.GraphVersion));

    private async Task<OperatorReportScope> Scope(OperatorRun run, CancellationToken cancellationToken)
    {
        var graphRecord = await context.OperatorGraphs.OfVersion(run.GraphId).AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidDataException("A retained Operator run references a missing graph revision.");
        var entities = new Dictionary<Guid, OperatorEntityDocument>();
        foreach (var revision in run.EntityRevisions)
        {
            var entity = await context.OperatorEntities.OfVersion(revision).AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidDataException("A retained Operator run references a missing entity revision.");
            entities.Add(revision.Key, entity.Document);
        }
        var graph = graphRecord.Content.Graph.Materialize(entities).Match(
            _ => throw new InvalidDataException("The retained Operator graph cannot be reconstructed."),
            value => value);
        var outcomes = run.Outcomes.Select(item => new OperatorReportOutcome(
            item.NodeId, Format(item.Stage), Format(item.Status),
            JsonSerializer.SerializeToElement(item.Inputs, JsonOptions),
            JsonSerializer.SerializeToElement(item.Outputs, JsonOptions),
            item.Diagnostic.Match(() => string.Empty, diagnostic => diagnostic.Code))).ToList();
        var reportRun = new OperatorReportRun(run.Id, run.GraphId, Format(run.Stage), Format(run.Status), run.Context.Clock,
            run.Scope, outcomes, JsonSerializer.SerializeToElement(run.Inputs, JsonOptions),
            JsonSerializer.SerializeToElement(run.Outputs, JsonOptions),
            JsonSerializer.SerializeToElement(run.Classification, JsonOptions));
        return new OperatorReportScope(reportRun, JsonSerializer.SerializeToElement(graph, JsonOptions));
    }

    private static string Format<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}
