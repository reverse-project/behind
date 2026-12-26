using Behind.Common;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Behind.Core.WebApi.Middleware;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.WebPush;

public static class NotificationPushEndpoints
{
    public sealed record PushKeys(string P256dh, string Auth);
    public sealed record SubscribeRequest(string Endpoint, PushKeys Keys);
    public sealed record PushConfig(bool Enabled, string PublicKey, int PollIntervalSeconds);
    public sealed record PushSubscriptionItem(Guid Id, long Version, string Endpoint);
    public sealed record PushSubscriptionResult(Guid Id, long Version);

    [IgnoreETag]
    public static async Task<IResult> Config(HttpContext http, ISessionQueries sessions, IConfiguration configuration)
    {
        http.Response.Headers.CacheControl = "no-store";
        if ((await Human(http, sessions)).IsNone())
        {
            return Results.Unauthorized();
        }
        var settings = Read(configuration);
        var enabled = settings.IsValid && settings.Enabled && settings.WebPush.Enabled && ValidConfiguration(settings.WebPush);
        return Results.Ok(new PushConfig(enabled, enabled ? settings.WebPush.PublicKey : "",
            Math.Max(1, settings.PollIntervalSeconds)));
    }

    [IgnoreETag]
    public static async Task<IResult> List(HttpContext http, ISessionQueries sessions, WebPushStore store)
    {
        http.Response.Headers.CacheControl = "no-store";
        var identity = await Human(http, sessions);
        if (identity.IsNone())
        {
            return Results.Unauthorized();
        }
        var current = identity.Match(() => throw new InvalidOperationException(), value => value);
        var items = await store.ForUser(current.UserId, http.RequestAborted);
        return Results.Ok(items.Select(item => new PushSubscriptionItem(item.Id.Key, item.Id.Version, item.Endpoint)).ToArray());
    }

    [IgnoreETag]
    public static async Task<IResult> Subscribe(SubscribeRequest request, HttpContext http, ISessionQueries sessions,
        WebPushStore store, IConfiguration configuration)
    {
        http.Response.Headers.CacheControl = "no-store";
        var identity = await Human(http, sessions);
        if (identity.IsNone())
        {
            return Results.Unauthorized();
        }
        var current = identity.Match(() => throw new InvalidOperationException(), value => value);
        var settings = Read(configuration);
        if (!settings.IsValid || !settings.Enabled || !settings.WebPush.Enabled || !ValidConfiguration(settings.WebPush))
        {
            return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (request is null || request.Keys is null
            || !WebPushValidation.Endpoint(request.Endpoint, settings.WebPush, out var endpoint)
            || !WebPushValidation.Keys(request.Keys.P256dh, request.Keys.Auth))
        {
            return Results.BadRequest();
        }
        var canonical = endpoint.AbsoluteUri;
        var result = await store.Register(current.UserId, current.SessionId,
            canonical, request.Keys.P256dh, request.Keys.Auth, http.RequestAborted);
        return result.Match<IResult>(
            () => Results.Conflict(),
            subscription => Results.Ok(new PushSubscriptionResult(subscription.Id.Key, subscription.Id.Version)));
    }

    [IgnoreETag]
    public static async Task<IResult> Delete(Guid id, long version, HttpContext http, ISessionQueries sessions, WebPushStore store)
    {
        http.Response.Headers.CacheControl = "no-store";
        var identity = await Human(http, sessions);
        if (identity.IsNone())
        {
            return Results.Unauthorized();
        }
        var current = identity.Match(() => throw new InvalidOperationException(), value => value);
        var found = await store.Find(id, http.RequestAborted);
        if (found.IsNone())
        {
            return Results.NotFound();
        }
        var subscription = found.Match(() => throw new InvalidOperationException(), value => value);
        if (subscription.UserId != current.UserId)
        {
            return Results.NotFound();
        }
        if (subscription.Id.Version != version)
        {
            return Results.Conflict();
        }
        return await store.Disable(id, current.UserId, http.RequestAborted, version)
            ? Results.NoContent() : Results.Conflict();
    }

    internal static NotificationsConfiguration Read(IConfiguration configuration) =>
        configuration.GetSection(NotificationsConfiguration.SectionName).Get<NotificationsConfiguration>()
        ?? new NotificationsConfiguration();

    internal static bool ValidConfiguration(WebPushConfiguration settings)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(settings.Subject)
                || settings.Subject.Any(character => char.IsControl(character) || character is '"' or '\\')
                || !Uri.TryCreate(settings.Subject, UriKind.Absolute, out var subject)
                || subject.Scheme is not ("mailto" or "https")
                || !WebPushValidation.VapidKeys(settings.PublicKey, settings.PrivateKey))
            {
                return false;
            }
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static async Task<Option<(Guid UserId, Guid SessionId)>> Human(HttpContext http, ISessionQueries sessions)
    {
        var claims = http.User.SessionClaims;
        return await claims.Match(
            () => Task.FromResult<Option<(Guid UserId, Guid SessionId)>>(None),
            async current =>
            {
                var found = await sessions.TryFindByIdWithUserId(current.SessionId, http.RequestAborted);
                return found.Match(
                    () => None,
                    result => result.Session is ValidSession valid && valid.User is HumanUser
                              && valid.RejectionFor(current.Nonce, DateTimeOffset.UtcNow) == None
                        ? Some((result.UserId, current.SessionId)) : None);
            });
    }
}
