using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Behind.Core.WebApi.Middleware;

public sealed class SqliteConcurrencyExceptionHandler(
    ILogger<SqliteConcurrencyExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (!IsLockFailure(exception))
        {
            return false;
        }

        logger.LogWarning(exception, "Request conflicted with concurrent SQLite database writes");
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Conflict"
        }, cancellationToken);

        return true;
    }

    private static bool IsLockFailure(Exception exception) =>
        exception is SqliteException { SqliteErrorCode: 5 or 6 }
        || exception.InnerException is { } inner && IsLockFailure(inner);
}
