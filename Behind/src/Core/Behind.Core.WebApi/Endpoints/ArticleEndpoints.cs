using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database;
using Behind.Core.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Behind.Core.WebApi.Endpoints;

public sealed class ArticleEndpoints
{
    public const int DefaultPageSize = ManagedListExtensions.DefaultPageSize;
    public const int MaxPageSize = ManagedListExtensions.MaxPageSize;

    public sealed record SaveArticleRequest(
        [property: Required, MaxLength(Article.MaxTitleLength)] string Title,
        [property: MaxLength(Article.MaxSummaryLength)] string? Summary,
        [property: MaxLength(Article.MaxContentLength)] string? Content,
        Guid? CategoryId,
        bool Publish = false);

    [IgnoreETag]
    public static async Task<IResult> List(
        HttpContext httpContext,
        IArticleQueries queries,
        IArticleCategoryQueries categories,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] Guid? category = null,
        [FromQuery] string? search = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;

        var articles = await queries.List(
            Flipper.Create(page.ToOption(), pageSize.ToOption(), DefaultPageSize, MaxPageSize),
            category.ToOption(),
            search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            httpContext.RequestAborted);

        var active = await categories.ListActive(httpContext.RequestAborted);

        return Results.Json(new PublicArticleListResponse(
            articles.ToPageResponse(item => item.ToItem()),
            active.Select(item => item.ToItem(DeletionState.Active)).ToList()));
    }

    [IgnoreETag]
    public static Task<IResult> Manage(
        HttpContext httpContext,
        IArticleQueries queries,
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
                var articles = await queries.ListManaged(
                    new ListRequest(
                        Flipper.Create(page.ToOption(), pageSize.ToOption(), DefaultPageSize, MaxPageSize),
                        query.Search,
                        query.Letter),
                    query.State,
                    httpContext.RequestAborted);

                var letters = await queries.GetLetters(query.Search, query.State, httpContext.RequestAborted);

                return Results.Json(new ArticleManageResponse(
                    articles.ToPageResponse(item => item.ToItem(query.State)),
                    letters));
            });

    public static async Task<IResult> Get(Guid id, HttpContext httpContext, IArticleQueries queries)
    {
        httpContext.Response.Headers.CacheControl = NewsEndpoints.NoCache;

        var article = await queries.Find(id, httpContext.RequestAborted);

        return article.Match(() => Results.NotFound(), found => Results.Json(found.ToResponse()));
    }

    [IgnoreETag]
    public static async Task<IResult> GetHistory(Guid id, HttpContext httpContext, IArticleQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;

        var history = await queries.FindHistory(id, httpContext.RequestAborted);

        return history.Match(() => Results.NotFound(), found => Results.Json(found.ToResponse()));
    }

    [IgnoreETag]
    public static async Task<IResult> GetVersion(
        Guid id,
        long version,
        HttpContext httpContext,
        IArticleQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;

        var article = await queries.FindVersion(new VersionedKey<Guid>(id, version), httpContext.RequestAborted);

        return article.Match(() => Results.NotFound(), found => Results.Json(found.ToResponse()));
    }

    [IgnoreETag]
    public static Task<IResult> Create(
        SaveArticleRequest request,
        HttpContext httpContext,
        ISessionQueries sessionQueries,
        IArticleCommands commands) =>
        request.ToDraft().Match(
            () => Task.FromResult<IResult>(Results.BadRequest()),
            async draft =>
            {
                var current = await httpContext.FindCurrentSession(sessionQueries);

                return await current.Match(
                    () => Task.FromResult<IResult>(Results.Unauthorized()),
                    async session =>
                        (await commands.Create(session.UserId, draft, request.Publish, httpContext.RequestAborted))
                        .ToResult());
            });

    [IgnoreETag]
    public static Task<IResult> SaveVersion(
        Guid id,
        SaveArticleRequest request,
        HttpContext httpContext,
        IArticleCommands commands) =>
        request.ToDraft().Match(
            () => Task.FromResult<IResult>(Results.BadRequest()),
            async draft =>
                (await commands.SaveVersion(id, draft, request.Publish, httpContext.RequestAborted)).ToResult());

    [IgnoreETag]
    public static async Task<IResult> Activate(
        Guid id,
        long version,
        HttpContext httpContext,
        IArticleCommands commands) =>
        (await commands.Activate(new VersionedKey<Guid>(id, version), httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Delete(Guid id, HttpContext httpContext, IArticleCommands commands) =>
        await commands.Delete(id, httpContext.RequestAborted) ? Results.NoContent() : Results.NotFound();

    [IgnoreETag]
    public static async Task<IResult> Restore(Guid id, HttpContext httpContext, IArticleCommands commands) =>
        await commands.Restore(id, httpContext.RequestAborted) ? Results.NoContent() : Results.NotFound();

    [IgnoreETag]
    public static async Task<IResult> HardDelete(Guid id, HttpContext httpContext, IArticleCommands commands) =>
        (await commands.HardDelete(id, httpContext.RequestAborted)).ToResult();
}
