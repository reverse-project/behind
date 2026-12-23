using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed record CreateWikiPageRequest(
    [property: Required, MaxLength(WikiPage.MaxTitleLength)] string Title,
    [property: Required(AllowEmptyStrings = true), MaxLength(WikiPage.MaxBodyLength)] string Body,
    Guid? IntellectualPropertyId,
    Guid? WorkId,
    [property: MaxLength(WikiPage.MaxArticleUrlLength)] string? CoreArticleUrl);

public sealed record UpdateWikiPageRequest(
    [property: Required, MaxLength(WikiPage.MaxTitleLength)] string Title,
    [property: Required(AllowEmptyStrings = true), MaxLength(WikiPage.MaxBodyLength)] string Body,
    Guid? IntellectualPropertyId,
    Guid? WorkId,
    [property: MaxLength(WikiPage.MaxArticleUrlLength)] string? CoreArticleUrl,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record PublishWikiPageRequest([property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record WikiPageLifecycleRequest([property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record WikiPageObservedLifecycleRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: Range(0, long.MaxValue)] long ExpectedLifecycleToken);

public sealed record WikiPageResponse(
    Guid Id,
    long Version,
    string Title,
    string Body,
    WikiPageStatus Status,
    Guid? IntellectualPropertyId,
    Guid? WorkId,
    string? CoreArticleUrl,
    bool IsDeleted,
    long LifecycleToken = 0);

public sealed record WikiPagesResponse(PageResponse<WikiPageResponse> Items);

/// <summary>A catalog item available to a wiki editor.</summary>
public sealed record WikiPropertyChoice(Guid Id, string Name);

/// <summary>A work and its parent available to a wiki editor.</summary>
public sealed record WikiWorkChoice(Guid Id, string Name, Guid IntellectualPropertyId, string IntellectualPropertyName);

/// <summary>A page of catalog items available to a wiki editor.</summary>
public sealed record WikiPropertyChoicesResponse(PageResponse<WikiPropertyChoice> Items);

/// <summary>A page of works available to a wiki editor.</summary>
public sealed record WikiWorkChoicesResponse(PageResponse<WikiWorkChoice> Items);

public static class FanSubWikiEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> ListPropertyChoices(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var choices = await queries.ListIntellectualProperties(
            CreateListRequest(page, pageSize, search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength)),
            cancellationToken: httpContext.RequestAborted);
        return Results.Json(new WikiPropertyChoicesResponse(
            choices.ToPageResponse(item => new WikiPropertyChoice(item.Id, item.Name))));
    }

    [IgnoreETag]
    public static async Task<IResult> FindPropertyChoice(
        Guid id,
        HttpContext httpContext,
        IFanSubCatalogQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await queries.FindIntellectualProperty(id, httpContext.RequestAborted))
            .Match(() => Results.NotFound(), item => Results.Json(new WikiPropertyChoice(item.Id, item.Name)));
    }

    [IgnoreETag]
    public static async Task<IResult> ListWorkChoices(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] Guid? intellectualPropertyId = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var choices = await queries.ListWorks(
            CreateListRequest(page, pageSize, search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength)),
            intellectualPropertyId.ToOption(),
            cancellationToken: httpContext.RequestAborted);
        return Results.Json(new WikiWorkChoicesResponse(choices.ToPageResponse(ToWorkChoice)));
    }

    [IgnoreETag]
    public static async Task<IResult> FindWorkChoice(
        Guid id,
        HttpContext httpContext,
        IFanSubCatalogQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await queries.FindWork(id, httpContext.RequestAborted))
            .Match(() => Results.NotFound(), item => Results.Json(ToWorkChoice(item)));
    }

    private static WikiWorkChoice ToWorkChoice(WorkListing item) =>
        new(item.Id, item.Name, item.IntellectualPropertyId, item.IntellectualPropertyName);

    [IgnoreETag]
    public static async Task<IResult> ListPublished(
        HttpContext httpContext,
        IFanSubWikiQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var pages = await queries.ListPublished(
            CreateListRequest(page, pageSize, search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength)),
            httpContext.RequestAborted);

        return Results.Json(new WikiPagesResponse(pages.ToPageResponse(ToResponse)));
    }

    [IgnoreETag]
    public static async Task<IResult> FindPublished(
        Guid id,
        HttpContext httpContext,
        IFanSubWikiQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await queries.FindPublished(id, httpContext.RequestAborted))
            .Match(() => Results.NotFound(), page => Results.Json(ToResponse(page)));
    }

    [IgnoreETag]
    public static Task<IResult> ManageList(
        HttpContext httpContext,
        IFanSubWikiQueries queries,
        Microsoft.AspNetCore.Authorization.IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] bool deleted = false) =>
        httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var pages = await queries.List(
                    CreateListRequest(page, pageSize, query.Search),
                    query.State,
                    httpContext.RequestAborted);
                return Results.Json(new WikiPagesResponse(pages.ToPageResponse(ToResponse)));
            });

    [IgnoreETag]
    public static async Task<IResult> ManageFind(
        Guid id,
        HttpContext httpContext,
        IFanSubWikiQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await queries.Find(id, httpContext.RequestAborted))
            .Match(() => Results.NotFound(), page => Results.Json(ToResponse(page)));
    }

    [IgnoreETag]
    public static async Task<IResult> Create(
        CreateWikiPageRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        (await commands.Create(
            ToDraft(request.Title, request.Body, request.IntellectualPropertyId, request.WorkId, request.CoreArticleUrl),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Update(
        Guid id,
        UpdateWikiPageRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        (await commands.Update(
            id,
            request.ExpectedVersion,
            ToDraft(request.Title, request.Body, request.IntellectualPropertyId, request.WorkId, request.CoreArticleUrl),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Publish(
        Guid id,
        PublishWikiPageRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        (await commands.Publish(id, request.ExpectedVersion, httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> DeleteVersioned(
        Guid id,
        WikiPageLifecycleRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        ToLifecycleResult(await commands.Delete(id, request.ExpectedVersion, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> RestoreVersioned(
        Guid id,
        WikiPageLifecycleRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        ToLifecycleResult(await commands.Restore(id, request.ExpectedVersion, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> HardDeleteVersioned(
        Guid id,
        WikiPageLifecycleRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        ToLifecycleResult(await commands.HardDelete(id, request.ExpectedVersion, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> DeleteObserved(
        Guid id,
        WikiPageObservedLifecycleRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        ToLifecycleResult(await commands.DeleteObserved(
            id, request.ExpectedVersion, request.ExpectedLifecycleToken, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> RestoreObserved(
        Guid id,
        WikiPageObservedLifecycleRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        ToLifecycleResult(await commands.RestoreObserved(
            id, request.ExpectedVersion, request.ExpectedLifecycleToken, httpContext.RequestAborted));

    [IgnoreETag]
    public static async Task<IResult> HardDeleteObserved(
        Guid id,
        WikiPageObservedLifecycleRequest request,
        HttpContext httpContext,
        IFanSubWikiCommands commands) =>
        ToLifecycleResult(await commands.HardDeleteObserved(
            id, request.ExpectedVersion, request.ExpectedLifecycleToken, httpContext.RequestAborted));

    private static WikiPageDraft ToDraft(
        string title,
        string body,
        Guid? intellectualPropertyId,
        Guid? workId,
        string? coreArticleUrl) =>
        new(title, body, intellectualPropertyId.ToOption(), workId.ToOption(), coreArticleUrl.ToOption());

    private static ListRequest CreateListRequest(int? page, int? pageSize, Option<string> search) =>
        new(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            search,
            None);

    private static WikiPageResponse ToResponse(WikiPageListing page) =>
        new(
            page.Id,
            page.Version,
            page.Title,
            page.Body,
            page.Status,
            page.IntellectualPropertyId.ToNullable(),
            page.WorkId.ToNullable(),
            page.CoreArticleUrl.ToNullable(),
            page.IsDeleted,
            page.LifecycleToken);

    private static IResult ToLifecycleResult(VersionedWikiLifecycleResult result) =>
        result switch
        {
            VersionedWikiLifecycleResult.Applied => Results.NoContent(),
            VersionedWikiLifecycleResult.NotFound => Results.NotFound(),
            VersionedWikiLifecycleResult.VersionConflict => Results.Conflict(
                new VersionedConflictResponse(VersionedSaveResultExtensions.VersionConflictReason)),
            _ => Results.Conflict(new VersionedConflictResponse("operation-rejected"))
        };
}
