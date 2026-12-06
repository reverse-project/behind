using System.IdentityModel.Tokens.Jwt;
using System.Net;
using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.WebApi.EmailSender;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Identity;
using Behind.Core.WebApi.TwoFactor;
using Behind.Core.WebApi.MagicLinks;
using Behind.Core.WebApi.Middleware;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.Endpoints;

public class SignInMagicLinkEndpointsTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestMagicLink_UsesConfirmationOfTheRequestedAddress(bool confirmed)
    {
        var user = NewUser();
        user.Emails = [new Email("primary@test.com", confirmed ? null : Now),
            new Email("user@test.com", confirmed ? Now : null)];
        Assert.IsType<NoContent>(await RequestLink(user, Some(Settings())));
        if (confirmed)
        {
            await _magicLinks.Received(1).Issue(user.Id, Arg.Any<MagicLink>(), Arg.Any<CancellationToken>());
        }
        else
        {
            await _magicLinks.DidNotReceiveWithAnyArgs().Issue(default, default!, default);
        }
    }

    private static readonly DateTimeOffset Now = new(2026, 1, 10, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Overlap = TimeSpan.FromDays(1);
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(1);
    private static readonly JwtSettings Jwt = new("issuer", "audience", new string('k', 64));
    private static readonly Uuid Actual = Uuid.CreateVersion7(Now.AddHours(-12));
    private static readonly Uuid Old = Uuid.CreateVersion7(Now.AddDays(-31));

    private readonly IMagicLinkCommands _magicLinks = Substitute.For<IMagicLinkCommands>();
    private readonly IMagicLinkQueries _queries = Substitute.For<IMagicLinkQueries>();
    private readonly ISessionCommands _sessions = Substitute.For<ISessionCommands>();
    private readonly IWallOfShameQueries _bans = Substitute.For<IWallOfShameQueries>();
    private readonly ITwoFactorGate _gate = Substitute.For<ITwoFactorGate>();
    private readonly IPasswordResetGrants _grants = Substitute.For<IPasswordResetGrants>();
    private readonly IMagicLinkMailQueue _mailQueue = new MagicLinkMailQueue();
    private readonly TimeProvider _time = new FixedTimeProvider(Now);
    private readonly CapturingLogger<SignInEndpoints> _logger = new();

    private static MagicLinkSettings Settings(Option<Uuid> old = default) =>
        new(Actual, old, Some(TimeSpan.FromDays(30)), Some(Overlap), Some(TimeSpan.FromMinutes(15)), Some(Cooldown));

    private static IMagicLinkSettingsStore StoreOf(Option<MagicLinkSettings> settings) =>
        new MagicLinkSettingsStore(settings);

    private static IOptions<SecurityConfiguration> Security(Option<JwtSettings> jwt) =>
        Options.Create(new SecurityConfiguration(false, None, jwt, None));

    private static ApplicationUser NewUser() =>
        new() { DisplayName = "User", Emails = [new Email("user@test.com", Now)] };

    private static ApplicationUser NewUnconfirmedUser() =>
        new() { DisplayName = "User", Emails = [new Email("user@test.com")] };

    private static UserManager<ApplicationUser> UserManagerFor(ApplicationUser? user)
    {
        var manager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        manager.FindByEmailAsync(Arg.Any<string>()).Returns(user);
        manager.FindByIdAsync(Arg.Any<string>()).Returns(user);
        return manager;
    }

    private static IConfiguration FrontendConfigurationOf(string? url) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(url is null ? [] : new Dictionary<string, string?> { ["Frontend:Url"] = url })
            .Build();

    private static DefaultHttpContext NewHttpContext()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3");
        context.Request.Headers.UserAgent = "unit-test";
        context.Request.Scheme = "https";
        context.Request.Host = new HostString("attacker.invalid");
        context.Request.Headers["X-Forwarded-Host"] = "forwarded-attacker.invalid";
        return context;
    }

    private Task<IResult> RequestLink(
        ApplicationUser? user,
        Option<MagicLinkSettings> settings,
        IConfiguration? configuration = null,
        Option<JwtSettings>? jwt = null,
        MagicLinkFunction function = MagicLinkFunction.SignIn,
        HttpContext? context = null) =>
        SignInEndpoints.RequestMagicLink(
            UserManagerFor(user),
            Security(jwt ?? Some(Jwt)),
            StoreOf(settings),
            _magicLinks,
            _queries,
            _mailQueue,
            configuration ?? FrontendConfigurationOf("https://app.test/"),
            _time,
            context ?? NewHttpContext(),
            _logger,
            new SignInEndpoints.MagicLinkRequest("user@test.com", function));

    private Task<IResult> Redeem(
        ApplicationUser? user,
        Option<MagicLinkSettings> settings,
        string? token,
        Option<JwtSettings>? jwt = null,
        HttpContext? context = null) =>
        SignInEndpoints.SignInMagicLink(
            UserManagerFor(user),
            Security(jwt ?? Some(Jwt)),
            StoreOf(settings),
            _magicLinks,
            _sessions,
            _bans,
            _gate,
            _grants,
            _time,
            context ?? NewHttpContext(),
            _logger,
            new SignInEndpoints.MagicLinkSignInRequest(token!));

    private static string TokenFor(Uuid secret, TokenNonce? nonce = null) =>
        MagicLinkCredential.Create(nonce ?? Guid.NewGuid(), secret, Jwt.SigningKey).Token;

    private List<MagicLinkMail> QueuedMails()
    {
        var mails = new List<MagicLinkMail>();
        while (_mailQueue.Reader.TryRead(out var mail))
        {
            mails.Add(mail);
        }

        return mails;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RequestMagicLink_QueuesMailOnlyAfterSuccessfulCommit(bool commit)
    {
        var context = NewHttpContext();
        await using var transaction = new AuthenticationTransaction(null);
        context.Features.Set(transaction);
        Assert.IsType<NoContent>(await RequestLink(NewUser(), Some(Settings()), context: context));
        Assert.Empty(QueuedMails());
        if (commit)
        {
            await transaction.CommitAsync();
            Assert.Single(QueuedMails());
        }
        else
        {
            await transaction.RollbackAsync();
            Assert.Empty(QueuedMails());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RequestMagicLink_SerializationConflictReturnsNoContentWithoutQueuingMail(bool duringCommit)
    {
        var options = new DbContextOptionsBuilder<ConflictDatabase>()
            .UseSqlite("Data Source=:memory:")
            .AddInterceptors(new CommitConflict()).Options;
        await using var database = new ConflictDatabase(options);
        var context = NewHttpContext();
        context.SetEndpoint(new Endpoint(null,
            new EndpointMetadataCollection(new AuthenticationTransactionMetadata(StatusCodes.Status204NoContent)), null));
        context.Response.Body = new MemoryStream();
        if (!duringCommit)
        {
            _magicLinks.Issue(Arg.Any<Guid>(), Arg.Any<MagicLink>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromException(new Npgsql.PostgresException("serialization conflict", "ERROR", "ERROR", "40001")));
        }
        await new AuthenticationTransactionMiddleware(async http =>
        {
            await http.Features.Get<AuthenticationTransaction>()!.BeginAsync();
            var result = await RequestLink(NewUser(), Some(Settings()), context: http);
            Assert.IsType<NoContent>(result);
            http.Response.StatusCode = StatusCodes.Status204NoContent;
        }).InvokeAsync(context, database);

        Assert.Equal(StatusCodes.Status204NoContent, context.Response.StatusCode);
        Assert.Empty(QueuedMails());
        Assert.Equal(0, context.Response.Body.Length);
    }

    private sealed class CommitConflict : DbTransactionInterceptor
    {
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default) =>
            throw new Npgsql.PostgresException("serialization conflict", "ERROR", "ERROR", "40001");
    }

    private sealed class ConflictDatabase(DbContextOptions<ConflictDatabase> options) : DbContext(options), IUnitOfWork
    {
        public IRepository<TAggregate, TKey> GetRepository<TAggregate, TKey>() => throw new NotSupportedException();
        public IHardDeleteRepository<TAggregate, TKey> GetHardDeleteRepository<TAggregate, TKey>() => throw new NotSupportedException();
        public IRestoreRepository<TAggregate, TKey> GetRestoreRepository<TAggregate, TKey>() => throw new NotSupportedException();
    }

    [Fact]
    public async Task RequestMagicLink_Disabled_ReturnsNotFound()
    {
        var result = await RequestLink(NewUser(), None);

        Assert.IsType<NotFound>(result);
        Assert.Empty(QueuedMails());
    }

    [Fact]
    public async Task RequestMagicLink_WithoutJwtSettings_ReturnsServerError()
    {
        var result = await RequestLink(NewUser(), Some(Settings()), jwt: None);

        Assert.IsType<InternalServerError>(result);
        Assert.Empty(QueuedMails());
    }

    [Fact]
    public async Task RequestMagicLink_UnknownEmail_ReturnsNoContentWithoutSideEffects()
    {
        var result = await RequestLink(null, Some(Settings()));

        Assert.IsType<NoContent>(result);
        await _magicLinks.DidNotReceiveWithAnyArgs().Issue(default, default!, default);
        Assert.Empty(QueuedMails());
    }

    [Fact]
    public async Task RequestMagicLink_WithinCooldown_ReturnsNoContentWithoutIssuingOrMailing()
    {
        var user = NewUser();
        _queries.HasIssuedSince(user.Id, Now - Cooldown, Arg.Any<CancellationToken>()).Returns(true);

        var result = await RequestLink(user, Some(Settings()));

        Assert.IsType<NoContent>(result);
        await _magicLinks.DidNotReceiveWithAnyArgs().Issue(default, default!, default);
        Assert.Empty(QueuedMails());
    }

    [Fact]
    public async Task RequestMagicLink_KnownEmail_LogsInformationWithUserAndExpiry()
    {
        var user = NewUser();

        await RequestLink(user, Some(Settings()));

        var entry = _logger.Single(LogLevel.Information);
        Assert.Equal(user.Id, entry.State["UserId"]);
        Assert.Equal(Now.AddMinutes(15), entry.State["ExpiresAt"]);
        Assert.Equal(true, entry.State["Queued"]);
    }

    [Fact]
    public async Task RequestMagicLink_FullMailQueue_LogsWarning()
    {
        var user = NewUser();
        var queue = Substitute.For<IMagicLinkMailQueue>();
        queue.TryEnqueue(Arg.Any<MagicLinkMail>()).Returns(false);

        await SignInEndpoints.RequestMagicLink(
            UserManagerFor(user),
            Security(Some(Jwt)),
            StoreOf(Some(Settings())),
            _magicLinks,
            _queries,
            queue,
            FrontendConfigurationOf("https://app.test/"),
            _time,
            NewHttpContext(),
            _logger,
            new SignInEndpoints.MagicLinkRequest("user@test.com"));

        Assert.Equal(false, _logger.Single(LogLevel.Warning).State["Queued"]);
    }

    [Fact]
    public async Task RequestMagicLink_UnknownEmail_LogsDebugOnly()
    {
        await RequestLink(null, Some(Settings()));

        Assert.Equal(LogLevel.Debug, Assert.Single(_logger.Entries).Level);
    }

    [Fact]
    public async Task RequestMagicLink_WithinCooldown_LogsDebugWithUser()
    {
        var user = NewUser();
        _queries.HasIssuedSince(user.Id, Now - Cooldown, Arg.Any<CancellationToken>()).Returns(true);

        await RequestLink(user, Some(Settings()));

        Assert.Equal(user.Id, _logger.Single(LogLevel.Debug).State["UserId"]);
        Assert.False(_logger.Has(LogLevel.Information));
    }

    [Fact]
    public async Task RequestMagicLink_Disabled_LogsWarning()
    {
        await RequestLink(NewUser(), None);

        Assert.Equal(LogLevel.Warning, Assert.Single(_logger.Entries).Level);
    }

    [Fact]
    public async Task RequestMagicLink_WithoutJwtSettings_LogsErrorWithOperation()
    {
        await RequestLink(NewUser(), Some(Settings()), jwt: None);

        Assert.Equal(nameof(SignInEndpoints.RequestMagicLink), _logger.Single(LogLevel.Error).State["Operation"]);
    }

    [Fact]
    public async Task SignInMagicLink_MalformedToken_LogsWarning()
    {
        await Redeem(NewUser(), Some(Settings()), "garbage");

        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Warning);
    }

    [Fact]
    public async Task SignInMagicLink_AlreadyConsumedOrExpired_LogsWarning()
    {
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<MagicLinkRedemption>>(None));

        await Redeem(NewUser(), Some(Settings()), TokenFor(Actual));

        Assert.Contains("already used", _logger.Single(LogLevel.Warning).Message);
    }

    [Fact]
    public async Task SignInMagicLink_UserNoLongerExists_LogsWarningWithUserId()
    {
        var userId = Guid.NewGuid();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(userId, MagicLinkFunction.SignIn))));

        await Redeem(null, Some(Settings()), TokenFor(Actual));

        Assert.Equal(userId, _logger.Single(LogLevel.Warning).State["UserId"]);
    }

    [Fact]
    public async Task SignInMagicLink_ValidToken_LogsInformationWithSessionAndUser()
    {
        var user = NewUser();
        var sessionId = Guid.NewGuid();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));
        _sessions.CreateForUserId(Arg.Any<Guid>(), Arg.Any<ValidSession>(), Arg.Any<CancellationToken>())
            .Returns(sessionId);

        await Redeem(user, Some(Settings()), TokenFor(Actual));

        var entry = _logger.Single(LogLevel.Information);
        Assert.Equal(sessionId, entry.State["SessionId"]);
        Assert.Equal(user.Id, entry.State["UserId"]);
    }

    [Fact]
    public async Task SignInMagicLink_BannedUser_LogsWarningWithUserId()
    {
        var user = NewUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));
        _bans.FindActiveBan(user.Id, Now, Arg.Any<CancellationToken>())
            .Returns(Some(new IWallOfShameQueries.ActiveBan("abuse", None)));

        await Redeem(user, Some(Settings()), TokenFor(Actual));

        Assert.Equal(user.Id, _logger.Single(LogLevel.Warning).State["UserId"]);
        Assert.False(_logger.Has(LogLevel.Information));
    }

    [Fact]
    public async Task RequestMagicLink_KnownEmail_IssuesLinkAndQueuesSignedToken()
    {
        var user = NewUser();
        MagicLink? issued = null;
        await _magicLinks.Issue(
            user.Id,
            Arg.Do<MagicLink>(link => issued = link),
            Arg.Any<CancellationToken>());

        var result = await RequestLink(user, Some(Settings()), FrontendConfigurationOf("https://app.test/"));

        Assert.IsType<NoContent>(result);
        Assert.NotNull(issued);
        Assert.Equal(Now.AddMinutes(15), issued.ExpiresAt);
        var mail = Assert.Single(QueuedMails());
        Assert.Equal("user@test.com", mail.Email);
        Assert.StartsWith($"https://app.test/#{MagicLinkExtensions.SignInRoute}?{MagicLinkExtensions.TokenParameter}=", mail.Link);
        var token = Uri.UnescapeDataString(mail.Link[(mail.Link.IndexOf('=') + 1)..]);
        var credential = MagicLinkCredential.TryParse(token).Match(() => throw new InvalidOperationException(), parsed => parsed);
        Assert.Equal(issued.Nonce, credential.Nonce);
        Assert.True(credential.IsSignedBy([Actual], Jwt.SigningKey));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a URL")]
    [InlineData("/relative")]
    [InlineData("//attacker.invalid")]
    [InlineData("javascript:alert(1)")]
    [InlineData("file:///tmp/frontend")]
    [InlineData("https://user:password@app.test/")]
    [InlineData("https://app.test/?redirect=attacker.invalid")]
    [InlineData("https://app.test/#/other")]
    public async Task RequestMagicLink_InvalidFrontendUrl_NeverIssuesOrQueuesCredentials(string? url)
    {
        foreach (var function in new[] { MagicLinkFunction.SignIn, MagicLinkFunction.LostPassword })
        {
            var result = await RequestLink(NewUser(), Some(Settings()), FrontendConfigurationOf(url), function: function);

            Assert.IsType<InternalServerError>(result);
        }

        await _magicLinks.DidNotReceiveWithAnyArgs().Issue(default, default!, default);
        Assert.Empty(QueuedMails());
        Assert.All(_logger.Entries, entry => Assert.Equal(LogLevel.Error, entry.Level));
        Assert.Equal(2, _logger.Entries.Count);
    }

    [Theory]
    [InlineData(MagicLinkFunction.SignIn, "https://app.test/frontend/")]
    [InlineData(MagicLinkFunction.LostPassword, "https://app.test/frontend/")]
    [InlineData(MagicLinkFunction.SignIn, "http://localhost:5000/")]
    [InlineData(MagicLinkFunction.LostPassword, "http://localhost:5000/")]
    public async Task RequestMagicLink_UsesOnlyConfiguredOriginAndPath(MagicLinkFunction function, string url)
    {
        var result = await RequestLink(NewUser(), Some(Settings()),
            FrontendConfigurationOf(url), function: function);

        Assert.IsType<NoContent>(result);
        var mail = Assert.Single(QueuedMails());
        Assert.Equal(function, mail.Function);
        Assert.StartsWith($"{url}#{MagicLinkExtensions.SignInRoute}?", mail.Link);
        Assert.DoesNotContain("attacker.invalid", mail.Link);
    }

    [Fact]
    public async Task RequestMagicLink_UsesReloadedCanonicalUrl()
    {
        var configuration = FrontendConfigurationOf("https://app.test/");
        await RequestLink(NewUser(), Some(Settings()), configuration);
        configuration["Frontend:Url"] = "https://new-app.test/frontend/";
        await RequestLink(NewUser(), Some(Settings()), configuration);
        configuration["Frontend:Url"] = null;
        Assert.IsType<InternalServerError>(await RequestLink(NewUser(), Some(Settings()), configuration));

        var mails = QueuedMails();
        Assert.Equal(2, mails.Count);
        Assert.StartsWith("https://app.test/#", mails[0].Link);
        Assert.StartsWith("https://new-app.test/frontend/#", mails[1].Link);
    }

    [Fact]
    public async Task RequestMagicLink_MissingFrontendUrl_UnknownEmailAlsoReturnsServerError()
    {
        var result = await RequestLink(null, Some(Settings()), FrontendConfigurationOf(null));

        Assert.IsType<InternalServerError>(result);
        Assert.Empty(QueuedMails());
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task SignInMagicLink_WithoutJwtSettings_ReturnsServerError()
    {
        var result = await Redeem(NewUser(), Some(Settings()), TokenFor(Actual), None);

        Assert.IsType<InternalServerError>(result);
    }

    [Fact]
    public async Task SignInMagicLink_Disabled_ReturnsNotFound()
    {
        var result = await Redeem(NewUser(), None, TokenFor(Actual));

        Assert.IsType<NotFound>(result);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("garbage")]
    public async Task SignInMagicLink_MalformedToken_ReturnsUnauthorized(string? token)
    {
        var result = await Redeem(NewUser(), Some(Settings()), token);

        Assert.IsType<UnauthorizedHttpResult>(result);
        await _magicLinks.DidNotReceiveWithAnyArgs().Consume(default!, default, default);
    }

    [Fact]
    public async Task SignInMagicLink_ForgedSignature_IsRejectedBeforeConsumingLink()
    {
        var forged = TokenFor(Uuid.CreateVersion7(Now));

        var result = await Redeem(NewUser(), Some(Settings()), forged);

        Assert.IsType<UnauthorizedHttpResult>(result);
        await _magicLinks.DidNotReceiveWithAnyArgs().Consume(default!, default, default);
    }

    [Fact]
    public async Task SignInMagicLink_SignedWithAnotherPepper_IsRejected()
    {
        var token = MagicLinkCredential.Create(Guid.NewGuid(), Actual, "another-pepper").Token;

        var result = await Redeem(NewUser(), Some(Settings()), token);

        Assert.IsType<UnauthorizedHttpResult>(result);
        await _magicLinks.DidNotReceiveWithAnyArgs().Consume(default!, default, default);
    }

    [Fact]
    public async Task SignInMagicLink_AlreadyConsumedOrExpired_ReturnsUnauthorized()
    {
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<MagicLinkRedemption>>(None));

        var result = await Redeem(NewUser(), Some(Settings()), TokenFor(Actual));

        Assert.IsType<UnauthorizedHttpResult>(result);
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
    }

    [Fact]
    public async Task SignInMagicLink_UserNoLongerExists_ReturnsUnauthorized()
    {
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(Guid.NewGuid(), MagicLinkFunction.SignIn))));

        var result = await Redeem(null, Some(Settings()), TokenFor(Actual));

        Assert.IsType<UnauthorizedHttpResult>(result);
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
    }

    [Fact]
    public async Task SignInMagicLink_ValidToken_ConsumesLinkAndStartsSession()
    {
        var user = NewUser();
        var nonce = new TokenNonce(Guid.NewGuid());
        var sessionId = Guid.NewGuid();
        _magicLinks.Consume(nonce, Now, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));
        _sessions.CreateForUserId(Arg.Any<Guid>(), Arg.Any<ValidSession>(), Arg.Any<CancellationToken>())
            .Returns(sessionId);

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual, nonce));

        var json = Assert.IsType<JsonHttpResult<SignInEndpoints.SignInResponse>>(result);
        var persisted = Assert.IsType<ValidSession>(_sessions.ReceivedCalls().Single().GetArguments()[1]);
        await _sessions.Received(1).CreateForUserId(user.Id, persisted, Arg.Any<CancellationToken>());
        Assert.Equal("10.1.2.3", persisted.RemoteAddress.Value);
        Assert.Equal("unit-test", persisted.UserAgent.Value);
        var access = new JwtSecurityTokenHandler().ReadJwtToken(json.Value!.AccessToken);
        Assert.Equal(sessionId.ToString(), access.Claims.Single(c => c.Type == SessionClaimTypes.SessionId).Value);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task SignInMagicLink_AlertsOnlyWhenTheBoundAddressIsStillConfirmed(bool newlyIssued, bool stillConfirmed)
    {
        var user = NewUser();
        user.Emails = [new Email("other@test.com", Now), new Email("user@test.com", Now)];
        var token = newlyIssued ? await IssueSignInToken(user) : TokenFor(Actual);
        if (!stillConfirmed)
        {
            user.Emails = [new Email("other@test.com", Now), new Email("user@test.com")];
        }

        _magicLinks.Consume(Arg.Any<TokenNonce>(), Now, Arg.Any<CancellationToken>())
            .Returns(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn)));
        var sender = Substitute.For<IEmailSender>();
        await using var services = new ServiceCollection().AddOptions().AddSingleton(sender).BuildServiceProvider();
        await using var transaction = new AuthenticationTransaction(null);
        var context = NewHttpContext();
        context.RequestServices = services;
        context.Features.Set(transaction);

        var result = await Redeem(user, Some(Settings()), token, context: context);

        Assert.IsType<JsonHttpResult<SignInEndpoints.SignInResponse>>(result);
        Assert.Empty(sender.ReceivedCalls());

        await transaction.CommitAsync();

        if (newlyIssued && stillConfirmed)
        {
            await sender.Received(1).SendEmailAsync("user@test.com", "New sign-in to your account",
                Arg.Is<string>(body => body.Contains("Remote IP: 10.1.2.3") && body.Contains("User agent: unit-test")));
            Assert.Single(sender.ReceivedCalls());
        }
        else
        {
            Assert.Empty(sender.ReceivedCalls());
        }
    }

    [Fact]
    public async Task SignInMagicLink_WhenMfaIsRequiredPassesTheBoundAddressAndRedemptionRequestToTheGate()
    {
        var user = NewUser();
        user.Emails = [new Email("other@test.com", Now), new Email("user@test.com", Now)];
        var token = await IssueSignInToken(user);
        var challenge = new TwoFactorChallengeResponse("ticket", [TwoFactorMethod.Totp], false, MagicLinkFunction.SignIn);
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Now, Arg.Any<CancellationToken>())
            .Returns(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn)));
        _gate.ChallengeEmail(user.Id, MagicLinkFunction.SignIn,
                Arg.Any<EmailSignInContext>(), Arg.Any<CancellationToken>())
            .Returns(Some(challenge));
        var context = NewHttpContext();
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.41";
        var sender = Substitute.For<IEmailSender>();
        await using var services = new ServiceCollection().AddSingleton(sender).BuildServiceProvider();
        context.RequestServices = services;

        var result = await Redeem(user, Some(Settings()), token, context: context);

        Assert.Equal(challenge, Assert.IsType<JsonHttpResult<TwoFactorChallengeResponse>>(result).Value);
        await _gate.Received(1).ChallengeEmail(user.Id, MagicLinkFunction.SignIn,
            new EmailSignInContext("user@test.com", "10.1.2.3", "unit-test"), Arg.Any<CancellationToken>());
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
        Assert.Empty(sender.ReceivedCalls());
    }

    private async Task<string> IssueSignInToken(ApplicationUser user)
    {
        Assert.IsType<NoContent>(await RequestLink(user, Some(Settings())));
        var link = Assert.Single(QueuedMails()).Link;
        return Uri.UnescapeDataString(link[(link.IndexOf('=') + 1)..]);
    }

    [Fact]
    public async Task SignInMagicLink_ValidSignInToken_ReportsTheFunctionOfTheLink()
    {
        var user = NewUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));
        _sessions.CreateForUserId(Arg.Any<Guid>(), Arg.Any<ValidSession>(), Arg.Any<CancellationToken>())
            .Returns(Guid.NewGuid());

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual));

        var json = Assert.IsType<JsonHttpResult<SignInEndpoints.SignInResponse>>(result);
        Assert.Equal(MagicLinkFunction.SignIn, json.Value!.Function);
        await _grants.DidNotReceiveWithAnyArgs().Issue(default, default);
    }

    [Fact]
    public async Task SignInMagicLink_LostPasswordToken_IssuesOnlyAPasswordResetGrantAndStartsNoSession()
    {
        var user = NewUser();
        var expires = Now.AddMinutes(10);
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.LostPassword))));
        _grants.Issue(user.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new PasswordResetGrant("grant-token", expires))));
        var httpContext = NewHttpContext();

        var result = await SignInEndpoints.SignInMagicLink(
            UserManagerFor(user), Security(Some(Jwt)), StoreOf(Some(Settings())), _magicLinks, _sessions, _bans,
            _gate, _grants, _time, httpContext, _logger, new SignInEndpoints.MagicLinkSignInRequest(TokenFor(Actual)));

        var json = Assert.IsType<JsonHttpResult<PasswordResetEndpoints.PasswordResetResponse>>(result);
        Assert.Equal("grant-token", json.Value!.ResetToken);
        Assert.Equal(expires, json.Value.Expires);
        Assert.Equal(MagicLinkFunction.LostPassword, json.Value.Function);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl.ToString());
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
    }

    [Fact]
    public async Task SignInMagicLink_LostPasswordTokenWithoutMagicLinkSettingsForTheGrant_StartsNoSession()
    {
        var user = NewUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.LostPassword))));
        _grants.Issue(user.Id, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<PasswordResetGrant>>(None));

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual));

        Assert.IsType<InternalServerError>(result);
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
    }

    [Fact]
    public async Task SignInMagicLink_PasswordResetRedemption_IsRejectedAndStartsNoSession()
    {
        var user = NewUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.PasswordReset))));

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual));

        Assert.IsType<UnauthorizedHttpResult>(result);
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
        await _grants.DidNotReceiveWithAnyArgs().Issue(default, default);
    }

    [Fact]
    public async Task RequestMagicLink_PasswordResetFunction_IsRejectedAndIssuesNothing()
    {
        var user = NewUser();

        var result = await RequestLink(user, Some(Settings()), function: MagicLinkFunction.PasswordReset);

        Assert.IsType<BadRequest>(result);
        await _magicLinks.DidNotReceiveWithAnyArgs().Issue(default, default!, default);
        Assert.Empty(QueuedMails());
    }

    [Fact]
    public async Task SignInMagicLink_WhenASecondFactorIsRequired_ReturnsTheChallengeAndStartsNoSession()
    {
        var user = NewUser();
        var challenge = new TwoFactorChallengeResponse(
            "ticket",
            [TwoFactorMethod.Totp, TwoFactorMethod.Recovery],
            false,
            MagicLinkFunction.LostPassword);
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.LostPassword))));
        _gate.Challenge(user.Id, MagicLinkFunction.LostPassword, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(challenge)));

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual));

        Assert.Equal(challenge, Assert.IsType<JsonHttpResult<TwoFactorChallengeResponse>>(result).Value);
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
    }

    [Fact]
    public async Task SignInMagicLink_BannedUser_IsNotChallenged()
    {
        var user = NewUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));
        _bans.FindActiveBan(user.Id, Now, Arg.Any<CancellationToken>())
            .Returns(Some(new IWallOfShameQueries.ActiveBan("spam", None)));

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual));

        Assert.IsType<JsonHttpResult<SignInEndpoints.BannedResponse>>(result);
        await _gate.DidNotReceiveWithAnyArgs().Challenge(default, default, default);
    }

    [Theory]
    [InlineData(MagicLinkFunction.SignIn)]
    [InlineData(MagicLinkFunction.LostPassword)]
    public async Task RequestMagicLink_IssuesAndQueuesTheLinkWithTheRequestedFunction(MagicLinkFunction function)
    {
        var user = NewUser();
        MagicLink? issued = null;
        await _magicLinks.Issue(
            user.Id,
            Arg.Do<MagicLink>(link => issued = link),
            Arg.Any<CancellationToken>());

        await RequestLink(user, Some(Settings()), function: function);

        Assert.Equal(function, issued!.Function);
        Assert.Equal(function, Assert.Single(QueuedMails()).Function);
    }

    [Fact]
    public async Task SignInMagicLink_BannedUser_ReturnsForbiddenWithTheBanReasonAndStartsNoSession()
    {
        var user = NewUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));
        _bans.FindActiveBan(user.Id, Now, Arg.Any<CancellationToken>())
            .Returns(Some(new IWallOfShameQueries.ActiveBan("abuse", None)));

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual));

        var json = Assert.IsType<JsonHttpResult<SignInEndpoints.BannedResponse>>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, json.StatusCode);
        Assert.Equal("abuse", json.Value!.Reason);
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
    }

    [Fact]
    public async Task SignInMagicLink_UnconfirmedEmail_ReturnsForbiddenAndStartsNoSession()
    {
        var user = NewUnconfirmedUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));

        var result = await Redeem(user, Some(Settings()), TokenFor(Actual));

        var json = Assert.IsType<JsonHttpResult<SignInEndpoints.EmailNotConfirmedResponse>>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, json.StatusCode);
        Assert.Equal(SignInEndpoints.EmailNotConfirmedCode, json.Value!.Code);
        await _sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
    }

    [Fact]
    public async Task SignInMagicLink_OldSecretDuringOverlap_IsStillAccepted()
    {
        var user = NewUser();
        _magicLinks.Consume(Arg.Any<TokenNonce>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Some(new MagicLinkRedemption(user.Id, MagicLinkFunction.SignIn))));
        _sessions.CreateForUserId(Arg.Any<Guid>(), Arg.Any<ValidSession>(), Arg.Any<CancellationToken>())
            .Returns(Guid.NewGuid());

        var result = await Redeem(user, Some(Settings(Some(Old))), TokenFor(Old));

        Assert.IsType<JsonHttpResult<SignInEndpoints.SignInResponse>>(result);
    }

    [Fact]
    public async Task SignInMagicLink_DisablesCachingOfTheTokenResponse()
    {
        var httpContext = NewHttpContext();

        await SignInEndpoints.SignInMagicLink(
            UserManagerFor(NewUser()),
            Security(Some(Jwt)),
            StoreOf(Some(Settings())),
            _magicLinks,
            _sessions,
            _bans,
            _gate,
            _grants,
            _time,
            httpContext,
            NullLogger<SignInEndpoints>.Instance,
            new SignInEndpoints.MagicLinkSignInRequest(string.Empty));

        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl.ToString());
    }

    [Fact]
    public async Task SignInMagicLink_OldSecretAfterOverlap_IsRejected()
    {
        var expiredOverlap = Settings(Some(Old)) with { ActualSecret = Uuid.CreateVersion7(Now.AddDays(-2)) };

        var result = await Redeem(NewUser(), Some(expiredOverlap), TokenFor(Old));

        Assert.IsType<UnauthorizedHttpResult>(result);
        await _magicLinks.DidNotReceiveWithAnyArgs().Consume(default!, default, default);
    }
}
