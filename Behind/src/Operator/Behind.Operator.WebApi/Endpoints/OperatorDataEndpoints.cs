using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Operator.Common;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Behind.Operator.WebApi.Endpoints;

/// <summary>Values and observed revision for a dataset record save.</summary>
public sealed record OperatorDataSaveRequest(
    [property: JsonRequired] long ExpectedVersion, Guid? ExpectedKey, [property: JsonRequired] JsonElement Values);

/// <summary>Saved dataset record identity and whether a revision was added.</summary>
public sealed record OperatorDataSavedResponse(Guid Id, long Version, bool Changed);

/// <summary>One verified dataset record and its original model revision.</summary>
public sealed record OperatorDataRecordResponse(Guid Id, long Version, Guid ModelId, long ModelVersion, JsonElement Values);

/// <summary>A page of dataset record identities.</summary>
public sealed record OperatorDataListResponse(OperatorDataPage Records);

/// <summary>Dataset record revision metadata, newest first.</summary>
public sealed record OperatorDataHistoryResponse(IReadOnlyList<OperatorDataItem> Versions);

public static class OperatorDataEndpoints
{
    private static readonly JsonSerializerOptions ValueOptions = CreateValueOptions();

    extension(IEndpointRouteBuilder application)
    {
        public void MapOperatorDataEndpoints()
        {
            application.MapGet("/operator/data-models/{model:guid}/records", List)
                .WithSummary("List dataset records").RequireAuthorization(OperatorModule.ReadGrant)
                .Produces<OperatorDataListResponse>().Produces(401).Produces(403).Produces(404);
            application.MapGet("/operator/data-models/{model:guid}/records/{id:guid}/versions", History)
                .WithSummary("List dataset record revisions").RequireAuthorization(OperatorModule.ReadGrant)
                .Produces<OperatorDataHistoryResponse>().Produces(401).Produces(403).Produces(404);
            application.MapGet("/operator/data-models/{model:guid}/records/{id:guid}/versions/{version:long}", Get)
                .WithSummary("Read a dataset record revision").RequireAuthorization(OperatorModule.ReadGrant)
                .Produces<OperatorDataRecordResponse>().Produces(400).Produces(401).Produces(403).Produces(404);
            application.MapPost("/operator/data-models/{model:guid}/versions/{version:long}/records", Save)
                .WithSummary("Create or revise a dataset record").RequireAuthorization(OperatorModule.WriteGrant)
                .Produces<OperatorDataSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404).Produces(409);
            application.MapPost("/operator/data-models/{model:guid}/records/{id:guid}/delete", Delete)
                .WithSummary("Soft-delete a dataset record").RequireAuthorization(OperatorModule.DeleteGrant)
                .Produces(204).Produces(401).Produces(403).Produces(404);
            application.MapPost("/operator/data-models/{model:guid}/records/{id:guid}/restore", Restore)
                .WithSummary("Restore a dataset record").RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .Produces(204).Produces(401).Produces(403).Produces(404);
            application.MapPost("/operator/data-models/{model:guid}/records/{id:guid}/hard/delete", HardDelete)
                .WithSummary("Permanently delete a dataset record").RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409);
        }
    }

    [IgnoreETag]
    public static Task<IResult> List(Guid model, HttpContext context, IAuthorizationService authorization,
        [FromServices] IOperatorDataManagement management, [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null, [FromQuery] bool deleted = false) =>
        context.WithDeletionState(authorization, deleted, async state =>
        {
            var result = await management.List(model, page, pageSize, state, context.RequestAborted);
            return result is null ? Results.NotFound() : Results.Ok(new OperatorDataListResponse(result));
        });

    [IgnoreETag]
    public static async Task<IResult> History(Guid model, Guid id, HttpContext context,
        [FromServices] IOperatorDataManagement management)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await management.History(model, id, context.RequestAborted);
        return result is null ? Results.NotFound() : Results.Ok(new OperatorDataHistoryResponse(result));
    }

    [IgnoreETag]
    public static async Task<IResult> Get(Guid model, Guid id, long version, HttpContext context,
        [FromServices] IOperatorDataManagement management)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (model == Guid.Empty || id == Guid.Empty || version < 1)
        {
            return Results.BadRequest();
        }
        var result = await management.Get(model, new VersionedKey<Guid>(id, version), context.RequestAborted);
        return result switch
        {
            OperatorDataReadResult.Found found => Results.Ok(new OperatorDataRecordResponse(
                found.Record.Id.Key, found.Record.Id.Version, found.Record.ModelId.Key,
                found.Record.ModelId.Version, JsonSerializer.SerializeToElement(found.Record.Values, ValueOptions))),
            OperatorDataReadResult.Invalid => Results.BadRequest(),
            OperatorDataReadResult.NotFound => Results.NotFound(),
            _ => throw new InvalidOperationException("Unknown Operator data read result.")
        };
    }

    [IgnoreETag]
    public static async Task<IResult> Save(Guid model, long version, OperatorDataSaveRequest request,
        HttpContext context, [FromServices] IOperatorDataManagement management)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request.Values.ValueKind != JsonValueKind.Object)
        {
            return Results.BadRequest();
        }
        ImmutableDictionary<string, OperatorValue>? values;
        try
        {
            values = request.Values.Deserialize<ImmutableDictionary<string, OperatorValue>>(ValueOptions);
        }
        catch (JsonException)
        {
            return Results.BadRequest();
        }
        if (values is null)
        {
            return Results.BadRequest();
        }
        return (await management.Save(new VersionedKey<Guid>(model, version), values,
            request.ExpectedVersion, request.ExpectedKey, context.RequestAborted)) switch
        {
            OperatorDataSaveResult.Saved saved => Results.Ok(new OperatorDataSavedResponse(saved.Id.Key, saved.Id.Version, saved.Changed)),
            OperatorDataSaveResult.Invalid => Results.BadRequest(),
            OperatorDataSaveResult.NotFound => Results.NotFound(),
            OperatorDataSaveResult.Conflict => Results.Conflict(),
            _ => throw new InvalidOperationException("Unknown Operator data save result.")
        };
    }

    [IgnoreETag]
    public static Task<IResult> Delete(Guid model, Guid id, HttpContext context, [FromServices] IOperatorDataManagement management) =>
        Change(model, id, context, management, OperatorDataDeletionOperation.Delete);

    [IgnoreETag]
    public static Task<IResult> Restore(Guid model, Guid id, HttpContext context, [FromServices] IOperatorDataManagement management) =>
        Change(model, id, context, management, OperatorDataDeletionOperation.Restore);

    [IgnoreETag]
    public static Task<IResult> HardDelete(Guid model, Guid id, HttpContext context, [FromServices] IOperatorDataManagement management) =>
        Change(model, id, context, management, OperatorDataDeletionOperation.HardDelete);

    private static async Task<IResult> Change(Guid model, Guid id, HttpContext context,
        IOperatorDataManagement management, OperatorDataDeletionOperation operation)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await management.Delete(model, id, operation, context.RequestAborted)).ToResult();
    }

    private static JsonSerializerOptions CreateValueOptions()
    {
        var options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();
        options.AllowDuplicateProperties = false;
        return options;
    }
}
