using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.Core.WebApi.Endpoints;

public static class NotificationRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapNotificationEndpoints()
        {
            var group = application.MapGroup("/notifications").RequireAuthorization();
            group.MapGet("", NotificationEndpoints.List)
                .Produces<NotificationPage>().Produces(400).Produces(401).Produces(404);
            foreach (var action in new[] { "read", "archive", "restore" })
            {
                group.MapPost("/{id:guid}/" + action, NotificationEndpoints.Action)
                    .Produces(204).Produces(400).Produces(401).Produces(404).Produces(409);
            }
        }
    }
}
