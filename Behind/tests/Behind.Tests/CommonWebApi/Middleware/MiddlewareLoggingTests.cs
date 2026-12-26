using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi.Handlers;
using Behind.Common.WebApi.Middleware;
using Behind.Core.WebApi.Middleware;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Behind.Tests.CommonWebApi.Middleware;

public class MiddlewareLoggingTests
{
    private sealed record Payload([property: System.ComponentModel.DataAnnotations.Required] string? Name);

    [Fact]
    public async Task CorrelationId_WithoutHeader_LogsDebugWithGeneratedId()
    {
        var logger = new CapturingLogger<CorrelationIdMiddleware>();
        var context = new DefaultHttpContext();

        await new CorrelationIdMiddleware(_ => Task.CompletedTask, CorrelationIdOptions.Default, logger)
            .InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Equal(
            context.CorrelationId.Match<string?>(() => null, value => value),
            entry.State["CorrelationId"]);
        Assert.Equal("missing", entry.State["HeaderState"]);
    }

    [Fact]
    public async Task CorrelationId_WithValidHeader_LogsDebugWithReusedId()
    {
        var logger = new CapturingLogger<CorrelationIdMiddleware>();
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdOptions.DefaultHeaderName] = "order-42";

        await new CorrelationIdMiddleware(_ => Task.CompletedTask, CorrelationIdOptions.Default, logger)
            .InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Equal("order-42", entry.State["CorrelationId"]);
    }

    [Fact]
    public async Task CorrelationId_WithInvalidHeader_LogsWarning()
    {
        var logger = new CapturingLogger<CorrelationIdMiddleware>();
        var context = new DefaultHttpContext();
        context.Request.Headers[CorrelationIdOptions.DefaultHeaderName] = "not valid!";

        await new CorrelationIdMiddleware(_ => Task.CompletedTask, CorrelationIdOptions.Default, logger)
            .InvokeAsync(context);

        var entry = logger.Single(LogLevel.Warning);
        Assert.Equal("invalid", entry.State["HeaderState"]);
    }

    [Fact]
    public async Task ETag_NotAllowedMethod_LogsDebugSkip()
    {
        var logger = new CapturingLogger<ETagMiddleware>();
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/users";

        await new ETagMiddleware(_ => Task.CompletedTask, ETagOptions.Default, logger).InvokeAsync(context);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Debug, entry.Level);
        Assert.Equal("/users", entry.State["Path"]);
    }

    [Fact]
    public async Task ETag_MatchingIfNoneMatch_LogsDebugWithStatus()
    {
        var logger = new CapturingLogger<ETagMiddleware>();
        var body = System.Text.Encoding.UTF8.GetBytes("hello");
        var etag = $"\"{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(body))}\"";
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        context.Request.Method = HttpMethods.Get;
        context.Request.Headers.IfNoneMatch = etag;

        await new ETagMiddleware(
            ctx => ctx.Response.Body.WriteAsync(body).AsTask(),
            ETagOptions.Default,
            logger).InvokeAsync(context);

        var entry = logger.Single(LogLevel.Debug);
        Assert.Equal(etag, entry.State["ETag"]);
        Assert.Equal(StatusCodes.Status304NotModified, entry.State["StatusCode"]);
    }

    [Fact]
    public async Task BadRequestHandler_BadHttpRequest_LogsWarningWithException()
    {
        var logger = new CapturingLogger<BadRequestExceptionHandler>();
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        var exception = new BadHttpRequestException("bad");

        var handled = await new BadRequestExceptionHandler(logger)
            .TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        Assert.Same(exception, logger.Single(LogLevel.Warning).Exception);
    }

    [Fact]
    public async Task BadRequestHandler_OtherException_LogsDebugAndDoesNotHandle()
    {
        var logger = new CapturingLogger<BadRequestExceptionHandler>();

        var handled = await new BadRequestExceptionHandler(logger)
            .TryHandleAsync(new DefaultHttpContext(), new InvalidOperationException(), CancellationToken.None);

        Assert.False(handled);
        Assert.Equal("InvalidOperationException", Assert.Single(logger.Entries).State["ExceptionType"]);
    }

    [Fact]
    public async Task UnhandledExceptionHandler_AnyException_AnswersInternalServerError()
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        var logger = new CapturingLogger<UnhandledExceptionHandler>();

        var handled = await new UnhandledExceptionHandler(logger)
            .TryHandleAsync(context, new UnauthorizedAccessException(), CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
        Assert.Single(logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Theory]
    [InlineData("40001", false)]
    [InlineData("40P01", false)]
    [InlineData("40001", true)]
    [InlineData("40P01", true)]
    public async Task UnhandledExceptionHandler_DatabaseConcurrencyFailure_AnswersConflict(
        string sqlState, bool wrapped)
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        var logger = new CapturingLogger<UnhandledExceptionHandler>();
        Exception exception = new PostgresException("Serialization failure", "ERROR", "ERROR", sqlState);
        if (wrapped)
        {
            exception = new DbUpdateException(
                "The database operation conflicted with a concurrent transaction.", exception);
        }

        var handled = await new UnhandledExceptionHandler(logger)
            .TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        Assert.Same(exception, logger.Single(LogLevel.Warning).Exception);
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(6, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public async Task SqliteConcurrencyExceptionHandler_LockFailure_AnswersConflict(
        int sqliteErrorCode, bool wrapped)
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        var logger = new CapturingLogger<SqliteConcurrencyExceptionHandler>();
        Exception exception = new SqliteException("database is locked", sqliteErrorCode, sqliteErrorCode);
        if (wrapped)
        {
            exception = new DbUpdateException(
                "The database operation conflicted with a concurrent transaction.", exception);
        }

        var handled = await new SqliteConcurrencyExceptionHandler(logger)
            .TryHandleAsync(context, exception, CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
        Assert.Same(exception, logger.Single(LogLevel.Warning).Exception);
    }

    [Fact]
    public async Task SqliteConcurrencyExceptionHandlerDoesNotHandleUnrelatedDatabaseErrors()
    {
        var context = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        var logger = new CapturingLogger<SqliteConcurrencyExceptionHandler>();
        var exception = new DbUpdateException("write failed", new SqliteException("constraint", 19, 19));

        Assert.False(await new SqliteConcurrencyExceptionHandler(logger)
            .TryHandleAsync(context, exception, CancellationToken.None));
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
        Assert.Empty(logger.Entries);
    }

    private static EndpointFilterInvocationContext FilterContext(params object?[] arguments) =>
        new DefaultEndpointFilterInvocationContext(new DefaultHttpContext(), arguments);

    [Fact]
    public async Task ValidationFilter_ValidPayload_LogsDebug()
    {
        var logger = new CapturingLogger<DataAnnotationValidationFilter<Payload>>();

        await new DataAnnotationValidationFilter<Payload>(logger)
            .InvokeAsync(FilterContext(new Payload("ada")), _ => ValueTask.FromResult<object?>(null));

        Assert.Equal(LogLevel.Debug, Assert.Single(logger.Entries).Level);
    }

    [Fact]
    public async Task ValidationFilter_InvalidPayload_LogsWarningWithInvalidMembers()
    {
        var logger = new CapturingLogger<DataAnnotationValidationFilter<Payload>>();

        await new DataAnnotationValidationFilter<Payload>(logger)
            .InvokeAsync(FilterContext(new Payload(null)), _ => ValueTask.FromResult<object?>(null));

        Assert.Equal(["Name"], (string[])logger.Single(LogLevel.Warning).State["InvalidMembers"]!);
    }

    [Fact]
    public async Task ValidationFilter_MissingPayload_LogsWarning()
    {
        var logger = new CapturingLogger<DataAnnotationValidationFilter<Payload>>();

        await new DataAnnotationValidationFilter<Payload>(logger)
            .InvokeAsync(FilterContext(), _ => ValueTask.FromResult<object?>(null));

        Assert.Equal(nameof(Payload), logger.Single(LogLevel.Warning).State["RequestType"]);
    }
}
