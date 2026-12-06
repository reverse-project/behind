using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.WebApi.Endpoints;

public sealed record OperatorEntityItem(Guid Id, long Version, string Name);

public sealed record OperatorEntityListItem(Guid Id, long Version, string Name, string DefinitionType);

public sealed record OperatorEntitiesResponse(PageResponse<OperatorEntityListItem> Entities);

public sealed record OperatorEntityHistoryResponse(
    Guid Id, long LatestVersion, long ActiveVersion, IReadOnlyList<OperatorEntityItem> Versions);

public sealed record OperatorEntitySaveRequest(long ExpectedVersion, OperatorEntityDocument Document);

public static class OperatorEntityEndpoints
{
    extension(IEndpointRouteBuilder application)
    {
    public void MapOperatorEntityEndpoints()
    {
        application.MapGet("/operator/entities", List)
            .WithSummary("List reusable Operator entities")
            .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorEntitiesResponse>().Produces(401).Produces(403);
        application.MapGet("/operator/entities/{id:guid}", Get)
            .WithSummary("Read the latest reusable entity")
            .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorEntityDocument>().Produces(401).Produces(403).Produces(404);
        application.MapGet("/operator/entities/{id:guid}/versions", History)
            .WithSummary("List reusable entity revisions and the active revision")
            .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorEntityHistoryResponse>().Produces(401).Produces(403).Produces(404).Produces(500);
        application.MapGet("/operator/entities/{id:guid}/versions/{version:long}", GetVersion)
            .WithSummary("Read a saved reusable entity revision")
            .RequireAuthorization(OperatorModule.ReadGrant).Produces<OperatorEntityDocument>().Produces(400).Produces(401).Produces(403).Produces(404);
        application.MapPost("/operator/entities/{id:guid}/versions/{version:long}/activate", Activate)
            .WithSummary("Select the active reusable entity revision")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404).Produces<VersionedConflictResponse>(409);
        application.MapPost("/operator/entities", Save)
            .WithSummary("Save a reusable entity revision")
            .RequireAuthorization(OperatorModule.WriteGrant).Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404).Produces<VersionedConflictResponse>(409);
        application.MapPost("/operator/entities/{id:guid}/delete", Delete)
            .WithSummary("Soft-delete a reusable entity")
            .RequireAuthorization(OperatorModule.DeleteGrant).Produces(204).Produces(401).Produces(403).Produces(404);
        application.MapPost("/operator/entities/{id:guid}/restore", Restore)
            .WithSummary("Restore a reusable entity")
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant).Produces(204).Produces(401).Produces(403).Produces(404);
        application.MapPost("/operator/entities/{id:guid}/hard/delete", HardDelete)
            .WithSummary("Permanently delete an unreferenced reusable entity")
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant).Produces(204).Produces(401).Produces(403).Produces(404).Produces(409);
    }
    }

    [IgnoreETag]
    public static Task<IResult> List(
        HttpContext httpContext, IOperatorContext context, IAuthorizationService authorization,
        [FromQuery] int? page = null, [FromQuery] int? pageSize = null, [FromQuery] bool deleted = false) =>
        httpContext.WithDeletionState(authorization, deleted, async state =>
        {
            using var scope = state == DeletionState.Deleted ? context.SoftDelete.IncludeDeleted() : null;
            var query = context.InDeletionState(context.OperatorEntities, state).LatestOf(context.OperatorEntities);
            var total = await query.LongCountAsync(httpContext.RequestAborted);
            var flipper = Flipper.Create(page, pageSize, ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize);
            var rows = await flipper.Apply(query.OrderBy(record => EF.Property<Guid>(record, "Key")))
                .AsNoTracking().ToListAsync(httpContext.RequestAborted);
            var items = rows.Select(record => new OperatorEntityListItem(record.Id.Key, record.Id.Version,
                record.Document.Name, DefinitionType(record.Document.Definition))).ToList();
            return Results.Ok(new OperatorEntitiesResponse(new PageResponse<OperatorEntityListItem>(
                total, flipper.Index, flipper.PageCount(total), flipper.Size, items)));
        });

    private static string DefinitionType(OperatorEntityDefinition definition) => definition switch
    {
        OperatorNodeDefinition => "node",
        OperatorFixtureDefinition => "fixture",
        OperatorPortDefinition => "port",
        OperatorTriggerDefinition => "trigger",
        OperatorDataModelDefinition => "dataModel",
        _ => throw new InvalidOperationException("Unknown Operator entity definition.")
    };

    [IgnoreETag]
    public static async Task<IResult> Get(Guid id, HttpContext httpContext, IOperatorContext context)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var record = await context.InDeletionState(context.OperatorEntities, DeletionState.Active)
            .OfKey(id).LatestOf(context.OperatorEntities).AsNoTracking().SingleOrDefaultAsync(httpContext.RequestAborted);
        return record is null ? Results.NotFound() : Results.Ok(record.Document);
    }

    [IgnoreETag]
    public static async Task<IResult> History(Guid id, HttpContext httpContext, IOperatorContext context)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var records = await context.InDeletionState(context.OperatorEntities, DeletionState.Active)
            .OfKey(id).OrderByDescending(record => EF.Property<long>(record, "Version"))
            .AsNoTracking().ToListAsync(httpContext.RequestAborted);
        if (records.Count == 0)
        {
            return Results.NotFound();
        }
        var active = await context.Context.ActiveVersionsAsync(
            OperatorEntityCommands.ActiveEntityType, [id.ToString()], httpContext.RequestAborted);
        var selected = active.GetValueOrDefault(id.ToString(), records[0].Id.Version);
        if (records.All(record => record.Id.Version != selected))
        {
            return Results.Problem(statusCode: StatusCodes.Status500InternalServerError);
        }
        return Results.Ok(new OperatorEntityHistoryResponse(id, records[0].Id.Version, selected,
            records.Select(record => new OperatorEntityItem(id, record.Id.Version, record.Document.Name)).ToList()));
    }

    [IgnoreETag]
    public static async Task<IResult> GetVersion(Guid id, long version, HttpContext httpContext, IOperatorContext context)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (id == Guid.Empty || version < 1)
        {
            return Results.BadRequest();
        }
        var record = await context.InDeletionState(context.OperatorEntities, DeletionState.Active)
            .OfVersion(new VersionedKey<Guid>(id, version)).AsNoTracking().SingleOrDefaultAsync(httpContext.RequestAborted);
        return record is null ? Results.NotFound() : Results.Ok(record.Document);
    }

    [IgnoreETag]
    public static async Task<IResult> Activate(Guid id, long version, HttpContext httpContext,
        [FromServices] OperatorEntityCommands commands, [FromServices] OperatorSecretAccess access, IModuleIdentity identity)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (id == Guid.Empty || version < 1)
        {
            return Results.BadRequest();
        }
        if (!await access.CanModifyEntity(id, await identity.UserId(httpContext), httpContext.RequestAborted))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        return EntityResult(await commands.Activate(new VersionedKey<Guid>(id, version), httpContext.RequestAborted));
    }

    [IgnoreETag]
    public static async Task<IResult> Save(OperatorEntitySaveRequest request, HttpContext httpContext,
        [FromServices] OperatorEntityCommands commands, [FromServices] OperatorSecretAccess access, IModuleIdentity identity)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request.Document?.Id is null)
        {
            return Results.BadRequest();
        }
        if (!await access.CanModifyEntity(request.Document.Id.Key, await identity.UserId(httpContext), httpContext.RequestAborted))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }
        return EntityResult(await commands.Save(request.Document, request.ExpectedVersion, httpContext.RequestAborted));
    }

    private static IResult EntityResult(VersionedSaveResult result) =>
        result is VersionedSaveResult.Rejected rejected
            ? Results.BadRequest(new VersionedConflictResponse(rejected.Reason))
            : result.ToResult();

    [IgnoreETag]
    public static async Task<IResult> Delete(Guid id, HttpContext context, [FromServices] OperatorEntityCommands commands,
        [FromServices] OperatorSecretAccess access, IModuleIdentity identity) =>
        !await access.CanModifyEntity(id, await identity.UserId(context), context.RequestAborted)
            ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : (await commands.Delete(id, context.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> Restore(Guid id, HttpContext context, [FromServices] OperatorEntityCommands commands,
        [FromServices] OperatorSecretAccess access, IModuleIdentity identity) =>
        !await access.CanModifyEntity(id, await identity.UserId(context), context.RequestAborted)
            ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : (await commands.Restore(id, context.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> HardDelete(Guid id, HttpContext context, [FromServices] OperatorEntityCommands commands,
        [FromServices] OperatorSecretAccess access, IModuleIdentity identity) =>
        !await access.CanModifyEntity(id, await identity.UserId(context), context.RequestAborted)
            ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : (await commands.HardDelete(id, context.RequestAborted)).ToResult();
}
