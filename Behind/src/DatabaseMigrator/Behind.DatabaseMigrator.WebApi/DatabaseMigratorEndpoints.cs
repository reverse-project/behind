using Behind.Common;
using Microsoft.AspNetCore.Http;

namespace Behind.DatabaseMigrator.WebApi;

public sealed record DatabaseMigratorStatusResponse(
    string State,
    string Stage,
    long RowsCopied,
    Option<string> Error);

public static class DatabaseMigratorEndpoints
{
    public static IResult Status(DatabaseMigrationService service)
    {
        var progress = service.Progress;
        return Results.Json(new DatabaseMigratorStatusResponse(
            progress.State.ToString(),
            progress.Stage,
            progress.RowsCopied,
            progress.Error));
    }

    public static IResult Start(DatabaseMigrationService service) => service.TryStart()
        ? Results.Accepted()
        : Results.Conflict();

    public static IResult Abort(DatabaseMigrationService service) => service.Abort()
        ? Results.Accepted()
        : Results.Conflict();
}
