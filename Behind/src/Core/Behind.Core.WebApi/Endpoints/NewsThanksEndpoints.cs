using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database;
using Behind.Core.WebApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Behind.Core.WebApi.Endpoints;

/// <summary>Identifies a user who publicly thanked a published translation.</summary>
public sealed record NewsThankerResponse(Guid UserId, string DisplayName);

/// <summary>Contains the currently published translation and its public thankers.</summary>
public sealed record NewsThanksResponse(
    ContentLinkTargetInfo? Release,
    PageResponse<NewsThankerResponse> Thankers,
    bool HasThanked);

public static class NewsThanksEndpoints
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    [IgnoreETag]
    public static async Task<IResult> List(
        Guid id,
        HttpContext httpContext,
        INewsQueries news,
        IContentLinks links,
        INewsThankQueries thanks,
        IModuleUsers users,
        ISessionQueries sessions,
        TimeProvider timeProvider,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if ((await news.Find(id, timeProvider.GetUtcNow(), httpContext.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }

        var linkMap = await links.Resolve(CoreModule.Descriptor.Key, "news", [id], httpContext.RequestAborted);
        var release = linkMap.GetValueOrDefault(id, []).FirstOrDefault(info =>
            info.Target.ModuleKey == "fansub"
            && info.Target.ResourceKind == "release"
            && info.Target.Version is > 0);
        if (release is null)
        {
            return Results.Json(new NewsThanksResponse(
                null,
                new PageResponse<NewsThankerResponse>(0, 1, 0, DefaultPageSize, []),
                false));
        }

        var target = release.Target;
        var flipper = Flipper.Create(
            page.ToOption(),
            pageSize.ToOption(),
            DefaultPageSize,
            MaxPageSize);
        var total = await thanks.Count(id, target.ResourceId, target.Version!.Value, httpContext.RequestAborted);
        var ids = await thanks.ListUsers(
            id,
            target.ResourceId,
            target.Version.Value,
            checked((int)flipper.Index),
            flipper.Size,
            httpContext.RequestAborted);
        var profiles = await users.Find(ids, httpContext.RequestAborted);
        var thankers = ids
            .Select(userId => profiles.FirstOrDefault(profile => profile.Id == userId))
            .Where(profile => profile is not null)
            .Select(profile => new NewsThankerResponse(profile!.Id, profile.DisplayName))
            .ToArray();

        var current = await httpContext.FindCurrentSession(sessions);
        var hasThanked = await current.Match(
            () => Task.FromResult(false),
            session => thanks.HasThanked(
                id,
                target.ResourceId,
                target.Version.Value,
                session.UserId,
                httpContext.RequestAborted));

        return Results.Json(new NewsThanksResponse(
            release,
            new PageResponse<NewsThankerResponse>(
                total,
                flipper.Index,
                flipper.PageCount(total),
                flipper.Size,
                thankers),
            hasThanked));
    }

    [IgnoreETag]
    public static async Task<IResult> Thank(
        Guid id,
        HttpContext httpContext,
        INewsQueries news,
        IContentLinks links,
        INewsThankQueries thanks,
        ISessionQueries sessions,
        TimeProvider timeProvider)
    {
        if ((await news.Find(id, timeProvider.GetUtcNow(), httpContext.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }

        var current = await httpContext.FindCurrentSession(sessions);
        if (current.IsNone())
        {
            return Results.Unauthorized();
        }

        var session = current.Match(() => throw new InvalidOperationException(), value => value);
        var linkMap = await links.Resolve(CoreModule.Descriptor.Key, "news", [id], httpContext.RequestAborted);
        var release = linkMap.GetValueOrDefault(id, []).FirstOrDefault(info =>
            info.Target.ModuleKey == "fansub"
            && info.Target.ResourceKind == "release"
            && info.Target.Version is > 0);
        if (release is null)
        {
            return Results.NotFound();
        }

        await thanks.Add(id, release.Target.ResourceId, release.Target.Version!.Value, session.UserId, httpContext.RequestAborted);
        return Results.NoContent();
    }
}
