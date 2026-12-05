using Behind.Core.Database;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Core.WebApi.WebPush;

public static class NotificationPushRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapNotificationPushEndpoints()
        {
            var group = application.MapGroup("/notifications/push").RequireAuthorization();
            group.MapGet("/config", NotificationPushEndpoints.Config)
                .Produces<NotificationPushEndpoints.PushConfig>().Produces(401);
            group.MapGet("/subscriptions", NotificationPushEndpoints.List)
                .Produces<NotificationPushEndpoints.PushSubscriptionItem[]>().Produces(401);
            group.MapPost("/subscriptions", NotificationPushEndpoints.Subscribe)
                .Produces<NotificationPushEndpoints.PushSubscriptionResult>().Produces(400).Produces(401).Produces(409).Produces(503);
            group.MapDelete("/subscriptions/{id:guid}", NotificationPushEndpoints.Delete)
                .Produces(204).Produces(401).Produces(404).Produces(409);
        }
    }

    extension(IServiceCollection services)
    {
        public IServiceCollection AddNotificationPush()
        {
            services.AddScoped<WebPushStore>();
            services.AddSingleton(_ => new WebPushSender());
            services.AddHostedService<WebPushDispatcher>();
            return services;
        }
    }
}
