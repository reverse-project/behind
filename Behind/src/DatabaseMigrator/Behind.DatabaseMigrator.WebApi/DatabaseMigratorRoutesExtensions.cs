using Behind.Common.WebApi.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.DatabaseMigrator.WebApi;

public static class DatabaseMigratorRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapDatabaseMigratorEndpoints(DatabaseMigrationService service)
        {
            var routes = application.MapGroup("")
                .WithMetadata(new ModuleEndpoint(DatabaseMigratorModule.Descriptor.Key));

            routes.MapGet("/database-migrator/status", () => DatabaseMigratorEndpoints.Status(service))
                .RequireAuthorization("RawDatabase.Manage")
                .Produces<DatabaseMigratorStatusResponse>()
                .Produces(401)
                .Produces(403);

            routes.MapPost("/database-migrator/start", () => DatabaseMigratorEndpoints.Start(service))
                .RequireAuthorization("RawDatabase.Manage")
                .Produces(202)
                .Produces(409)
                .Produces(401)
                .Produces(403);

            routes.MapPost("/database-migrator/abort", () => DatabaseMigratorEndpoints.Abort(service))
                .RequireAuthorization("RawDatabase.Manage")
                .Produces(202)
                .Produces(409)
                .Produces(401)
                .Produces(403);
        }
    }
}
