using System.Security.Claims;
using Behind.Core.Database.Queries;
using Behind.Core.Database;
using Behind.Core.WebApi.Middleware;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Http;

namespace Behind.Tests.CoreWebApi.Middleware;

public sealed class DeletedRecordsVisibilityMiddlewareTests : IDisposable
{
    private const string Email = "viewer@test.com";

    private readonly ISessionQueries _sessions = Substitute.For<ISessionQueries>();
    private readonly Guid _sessionId = Guid.NewGuid();

    private readonly TestDbContextFactory _factory = new();
    private readonly CapturingLogger<DeletedRecordsVisibilityMiddleware> _logger = new();

    public void Dispose() => _factory.Dispose();

    private async Task SeedUserWithGrantAsync(string grant)
    {
        await using var seed = _factory.CreateContext();
        var userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, Email);
        _sessions.TryFindByIdWithUserId(_sessionId, Arg.Any<CancellationToken>()).Returns(
            Some<(Session, Guid)>((new ValidSession(AccessToken.Create(new GuestUser(None)),
                RefreshToken.Create(new GuestUser(None)), "ip", "agent"), userId)));
        var roleId = await DatabaseSeedHelper.SeedUserRoleAsync(seed, "role");
        var grantId = await DatabaseSeedHelper.SeedGrantAsync(seed, grant);
        await DatabaseSeedHelper.AssignRoleToUserAsync(seed, userId, roleId);
        await DatabaseSeedHelper.AssignGrantToRoleAsync(seed, roleId, grantId);
    }

    private DefaultHttpContext Authenticated(string email) =>
        new() { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim("session_id", _sessionId.ToString())], "test")) };

    private async Task<(bool DuringRequest, bool AfterRequest)> InvokeAsync(DefaultHttpContext context)
    {
        var duringRequest = false;
        await using var db = _factory.CreateContext();
        var middleware = new DeletedRecordsVisibilityMiddleware(_ =>
        {
            duringRequest = db.SoftDelete.IncludesDeleted;
            return Task.CompletedTask;
        }, _logger);

        await middleware.InvokeAsync(context, db, _sessions, new AccessQueries(db));

        return (duringRequest, db.SoftDelete.IncludesDeleted);
    }

    [Fact]
    public async Task InvokeAsync_UserWithViewDeletedGrant_LogsDebug()
    {
        await SeedUserWithGrantAsync(DomainConstants.ViewDeletedGrant);

        await InvokeAsync(Authenticated(Email));

        Assert.Equal(LogLevel.Debug, Assert.Single(_logger.Entries).Level);
    }

    [Fact]
    public async Task InvokeAsync_UserWithoutViewDeletedGrant_LogsNothing()
    {
        await SeedUserWithGrantAsync("read");

        await InvokeAsync(Authenticated(Email));

        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task InvokeAsync_UserWithViewDeletedGrant_IncludesDeletedOnlyDuringRequest()
    {
        await SeedUserWithGrantAsync(DomainConstants.ViewDeletedGrant);

        var (during, after) = await InvokeAsync(Authenticated(Email));

        Assert.True(during);
        Assert.False(after);
    }

    [Fact]
    public async Task InvokeAsync_UserWithoutViewDeletedGrant_DoesNotIncludeDeleted()
    {
        await SeedUserWithGrantAsync("read");

        var (during, _) = await InvokeAsync(Authenticated(Email));

        Assert.False(during);
    }

    [Fact]
    public async Task InvokeAsync_AnonymousRequest_DoesNotIncludeDeleted()
    {
        await SeedUserWithGrantAsync(DomainConstants.ViewDeletedGrant);

        var (during, _) = await InvokeAsync(new DefaultHttpContext());

        Assert.False(during);
    }

    [Fact]
    public async Task InvokeAsync_AuthenticatedRequestWithoutSession_DoesNotIncludeDeleted()
    {
        _sessions.TryFindByIdWithUserId(_sessionId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<(Session, Guid)>>(None));

        var (during, _) = await InvokeAsync(Authenticated(Email));

        Assert.False(during);
        await _sessions.Received(1)
            .TryFindByIdWithUserId(_sessionId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task InvokeAsync_InvalidatedSession_DoesNotIncludeDeleted()
    {
        _sessions.TryFindByIdWithUserId(_sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((new InvalidSession(None, Some(DateTimeOffset.UtcNow)), Guid.NewGuid())));

        var (during, after) = await InvokeAsync(Authenticated(Email));

        Assert.False(during);
        Assert.False(after);
        Assert.Empty(_logger.Entries);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-guid")]
    public async Task InvokeAsync_MissingOrMalformedSessionClaim_DoesNotQuerySessions(string? claim)
    {
        var claims = claim is null ? Array.Empty<Claim>() : [new Claim("session_id", claim)];
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"))
        };

        var (during, after) = await InvokeAsync(context);

        Assert.False(during);
        Assert.False(after);
        await _sessions.DidNotReceiveWithAnyArgs().TryFindByIdWithUserId(default, default);
    }

    [Fact]
    public void Email_RequiresAnAuthenticatedIdentityAndEmailClaim()
    {
        Assert.True(new ClaimsPrincipal().Email.IsNone());
        Assert.True(new ClaimsPrincipal(new ClaimsIdentity([
            new Claim(ClaimTypes.Email, Email)
        ])).Email.IsNone());
        Assert.True(Authenticated(Email).User.Email.Match(() => false, email => email == Email));
        Assert.True(new ClaimsPrincipal(new ClaimsIdentity([], "test")).Email.IsNone());
    }

    [Fact]
    public async Task InvokeAsync_NextThrows_ReleasesTheSwitch()
    {
        await SeedUserWithGrantAsync(DomainConstants.ViewDeletedGrant);
        await using var db = _factory.CreateContext();
        var middleware = new DeletedRecordsVisibilityMiddleware(
            _ => throw new InvalidOperationException(),
            NullLogger<DeletedRecordsVisibilityMiddleware>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            middleware.InvokeAsync(Authenticated(Email), db, _sessions, new AccessQueries(db)));

        Assert.False(db.SoftDelete.IncludesDeleted);
    }
}
