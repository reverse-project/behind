using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.ContentLinks;
using Behind.Core.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Behind.Core.WebApi.Endpoints;

public sealed class NewsCategoryEndpoints
{
    public const int DefaultPageSize = ManagedListExtensions.DefaultPageSize;
    public const int MaxPageSize = ManagedListExtensions.MaxPageSize;

    public sealed record SaveNewsCategoryRequest(
        [property: Required, MaxLength(NewsCategory.MaxNameLength)] string Name,
        Guid? HeaderImageId);

    public sealed record SaveNewsCategoryLinksRequest(ContentLinkTarget[]? Targets);

    [IgnoreETag]
    public static async Task<IResult> ListActive(
        HttpContext httpContext,
        INewsCategoryQueries queries,
        IContentLinks links)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;

        var categories = await queries.ListActive(httpContext.RequestAborted);
        var linkMap = await links.Resolve(
            CoreModule.Descriptor.Key,
            "news-category",
            categories.Select(category => category.Id.Key).ToArray(),
            httpContext.RequestAborted);
        return Results.Json(categories.Select(category => category.ToItem(DeletionState.Active) with
        {
            Links = linkMap.GetValueOrDefault(category.Id.Key, [])
        }).ToList());
    }

    [IgnoreETag]
    public static Task<IResult> Manage(
        HttpContext httpContext,
        INewsCategoryQueries queries,
        IContentLinks links,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] string? letter = null,
        [FromQuery] bool deleted = false) =>
        httpContext.WithManagedList(
            authorization,
            search,
            letter,
            deleted,
            async query =>
            {
                var categories = await queries.List(
                    new ListRequest(
                        Flipper.Create(page.ToOption(), pageSize.ToOption(), DefaultPageSize, MaxPageSize),
                        query.Search,
                        query.Letter),
                    query.State,
                    httpContext.RequestAborted);

                var letters = await queries.GetLetters(query.Search, query.State, httpContext.RequestAborted);
                var categoryPage = categories.ToPageResponse(category => category.ToItem(query.State));
                var linkMap = await links.Resolve(
                    CoreModule.Descriptor.Key,
                    "news-category",
                    categoryPage.Items.Select(category => category.Id).ToArray(),
                    httpContext.RequestAborted);

                return Results.Json(new NewsCategoryManageResponse(
                    categoryPage with
                    {
                        Items = categoryPage.Items.Select(category => category with
                        {
                            Links = linkMap.GetValueOrDefault(category.Id, [])
                        }).ToArray()
                    },
                    letters));
            });

    [IgnoreETag]
    public static Task<IResult> Create(
        SaveNewsCategoryRequest request,
        HttpContext httpContext,
        INewsCategoryCommands commands) =>
        request.ToDraft().Match(
            () => Task.FromResult<IResult>(Results.BadRequest()),
            async draft => (await commands.Create(draft, httpContext.RequestAborted)).ToResult());

    [IgnoreETag]
    public static Task<IResult> Update(
        Guid id,
        SaveNewsCategoryRequest request,
        HttpContext httpContext,
        INewsCategoryCommands commands) =>
        request.ToDraft().Match(
            () => Task.FromResult<IResult>(Results.BadRequest()),
            async draft => (await commands.Update(id, draft, httpContext.RequestAborted)).ToResult());

    [IgnoreETag]
    public static async Task<IResult> Delete(Guid id, HttpContext httpContext, INewsCategoryCommands commands) =>
        await commands.Delete(id, httpContext.RequestAborted) ? Results.NoContent() : Results.NotFound();

    [IgnoreETag]
    public static async Task<IResult> Restore(Guid id, HttpContext httpContext, INewsCategoryCommands commands)
    {
        var result = await commands.Restore(id, httpContext.RequestAborted);

        return result is NewsCategorySaveResult.Saved ? Results.NoContent() : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> HardDelete(Guid id, HttpContext httpContext, INewsCategoryCommands commands) =>
        (await commands.HardDelete(id, httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> SaveLinks(
        Guid id,
        SaveNewsCategoryLinksRequest request,
        HttpContext httpContext,
        INewsCategoryQueries queries,
        IContentLinks links)
    {
        if (request.Targets is null || request.Targets.Length > ContentLinkService.MaxLinksPerOwner)
        {
            return Results.BadRequest();
        }

        if (!await queries.IsActive(id, httpContext.RequestAborted))
        {
            return Results.NotFound();
        }

        var saved = await links.Replace(
            new ContentLinkOwner(CoreModule.Descriptor.Key, "news-category", id),
            request.Targets,
            httpContext.RequestAborted);
        return saved ? Results.NoContent() : Results.Conflict();
    }
}
