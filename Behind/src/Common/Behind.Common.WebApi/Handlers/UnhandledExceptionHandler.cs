using System.Data.Common;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Behind.Common.WebApi.Handlers;

public sealed class UnhandledExceptionHandler(ILogger<UnhandledExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var isConcurrencyFailure = IsConcurrencyFailure(exception);
        var statusCode = isConcurrencyFailure
            ? StatusCodes.Status409Conflict
            : StatusCodes.Status500InternalServerError;
        context.Response.StatusCode = statusCode;
        if (isConcurrencyFailure)
        {
            logger.LogWarning(exception, "Request conflicted with concurrent database changes");
        }
        else
        {
            logger.LogError(exception, "Unhandled exception processing request");
        }

        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = statusCode,
            Title = isConcurrencyFailure ? "Conflict" : "Internal Server Error"
        }, cancellationToken);

        return true;
    }

    private static bool IsConcurrencyFailure(Exception exception) =>
        exception is DbException { SqlState: "40001" or "40P01" }
        || exception.InnerException is { } inner && IsConcurrencyFailure(inner);
}
