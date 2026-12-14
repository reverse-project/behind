using Behind.Common;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Common.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Configuration;
using System.Text.Json.Serialization;

namespace Behind.Core.WebApi.Endpoints;

public static class NotificationEndpoints
{
    public sealed record ActionRequest([property: JsonRequired] long Version);

    [IgnoreETag]
    public static async Task<IResult> List(HttpContext http, IModuleIdentity identity, NotificationInbox inbox,
        IConfiguration configuration, [FromQuery] string folder = "inbox", [FromQuery] int page = 1,
        [FromQuery] int? pageSize = null)
    {
        http.Response.Headers.CacheControl = "no-store";
        var user = await identity.UserId(http);
        if (user.IsNone())
        {
            return Results.Unauthorized();
        }
        var userId = user.Match(() => throw new InvalidOperationException(), value => value);

        var settings = configuration.GetSection(NotificationsConfiguration.SectionName).Get<NotificationsConfiguration>()
                       ?? new NotificationsConfiguration();
        if (!settings.Enabled)
        {
            return Results.NotFound();
        }
        if (!settings.IsValid)
        {
            return Results.BadRequest();
        }
        var size = pageSize ?? settings.PageSize;
        if (folder is not ("inbox" or "archived") || page < 1 || size < 1 || size > settings.MaxPageSize)
        {
            return Results.BadRequest();
        }

        return Results.Ok(await inbox.List(http, userId, folder, page, size, http.RequestAborted));
    }

    [IgnoreETag]
    public static async Task<IResult> Action(Guid id, ActionRequest request, HttpContext http,
        IModuleIdentity identity, NotificationInbox inbox, IConfiguration configuration)
    {
        http.Response.Headers.CacheControl = "no-store";
        var user = await identity.UserId(http);
        if (user.IsNone())
        {
            return Results.Unauthorized();
        }
        var userId = user.Match(() => throw new InvalidOperationException(), value => value);
        var settings = configuration.GetSection(NotificationsConfiguration.SectionName).Get<NotificationsConfiguration>()
                       ?? new NotificationsConfiguration();
        if (!settings.Enabled)
        {
            return Results.NotFound();
        }
        if (!settings.IsValid)
        {
            return Results.BadRequest();
        }

        if (request.Version < 0)
        {
            return Results.BadRequest();
        }
        var action = http.Request.Path.Value!.Split('/')[^1];
        var result = await inbox.Change(http, userId, id, request.Version, action, http.RequestAborted);
        return Results.StatusCode(result);
    }
}
