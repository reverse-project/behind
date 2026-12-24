using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed record CreateCatalogLinkRequest(
    [property: Required, EnumDataType(typeof(CatalogLinkOwnerScope))] CatalogLinkOwnerScope? OwnerScope,
    [property: Required] Guid? OwnerId,
    [property: Required, EnumDataType(typeof(CatalogLinkKind))] CatalogLinkKind? Kind,
    [property: Required, MaxLength(CatalogLink.MaxLabelLength)] string Label,
    [property: Required, MaxLength(CatalogLink.MaxUrlLength)] string Url);

public sealed record UpdateCatalogLinkRequest(
    [property: Required, EnumDataType(typeof(CatalogLinkOwnerScope))] CatalogLinkOwnerScope? OwnerScope,
    [property: Required] Guid? OwnerId,
    [property: Required, EnumDataType(typeof(CatalogLinkKind))] CatalogLinkKind? Kind,
    [property: Required, MaxLength(CatalogLink.MaxLabelLength)] string Label,
    [property: Required, MaxLength(CatalogLink.MaxUrlLength)] string Url,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record CatalogLinkLifecycleRequest([property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record CatalogLinkObservedLifecycleRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: Range(0, long.MaxValue)] long ExpectedLifecycleToken);

public sealed record CatalogLinkResponse(
    Guid Id,
    long Version,
    CatalogLinkOwnerScope OwnerScope,
    Guid OwnerId,
    CatalogLinkKind Kind,
    string Label,
    string Url,
    bool IsDeleted,
    long LifecycleToken = 0);

public sealed record CatalogLinksResponse(PageResponse<CatalogLinkResponse> Items);

public static class FanSubCatalogLinkEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> ListPublic(
        string kind,
        Guid ownerId,
        HttpContext httpContext,
        IFanSubFavourites visibility,
        IFanSubCatalogLinkQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        CatalogLinkOwnerScope? scope = kind switch
        {
            FanSubFavouriteKinds.IntellectualProperty => CatalogLinkOwnerScope.IntellectualProperty,
            FanSubFavouriteKinds.Work => CatalogLinkOwnerScope.Work,
            FanSubFavouriteKinds.WorkUnit => CatalogLinkOwnerScope.WorkUnit,
            "group" => CatalogLinkOwnerScope.WorkGroup,
            _ => null
        };
        if (scope is null || !(scope == CatalogLinkOwnerScope.WorkGroup
                ? await queries.IsVisibleOwner(scope.Value, ownerId, httpContext.RequestAborted)
                : await visibility.IsVisible(kind, ownerId, httpContext.RequestAborted)))
        {
            return Results.NotFound();
        }

        var results = await queries.List(
            scope.Value,
            ownerId,
            CreateListRequest(page, pageSize, None),
            DeletionState.Active,
            httpContext.RequestAborted);
        return Results.Json(new CatalogLinksResponse(results.ToPageResponse(ToResponse)));
    }

    [IgnoreETag]
    public static Task<IResult> ManageList(
        HttpContext httpContext,
        IFanSubCatalogLinkQueries queries,
        IAuthorizationService authorization,
        [FromQuery] CatalogLinkOwnerScope? ownerScope = null,
        [FromQuery] Guid? ownerId = null,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] bool deleted = false,
        [FromQuery] string? search = null,
        [FromQuery] CatalogLinkKind? kind = null)
    {
        if (ownerScope is null || !Enum.IsDefined(ownerScope.Value) || ownerId is null || ownerId == Guid.Empty
            || (kind.HasValue && !Enum.IsDefined(kind.Value)))
        {
            return Task.FromResult<IResult>(Results.BadRequest());
        }

        return httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var results = await queries.List(
                    ownerScope.Value, ownerId.Value, CreateListRequest(page, pageSize, query.Search),
                    query.State, httpContext.RequestAborted, kind);
                return Results.Json(new CatalogLinksResponse(results.ToPageResponse(ToResponse)));
            });
    }

    [IgnoreETag]
    public static async Task<IResult> Create(
        CreateCatalogLinkRequest request,
        HttpContext httpContext,
        IFanSubCatalogLinkCommands commands)
    {
        if (request.OwnerScope is null || request.OwnerId is null || request.Kind is null)
        {
            return Results.BadRequest();
        }
        return (await commands.Create(
            request.OwnerScope.Value, request.OwnerId.Value, new CatalogLinkDraft(request.Kind.Value, request.Label, request.Url),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> Update(
        Guid id,
        UpdateCatalogLinkRequest request,
        HttpContext httpContext,
        IFanSubCatalogLinkCommands commands)
    {
        if (request.OwnerScope is null || request.OwnerId is null || request.Kind is null)
        {
            return Results.BadRequest();
        }
        return (await commands.Update(
            id, request.ExpectedVersion, request.OwnerScope.Value, request.OwnerId.Value,
            new CatalogLinkDraft(request.Kind.Value, request.Label, request.Url),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> Delete(
        Guid id, CatalogLinkLifecycleRequest request, HttpContext httpContext, IFanSubCatalogLinkCommands commands) =>
        ToLifecycleResult(await commands.Delete(id, request.ExpectedVersion, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> Restore(
        Guid id, CatalogLinkLifecycleRequest request, HttpContext httpContext, IFanSubCatalogLinkCommands commands) =>
        ToLifecycleResult(await commands.Restore(id, request.ExpectedVersion, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> HardDelete(
        Guid id, CatalogLinkLifecycleRequest request, HttpContext httpContext, IFanSubCatalogLinkCommands commands) =>
        ToLifecycleResult(await commands.HardDelete(id, request.ExpectedVersion, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> DeleteObserved(
        Guid id,
        CatalogLinkObservedLifecycleRequest request,
        HttpContext httpContext,
        IFanSubCatalogLinkCommands commands) =>
        ToLifecycleResult(await commands.DeleteObserved(
            id, request.ExpectedVersion, request.ExpectedLifecycleToken, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> RestoreObserved(
        Guid id,
        CatalogLinkObservedLifecycleRequest request,
        HttpContext httpContext,
        IFanSubCatalogLinkCommands commands) =>
        ToLifecycleResult(await commands.RestoreObserved(
            id, request.ExpectedVersion, request.ExpectedLifecycleToken, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> HardDeleteObserved(
        Guid id,
        CatalogLinkObservedLifecycleRequest request,
        HttpContext httpContext,
        IFanSubCatalogLinkCommands commands) =>
        ToLifecycleResult(await commands.HardDeleteObserved(
            id, request.ExpectedVersion, request.ExpectedLifecycleToken, httpContext.RequestAborted));

    private static ListRequest CreateListRequest(int? page, int? pageSize, Option<string> search) =>
        new(Flipper.Create(page.ToOption(), pageSize.ToOption(),
            ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize), search, None);

    private static CatalogLinkResponse ToResponse(CatalogLinkListing link) =>
        new(
            link.Id, link.Version, link.OwnerScope, link.OwnerId, link.Kind, link.Label, link.Url, link.IsDeleted,
            link.LifecycleToken);

    private static IResult ToLifecycleResult(CatalogLinkLifecycleResult result) =>
        result switch
        {
            CatalogLinkLifecycleResult.Applied => Results.NoContent(),
            CatalogLinkLifecycleResult.NotFound => Results.NotFound(),
            CatalogLinkLifecycleResult.VersionConflict => Results.Conflict(
                new VersionedConflictResponse(VersionedSaveResultExtensions.VersionConflictReason)),
            _ => Results.Conflict(new VersionedConflictResponse("operation-rejected"))
        };
}
