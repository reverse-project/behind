using Behind.Common.WebApi;
using Behind.Common.Database;
using Behind.Common.WebApi.Middleware;
using Behind.Common.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using System.Data;

namespace Behind.Operator.WebApi.Endpoints;

public sealed record OperatorGraphMapSaveRequest(
    long ExpectedVersion, OperatorGraphMapDocument Document, IReadOnlyList<OperatorEntityDocument>? Entities = null);

public sealed record OperatorGraphMapValidateRequest(
    OperatorGraphMapDocument Document, IReadOnlyList<OperatorEntityDocument>? Entities = null);

public static class OperatorGraphMapEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Validate(
        OperatorGraphMapValidateRequest request, OperatorGraphMaterializer materializer,
        IEnumerable<IOperatorNodeExecutor> executors, OperatorDataCommands data, IOperatorContext database, ModuleCatalog modules,
        ModuleAvailability availability, IAuthorizationService authorization, HttpContext context,
        CancellationToken cancellationToken)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request.Document is null || !ValidDrafts(request.Document, request.Entities))
        {
            return Results.BadRequest();
        }
        var ids = (request.Entities ?? []).Select(entity => entity.Id.Key).ToArray();
        using (database.SoftDelete.IncludeDeleted())
        {
            if (await database.OperatorEntities.AnyAsync(
                    entity => ids.Contains(EF.Property<Guid>(entity, "Key")), cancellationToken))
            {
                return Results.Conflict();
            }
        }
        var resolved = await materializer.Resolve(request.Document, cancellationToken, request.Entities);
        cancellationToken.ThrowIfCancellationRequested();
        return await resolved.Match(
            errors => Task.FromResult<IResult>(Results.Ok(new OperatorValidationResponse(
                false, errors.Select(error => error.ToString()).ToList()))),
            async graph =>
            {
                var capabilities = await OperatorEndpoints.AvailableCapabilities(
                    OperatorModuleExecutors.Include(executors, modules, availability, context.RequestServices)
                        .Concat(OperatorDatasetExecutor.CreateAll(graph, data)),
                    modules, availability, authorization, context.User, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                return Results.Ok(graph.Document.Graph.Resolve(capabilities, OperatorHost.Web, graph.Document.ChildGraphs)
                    .Match(
                        errors => new OperatorValidationResponse(false, errors.Select(error => error.ToString()).ToList()),
                        _ => new OperatorValidationResponse(true, [])));
            });
    }

    [IgnoreETag]
    public static async Task<IResult> Save(
        OperatorGraphMapSaveRequest request, HttpContext context, OperatorGraphCommands commands,
        OperatorEntityCommands entities, IOperatorContext database)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request.Document is null || !ValidDrafts(request.Document, request.Entities))
        {
            return Results.BadRequest();
        }
        await using var transaction = await database.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, context.RequestAborted);
        foreach (var entity in request.Entities ?? [])
        {
            var result = await entities.Save(entity, 0, context.RequestAborted);
            if (result is not VersionedSaveResult.Saved)
            {
                database.Context.ChangeTracker.Clear();
                return result.ToResult();
            }
        }
        var saved = await commands.Save(request.Document, request.ExpectedVersion, context.RequestAborted);
        if (saved is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(context.RequestAborted);
        }
        else
        {
            database.Context.ChangeTracker.Clear();
        }
        return saved.ToResult();
    }

    private static bool ValidDrafts(OperatorGraphMapDocument document, IReadOnlyList<OperatorEntityDocument>? entities)
    {
        var graph = document.Graph;
        var references = graph.Nodes.Select(item => item.EntityId)
            .Concat(graph.Fixtures.Select(item => item.EntityId))
            .Concat(graph.Inputs.Select(item => item.EntityId))
            .Concat(graph.Outputs.Select(item => item.EntityId))
            .Concat(graph.Triggers.Select(item => item.EntityId)).ToHashSet();
        var ids = new HashSet<Guid>();
        return (entities ?? []).All(entity => entity?.Id is not null && entity.Id.Key != Guid.Empty
            && entity.Id.Version == 1 && references.Contains(entity.Id.Key) && ids.Add(entity.Id.Key));
    }
}
