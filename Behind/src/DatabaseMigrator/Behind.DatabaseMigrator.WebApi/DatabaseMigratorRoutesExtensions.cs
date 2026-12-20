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
            application.MapGet("/database-migrator/status", () => DatabaseMigratorEndpoints.Status(service))
                .RequireAuthorization("RawDatabase.Manage")
                .Produces<DatabaseMigratorStatusResponse>()
                .Produces(401)
                .Produces(403);

            application.MapPost("/database-migrator/start", () => DatabaseMigratorEndpoints.Start(service))
                .RequireAuthorization("RawDatabase.Manage")
                .Produces(202)
                .Produces(409);

            application.MapPost("/database-migrator/abort", () => DatabaseMigratorEndpoints.Abort(service))
                .RequireAuthorization("RawDatabase.Manage")
                .Produces(202)
                .Produces(409);
        }
    }
}
