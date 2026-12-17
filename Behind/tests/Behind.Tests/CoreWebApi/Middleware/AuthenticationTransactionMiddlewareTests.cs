using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http.Json;
using Behind.Common.Database;
using Behind.Common.WebApi.Filters;
using Behind.Core.WebApi.Captcha;
using Behind.Core.WebApi.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Behind.Tests.CoreWebApi.Middleware;

public sealed class AuthenticationTransactionMiddlewareTests : IAsyncLifetime
{
    private WebApplication application = null!;
    private HttpClient client = null!;
    private readonly List<bool> transactionsDuringValidation = [];
    private int committed;
    private int rolledBack;

    public sealed record Request([property: Required] string Password, CaptchaResponse? Captcha = null) : ICaptchaRequest;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddScoped<IUnitOfWork>(_ => new TransactionDatabase(
            new DbContextOptionsBuilder().UseSqlite("Data Source=:memory:").Options));
        var captcha = Substitute.For<ICaptchaService>();
        captcha.Verify(Arg.Any<Option<CaptchaResponse>>())
            .Returns(call => call.Arg<Option<CaptchaResponse>>().Match(() => false, response => response.Answer == "valid"));
        builder.Services.AddSingleton(captcha);
        application = builder.Build();
        application.UseMiddleware<AuthenticationTransactionMiddleware>();
        application.MapPut("/profile/password", (Request request, HttpContext context, IUnitOfWork work) =>
            {
                Assert.NotNull(((DbContext)work).Database.CurrentTransaction);
                var transaction = context.Features.Get<AuthenticationTransaction>()!;
                transaction.OnCommitted(() => committed++);
                transaction.OnRolledBack(() => rolledBack++);
                if (request.Password == "conflict")
                {
                    throw new DbUpdateConcurrencyException();
                }
                return request.Password == "rejected" ? Results.BadRequest() : Results.NoContent();
            })
            .AddEndpointFilter(async (context, next) =>
            {
                var work = context.HttpContext.RequestServices.GetRequiredService<IUnitOfWork>();
                transactionsDuringValidation.Add(((DbContext)work).Database.CurrentTransaction is not null);
                return await next(context);
            })
            .AddEndpointFilter<DataAnnotationValidationFilter<Request>>()
            .RequireCaptcha<Request>()
            .RequireAuthenticationTransaction();
        application.MapPost("/sign/in/oidc/redeem", (HttpContext context) =>
            {
                context.Features.Get<AuthenticationTransaction>()!.OnCommitted(() =>
                {
                    Assert.False(context.Response.HasStarted);
                    context.Response.Cookies.Delete("browser-proof");
                });
                return Results.Json(new { accessToken = "committed" });
            })
            .RequireAuthenticationTransaction();
        application.MapGet("/plain", (HttpContext context) =>
                context.Features.Get<AuthenticationTransaction>() is null ? Results.NoContent() : Results.Conflict());
        application.MapGet("/concurrency", ThrowWrappedConcurrency)
            .RequireAuthenticationTransaction(StatusCodes.Status412PreconditionFailed);
        application.MapGet("/concurrency/{sqlState}", ThrowWrappedPostgresConcurrency)
            .RequireAuthenticationTransaction(StatusCodes.Status412PreconditionFailed);
        application.MapGet("/subaccount-conflict/{family}", ThrowWrappedFamilyConflict)
            .WithMetadata(new SubaccountTransactionMetadata())
            .RequireAuthenticationTransaction();
        await application.StartAsync();
        var address = application.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!
            .Addresses.First();
        client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        client.Dispose();
        await application.DisposeAsync();
    }

    [Fact]
    public async Task JsonResponseRemainsBufferedUntilCommitCookiesAreWritten()
    {
        var response = await client.PostAsync("/sign/in/oidc/redeem", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("committed", await response.Content.ReadAsStringAsync());
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("browser-proof="));
    }

    [Theory]
    [InlineData("/profile/password")]
    [InlineData("/profile/password/")]
    [InlineData("/PROFILE/PASSWORD/")]
    public async Task RoutingVariantsShareTheTransactionBoundary(string path)
    {
        var response = await client.PutAsJsonAsync(path, new Request("password", new("id", "valid")));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(1, committed);
        Assert.Equal(0, rolledBack);
        Assert.Equal([false], transactionsDuringValidation);
    }

    [Theory]
    [InlineData("", "valid")]
    [InlineData("password", "invalid")]
    public async Task InvalidBodyAndCaptchaAreRejectedBeforeTheTransaction(string password, string answer)
    {
        var response = await client.PutAsJsonAsync("/profile/password", new Request(password, new("id", answer)));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([false], transactionsDuringValidation);
        Assert.Equal(0, committed);
        Assert.Equal(0, rolledBack);
    }

    [Theory]
    [InlineData("rejected", HttpStatusCode.BadRequest)]
    [InlineData("conflict", HttpStatusCode.Conflict)]
    public async Task FailuresReleaseReservationsWithoutRunningCommitActions(string password, HttpStatusCode status)
    {
        var response = await client.PutAsJsonAsync("/profile/password", new Request(password, new("id", "valid")));
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(0, committed);
        Assert.Equal(1, rolledBack);
    }

    [Fact]
    public async Task RequestsWithoutTransactionMetadataPassThrough()
    {
        var response = await client.GetAsync("/plain");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task WrappedConcurrencyFailureUsesEndpointSpecificStatus()
    {
        var response = await client.GetAsync("/concurrency");
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    [Theory]
    [InlineData("postgres")]
    [InlineData("sqlite-unique")]
    [InlineData("sqlite-busy")]
    [InlineData("sqlite-trigger")]
    public async Task SubaccountConflictFamiliesUseConcurrencyStatus(string family)
    {
        var response = await client.GetAsync($"/subaccount-conflict/{family}");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Theory]
    [InlineData("40001")]
    [InlineData("40P01")]
    public async Task WrappedPostgresConcurrencyFailuresUseEndpointSpecificStatus(string sqlState)
    {
        var response = await client.GetAsync($"/concurrency/{sqlState}");
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
    }

    private static IResult ThrowWrappedConcurrency() =>
        throw new InvalidOperationException("wrapped concurrency failure", new DbUpdateConcurrencyException());

    private static IResult ThrowWrappedPostgresConcurrency(string sqlState) =>
        throw new InvalidOperationException("wrapped postgres concurrency failure",
            new PostgresException("serialization failure", "ERROR", "ERROR", sqlState));

    private static IResult ThrowWrappedFamilyConflict(string family) =>
        throw new InvalidOperationException("wrapped subaccount conflict", family switch
        {
            "postgres" => new PostgresException("Subaccounts allow only one level", "ERROR", "ERROR", "P0001"),
            "sqlite-unique" => new DbUpdateException("duplicate subaccount",
                new Microsoft.Data.Sqlite.SqliteException(
                    "UNIQUE constraint failed: Subaccounts.PrimaryUserId, Subaccounts.UserId", 19, 1555)),
            "sqlite-busy" => new Microsoft.Data.Sqlite.SqliteException("database is locked", 5, 5),
            "sqlite-trigger" => new Microsoft.Data.Sqlite.SqliteException(
                "Subaccounts allow only one level", 19, 1811),
            _ => throw new ArgumentOutOfRangeException(nameof(family))
        });

    private sealed class TransactionDatabase(DbContextOptions options) : DbContext(options), IUnitOfWork
    {
        public IRepository<TAggregate, TKey> GetRepository<TAggregate, TKey>() => throw new NotSupportedException();
        public IHardDeleteRepository<TAggregate, TKey> GetHardDeleteRepository<TAggregate, TKey>() => throw new NotSupportedException();
        public IRestoreRepository<TAggregate, TKey> GetRestoreRepository<TAggregate, TKey>() => throw new NotSupportedException();
    }
}
