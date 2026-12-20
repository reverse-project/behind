using System.Net;
using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Lib.Net.Http.WebPush;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.WebPush;

public sealed class WebPushDispatcher(
    IServiceScopeFactory scopes, IConfiguration configuration, ILogger<WebPushDispatcher> logger) : BackgroundService
{
    private int _scanOffset;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var settings = NotificationPushEndpoints.Read(configuration);
                if (settings.Enabled && settings.WebPush.Enabled
                    && NotificationPushEndpoints.ValidConfiguration(settings.WebPush))
                {
                    await using var scope = scopes.CreateAsyncScope();
                    await DispatchOnce(scope.ServiceProvider, settings.WebPush, stoppingToken);
                }
                else if (settings.Enabled && settings.WebPush.Enabled)
                {
                    logger.LogError("Web Push is enabled but VAPID configuration is invalid");
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Web Push dispatcher failed");
            }
            var interval = Math.Max(1, NotificationPushEndpoints.Read(configuration).PollIntervalSeconds);
            await Task.Delay(TimeSpan.FromSeconds(interval), stoppingToken);
        }
    }

    public async Task DispatchOnce(IServiceProvider services, WebPushConfiguration settings, CancellationToken cancellationToken)
    {
        var store = services.GetRequiredService<WebPushStore>();
        var sessions = services.GetRequiredService<ISessionQueries>();
        var bans = services.GetRequiredService<IWallOfShameQueries>();
        var approvals = services.GetRequiredService<IUserApprovalQueries>();
        var inbox = services.GetRequiredService<NotificationInbox>();
        var sender = services.GetRequiredService<WebPushSender>();
        var processed = 0;
        var scanSize = Math.Max(1, settings.SubscriptionBatchSize);
        var subscriptions = await store.Enabled(_scanOffset, scanSize, cancellationToken);
        _scanOffset = subscriptions.Count < scanSize ? 0 : _scanOffset + subscriptions.Count;
        foreach (var subscription in subscriptions)
        {
            if (!await IsLiveSession(sessions, bans, approvals, subscription, cancellationToken))
            {
                continue;
            }
            foreach (var notification in await inbox.ListUnreadForUserWithAccess(subscription.UserId, cancellationToken))
            {
                if (processed >= Math.Max(1, settings.BatchSize))
                {
                    return;
                }
                var key = DeliveryKey(notification.Id, subscription.Id.Key);
                var previousDelivery = await store.FindDelivery(key, cancellationToken);
                if (!previousDelivery.IsNone())
                {
                    var delivery = previousDelivery.Match(() => throw new InvalidOperationException(), value => value);
                    if (delivery.Status is not ("sending" or "failed" or "sent" or "cancelled") || delivery.Attempts < 0)
                    {
                        logger.LogError("Web Push delivery {DeliveryId} has an invalid state", key);
                        continue;
                    }
                    if (delivery.Status is "sent" or "cancelled" || delivery.Attempts >= Math.Max(1, settings.MaxAttempts))
                    {
                        continue;
                    }
                    var last = await store.DeliveryVersionTime(delivery, cancellationToken);
                    var delay = delivery.Status == "sending"
                        ? Math.Max(settings.RetryDelaySeconds, settings.DeliveryTimeoutSeconds + 1)
                        : settings.RetryDelaySeconds;
                    if (last.IsNone()
                        || last.Match(() => throw new InvalidOperationException(), value => value)
                        .AddSeconds(Math.Max(1, delay)) > DateTimeOffset.UtcNow)
                    {
                        continue;
                    }
                }
                var nextVersion = previousDelivery.Match(() => 1L, delivery => delivery.Id.Version + 1);
                var attempts = previousDelivery.Match(() => 1, delivery => delivery.Attempts + 1);
                var claimed = new WebPushDeliveryDto(new(key, nextVersion),
                    notification.Id, subscription.Id.Key, "sending", attempts);
                if (!await store.AppendDelivery(claimed, cancellationToken))
                {
                    continue;
                }
                processed++;
                var current = await store.Find(subscription.Id.Key, cancellationToken);
                var live = false;
                if (!current.IsNone())
                {
                    var currentSubscription = current.Match(() => throw new InvalidOperationException(), value => value);
                    live = currentSubscription.Enabled && currentSubscription.Id.Version == subscription.Id.Version
                           && await IsLiveSession(sessions, bans, approvals, currentSubscription, cancellationToken);
                }
                var visible = live
                              && (await inbox.ListUnreadForUserWithAccess(subscription.UserId, cancellationToken))
                                  .Any(item => item.Id == notification.Id);
                if (visible)
                {
                    current = await store.Find(subscription.Id.Key, cancellationToken);
                    visible = false;
                    if (!current.IsNone())
                    {
                        var currentSubscription = current.Match(() => throw new InvalidOperationException(), value => value);
                        visible = currentSubscription.Enabled && currentSubscription.Id.Version == subscription.Id.Version
                                  && await IsLiveSession(sessions, bans, approvals, currentSubscription, cancellationToken);
                    }
                }
                if (!visible)
                {
                    await Save(store, claimed, "cancelled", cancellationToken);
                    continue;
                }
                try
                {
                    await sender.Send(subscription.ToDomain(), settings, cancellationToken);
                }
                catch (PushServiceClientException exception)
                {
                    logger.LogWarning("Web Push delivery {DeliveryId} failed with status {Status}", key, (int)exception.StatusCode);
                    if (exception.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
                    {
                        await store.Disable(subscription.Id.Key, subscription.UserId, cancellationToken, subscription.Id.Version);
                        await Save(store, claimed, "cancelled", cancellationToken);
                    }
                    else
                    {
                        var retryable = exception.StatusCode == HttpStatusCode.TooManyRequests
                                        || (int)exception.StatusCode >= 500;
                        await Save(store, claimed, retryable ? "failed" : "cancelled", cancellationToken);
                    }
                    continue;
                }
                catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException
                                                  && !cancellationToken.IsCancellationRequested)
                {
                    logger.LogWarning("Web Push delivery {DeliveryId} failed: {ErrorType}", key, exception.GetType().Name);
                    await Save(store, claimed, "failed", cancellationToken);
                    continue;
                }
                await Save(store, claimed, "sent", cancellationToken);
            }
        }
    }

    private static async Task Save(
        WebPushStore store,
        WebPushDeliveryDto claimed,
        string status,
        CancellationToken cancellationToken)
    {
        await store.AppendDelivery(
            claimed with { Id = claimed.Id.Key.AtVersion(claimed.Id.Version + 1), Status = status },
            cancellationToken);
    }

    private static Guid DeliveryKey(Guid notification, Guid subscription) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{notification:D}:{subscription:D}")).AsSpan(0, 16));

    private static async Task<bool> IsLiveSession(ISessionQueries sessions, IWallOfShameQueries bans,
        IUserApprovalQueries approvals,
        WebPushSubscriptionDto subscription, CancellationToken cancellationToken)
    {
        var found = await sessions.TryFindByIdWithUserId(subscription.SessionId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var valid = found.Match(() => false, result =>
            result.UserId == subscription.UserId && result.Session is ValidSession session
            && session.User is HumanUser && session.RefreshToken.ExpiresAt > now);
        if (!valid || await approvals.IsPending(subscription.UserId, cancellationToken))
        {
            return false;
        }
        return await bans.FindActiveBan(subscription.UserId, now, cancellationToken) == None;
    }
}
