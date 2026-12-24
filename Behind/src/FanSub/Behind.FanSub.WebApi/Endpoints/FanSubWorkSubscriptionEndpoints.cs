using Behind.Common;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Http;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed record FanSubWorkSubscriptionResponse(bool IsSubscribed);

public static class FanSubWorkSubscriptionEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Get(
        Guid workId, HttpContext http, IModuleIdentity identity, IFanSubContext context,
        FanSubWorkSubscriptions subscriptions)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var user = (await identity.UserId(http)).ToNullable();
        if (user is null)
        {
            return Results.Unauthorized();
        }
        if (!await context.IsVisibleCatalogLinkOwner(CatalogLinkOwnerScope.Work, workId, http.RequestAborted))
        {
            return Results.NotFound();
        }
        return Results.Json(new FanSubWorkSubscriptionResponse(
            await subscriptions.IsSubscribed(user.Value, workId, http.RequestAborted)));
    }

    [IgnoreETag]
    public static async Task<IResult> Add(
        Guid workId, HttpContext http, IModuleIdentity identity, FanSubWorkSubscriptions subscriptions)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var user = (await identity.UserId(http)).ToNullable();
        if (user is null)
        {
            return Results.Unauthorized();
        }
        return await subscriptions.Set(user.Value, workId, true, http.RequestAborted)
            ? Results.NoContent() : Results.NotFound();
    }

    [IgnoreETag]
    public static async Task<IResult> Remove(
        Guid workId, HttpContext http, IModuleIdentity identity, FanSubWorkSubscriptions subscriptions)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var user = (await identity.UserId(http)).ToNullable();
        if (user is null)
        {
            return Results.Unauthorized();
        }
        await subscriptions.Set(user.Value, workId, false, http.RequestAborted);
        return Results.NoContent();
    }
}
