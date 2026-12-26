using Behind.Common;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Queries;
using Microsoft.AspNetCore.Http;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubWorkNewsEndpoints
{
    private const string OwnerKind = "work-news-groups";
    private const string CategoryKind = "news-category";

    [IgnoreETag]
    public static async Task<IResult> ListPublic(
        Guid propertyId, Guid workId, HttpContext httpContext, IFanSubCatalogQueries catalog, IContentLinks links)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        var property = (await catalog.FindPublicIntellectualPropertyCatalog(propertyId, httpContext.RequestAborted))
            .ToNullable();
        if (property is null || !property.Works.Any(work => work.Id == workId))
        {
            return Results.NotFound();
        }

        return Results.Json((await links.Resolve(
            FanSubModuleNames.Key, OwnerKind, [workId], httpContext.RequestAborted))[workId]);
    }

    [IgnoreETag]
    public static async Task<IResult> ListManaged(
        Guid propertyId, Guid workId, HttpContext httpContext, IFanSubCatalogQueries catalog, IContentLinks links)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        if (!await IsManagedWork(propertyId, workId, catalog, httpContext.RequestAborted))
        {
            return Results.NotFound();
        }

        return Results.Json((await links.Resolve(
            FanSubModuleNames.Key, OwnerKind, [workId], httpContext.RequestAborted))[workId]);
    }

    [IgnoreETag]
    public static async Task<IResult> Add(
        Guid propertyId, Guid workId, Guid categoryId, HttpContext httpContext,
        IFanSubCatalogQueries catalog, IContentLinks links)
    {
        if (!await IsManagedWork(propertyId, workId, catalog, httpContext.RequestAborted))
        {
            return Results.NotFound();
        }

        var added = await links.Add(
            new ContentLinkOwner(FanSubModuleNames.Key, OwnerKind, workId),
            new ContentLinkTarget("core", CategoryKind, categoryId),
            httpContext.RequestAborted);
        return added ? Results.NoContent() : Results.Conflict();
    }

    [IgnoreETag]
    public static async Task<IResult> Remove(
        Guid propertyId, Guid workId, Guid categoryId, HttpContext httpContext,
        IFanSubCatalogQueries catalog, IContentLinks links)
    {
        if (!await IsManagedWork(propertyId, workId, catalog, httpContext.RequestAborted))
        {
            return Results.NotFound();
        }

        var removed = await links.Remove(
            new ContentLinkOwner(FanSubModuleNames.Key, OwnerKind, workId),
            new ContentLinkTarget("core", CategoryKind, categoryId),
            httpContext.RequestAborted);
        return removed ? Results.NoContent() : Results.BadRequest();
    }

    private static async Task<bool> IsManagedWork(
        Guid propertyId, Guid workId, IFanSubCatalogQueries catalog, CancellationToken cancellationToken)
    {
        var work = (await catalog.FindWork(workId, cancellationToken)).ToNullable();
        return work is not null && work.IntellectualPropertyId == propertyId;
    }
}
