using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Identity;
using Behind.Core.WebApi.Oidc;
using Behind.Core.WebApi.Middleware;
using Behind.Core.WebApi.TwoFactor;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class OidcSignInTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 10, 0, 0, TimeSpan.Zero);
    private static OidcProviderConfiguration Provider => new()
    {
        Id = "company", DisplayName = "Company", Authority = "https://id.example.test",
        ClientId = "behind", LinkByVerifiedEmail = true,
        RoleMappings = new() { ["writers"] = ["Editor"] }, AutoCreateRoles = true
    };
    private static OidcIdentity Identity => new("company", "https://id.example.test", "subject",
        "user@example.test", true, "User", ["writers", "reader"]);
    private static ApplicationUser User => new()
    {
        Emails = [new Email("user@example.test", Now)], DisplayName = "Existing"
    };

    private static UserManager<ApplicationUser> Users() =>
        Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);

    private static IOidcAccountStore Store()
    {
        var store = Substitute.For<IOidcAccountStore>();
        store.CreateAndLinkAtomically(default!, default, default!, default!, default!, default)
            .ReturnsForAnyArgs(call => call.Arg<Func<Task<bool>>>()());
        return store;
    }

    private static OidcSignInService Service(IOidcAccountStore store, UserManager<ApplicationUser> users,
        AccountsConfiguration? accounts = null,
        IAccessSettingsQueries? access = null) =>
        new(store, users,
            Options.Create(accounts ?? new()), access ?? Substitute.For<IAccessSettingsQueries>(),
            new FixedTimeProvider(Now), NullLogger<OidcSignInService>.Instance);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RedeemOverHttpSharesTheTransactionWithAccountResolution(bool banned)
    {
        using var factory = new TestDbContextFactory();
        Guid userId;
        await using (var database = factory.CreateContext())
        {
            userId = await DatabaseSeedHelper.SeedHumanUserAsync(database, "user@example.test");
        }
        var user = User;
        user.Id = userId;
        var users = Users();
        users.FindByEmailAsync("user@example.test").Returns(user);
        var provider = Provider with { RoleMappings = [], AutoCreateRoles = false };
        var tickets = new OidcTicketStore(new(new() { Providers = [provider] }), new FixedTimeProvider(Now));
        var code = tickets.Issue(Identity, "flow", "proof");
        var bans = Substitute.For<IWallOfShameQueries>();
        if (banned)
        {
            bans.FindActiveBan(userId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(Some(new IWallOfShameQueries.ActiveBan("blocked", None)));
        }
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddScoped<IUnitOfWork>(_ => factory.CreateContext());
        builder.Services.AddScoped<IOidcSignInService>(services =>
            Service(new OidcAccountStore((AbstractCoreContext)services.GetRequiredService<IUnitOfWork>()), users));
        builder.Services.AddSingleton(tickets);
        builder.Services.AddSingleton<IOptions<AccountsConfiguration>>(Options.Create(new AccountsConfiguration()));
        builder.Services.AddSingleton<IOptions<SecurityConfiguration>>(Options.Create(
            new SecurityConfiguration(false, None, Some(new JwtSettings("issuer", "audience", new string('k', 64))), None)));
        builder.Services.AddSingleton(Substitute.For<ISessionCommands>());
        builder.Services.AddSingleton(bans);
        builder.Services.AddSingleton(Substitute.For<ITwoFactorGate>());
        builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
        await using var application = builder.Build();
        application.UseMiddleware<AuthenticationTransactionMiddleware>();
        application.MapPost("/sign/in/oidc/redeem", OidcSignInEndpoints.Redeem).RequireAuthenticationTransaction();
        await application.StartAsync();
        var address = application.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("Cookie", $"{OidcExtensions.CookieName("flow")}=proof");
        using var response = await client.PostAsJsonAsync("/sign/in/oidc/redeem", new OidcSignInEndpoints.RedeemRequest(code));
        Assert.Equal(banned ? HttpStatusCode.Forbidden : HttpStatusCode.OK, response.StatusCode);
        await using var verify = factory.CreateContext();
        Assert.Equal(banned ? None : Some(userId),
            await new OidcAccountStore(verify).FindUser("company", Identity.Issuer, Identity.Subject, default));
        var reservation = tickets.Reserve(code, _ => "proof");
        if (banned)
        {
            Assert.NotEqual(None, reservation);
        }
        else
        {
            Assert.Equal(None, reservation);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ModeratedOidcSignupCommitsPendingApprovalOnlyWhenUnbanned(bool banned)
    {
        using var factory = new TestDbContextFactory();
        var access = Substitute.For<IAccessSettingsQueries>();
        access.Current(Arg.Any<CancellationToken>()).Returns(AccessSettings.Open with { ModeratedSignUp = true });
        var provider = Provider with { RoleMappings = [], AutoCreateRoles = false };
        var identity = Identity with { Roles = [] };
        var tickets = new OidcTicketStore(new(new() { Providers = [provider] }), new FixedTimeProvider(Now));
        var code = tickets.Issue(identity, "flow", "proof");
        var sessions = Substitute.For<ISessionCommands>();
        var bans = Substitute.For<IWallOfShameQueries>();
        if (banned)
        {
            bans.FindActiveBan(Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(Some(new IWallOfShameQueries.ActiveBan("blocked", None)));
        }
        var administratorId = Guid.NewGuid();
        var administratorSessionId = Guid.NewGuid();
        var sessionQueries = Substitute.For<ISessionQueries>();
        sessionQueries.TryFindByIdWithUserId(administratorSessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((new ValidSession(
                AccessToken.Create(new GuestUser(None)),
                RefreshToken.Create(new GuestUser(None)),
                "127.0.0.1",
                "test-agent"), administratorId)));
        var accessQueries = Substitute.For<IAccessQueries>();
        accessQueries.GetUserAccess(administratorId, Arg.Any<CancellationToken>())
            .Returns(new UserAccess([(Role)BuiltInAccess.Administrators.Role], [], []));
        var userQueries = Substitute.For<IUserManagementQueries>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddScoped<IUnitOfWork>(_ => factory.CreateContext());
        builder.Services.AddScoped<IOidcSignInService>(services =>
        {
            var database = (AbstractCoreContext)services.GetRequiredService<IUnitOfWork>();
            var users = Users();
            users.CreateAsync(Arg.Any<ApplicationUser>())
                .Returns(call => CreatePendingOidcUser(database, call.Arg<ApplicationUser>()));
            return Service(new OidcAccountStore(database), users, access: access);
        });
        builder.Services.AddSingleton(tickets);
        builder.Services.AddSingleton<IOptions<AccountsConfiguration>>(Options.Create(new AccountsConfiguration()));
        builder.Services.AddSingleton<IOptions<SecurityConfiguration>>(Options.Create(
            new SecurityConfiguration(false, None, Some(new JwtSettings("issuer", "audience", new string('k', 64))), None)));
        builder.Services.AddSingleton(sessions);
        builder.Services.AddSingleton(bans);
        builder.Services.AddSingleton(Substitute.For<ITwoFactorGate>());
        builder.Services.AddSingleton<TimeProvider>(new FixedTimeProvider(Now));
        builder.Services.AddSingleton(sessionQueries);
        builder.Services.AddSingleton(accessQueries);
        builder.Services.AddSingleton(userQueries);
        builder.Services.AddSingleton(new UserManagementGate(
            sessionQueries, accessQueries, userQueries, AccessCatalog.Core,
            new FixedTimeProvider(Now), NullLogger<UserManagementGate>.Instance));
        builder.Services.AddScoped<IUserApprovalCommands>(services =>
            new UserApprovalCommands((AbstractCoreContext)services.GetRequiredService<IUnitOfWork>()));
        await using var application = builder.Build();
        application.UseMiddleware<AuthenticationTransactionMiddleware>();
        application.Use(async (httpContext, next) =>
        {
            httpContext.User = new ClaimsPrincipal(
                new ClaimsIdentity([new Claim("session_id", administratorSessionId.ToString())], "test"));
            await next();
        });
        application.MapPost("/sign/in/oidc/redeem", OidcSignInEndpoints.Redeem).RequireAuthenticationTransaction();
        application.MapPost("/access/pending-users/{id:guid}/approve", AccessEndpoints.Approve);
        await application.StartAsync();
        var address = application.Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!.Addresses.First();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        client.DefaultRequestHeaders.Add("Cookie", $"{OidcExtensions.CookieName("flow")}=proof");

        using var response = await client.PostAsJsonAsync(
            "/sign/in/oidc/redeem", new OidcSignInEndpoints.RedeemRequest(code));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("approvalPending", await response.Content.ReadAsStringAsync());
        var reservation = tickets.Reserve(code, _ => "proof");
        Assert.Equal(banned, reservation.Match(() => false, _ => true));
        reservation.Match(() => { }, value => value.Dispose());
        await using var verify = factory.CreateContext();
        var pendingUsers = await new UserApprovalQueries(verify).ListPending(new Flipper(1, 10), None);
        Assert.Equal(banned ? 0 : 1, pendingUsers.Total);
        Assert.Empty(await verify.Sessions.ToListAsync());
        await sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
        if (banned)
        {
            Assert.Equal(None, await new OidcAccountStore(verify)
                .FindUser("company", identity.Issuer, identity.Subject, default));
            return;
        }

        var pendingUser = Assert.Single(pendingUsers.Results.GetOrElse([]));
        Assert.Equal("User", pendingUser.DisplayName);
        Assert.Equal(["user@example.test"], pendingUser.Emails);
        var userId = (await new OidcAccountStore(verify)
            .FindUser("company", identity.Issuer, identity.Subject, default)).Match(
            () => throw new InvalidOperationException("The pending OIDC account should have a linked user."),
            id => id);
        userQueries.TryFindUser(userId, DeletionState.Active, Now, Arg.Any<CancellationToken>())
            .Returns(Some(new IUserManagementQueries.ManagedUser(
                userId, "User", ["user@example.test"], [DomainConstants.UsersRole], None)));

        using var approvalResponse = await client.PostAsync($"/access/pending-users/{userId}/approve", null);

        Assert.Equal(HttpStatusCode.NoContent, approvalResponse.StatusCode);
        await using var approved = factory.CreateContext();
        Assert.False(await new UserApprovalQueries(approved).IsPending(userId));
    }

    [Fact]
    public async Task LinksVerifiedEmailAndSynchronizesMappedAndPrefixedRoles()
    {
        var store = Store();
        var users = Users();
        var user = User;
        users.FindByEmailAsync("user@example.test").Returns(user);
        Assert.Equal(Some(user), await Service(store, users).Resolve(Identity, Provider, default));
        await store.Received().Link(user.Id, Identity.ProviderId, Identity.Issuer, Identity.Subject, default);
        await store.Received().SynchronizeRoles(user.Id, "company",
            Arg.Is<IReadOnlyList<string>>(roles => roles.SequenceEqual(new[] { "Editor" })),
            Arg.Is<IReadOnlyList<string>>(roles => roles.SequenceEqual(new[] { "oidc:company:reader" })), default);
    }

    [Fact]
    public async Task ExternalRoleMappingsAreCaseSensitiveRegardlessOfDictionaryComparer()
    {
        var store = Store();
        var users = Users();
        var user = User;
        users.FindByEmailAsync("user@example.test").Returns(user);
        var provider = Provider with
        {
            RoleMappings = new(StringComparer.OrdinalIgnoreCase) { ["writers"] = ["Editor"] }
        };

        Assert.Equal(Some(user), await Service(store, users)
            .Resolve(Identity with { Roles = ["Writers"] }, provider, default));

        await store.Received().SynchronizeRoles(user.Id, "company",
            Arg.Is<IReadOnlyList<string>>(roles => roles.Count == 0),
            Arg.Is<IReadOnlyList<string>>(roles => roles.SequenceEqual(new[] { "oidc:company:Writers" })), default);
    }

    [Fact]
    public async Task RoleCaseVariantsAreNotCollapsedDuringAccountResolution()
    {
        var store = Store();
        var users = Users();
        var user = User;
        users.FindByEmailAsync("user@example.test").Returns(user);
        var provider = Provider with { RoleMappings = new() { ["writers"] = ["Editor", "editor"] } };

        Assert.Equal(Some(user), await Service(store, users)
            .Resolve(Identity with { Roles = ["writers", "reader", "Reader"] }, provider, default));
        await store.Received().SynchronizeRoles(user.Id, "company",
            Arg.Is<IReadOnlyList<string>>(roles => roles.Contains("Editor") && roles.Contains("editor") && roles.Count == 2),
            Arg.Is<IReadOnlyList<string>>(roles => roles.Contains("oidc:company:reader")
                                                   && roles.Contains("oidc:company:Reader") && roles.Count == 2),
            default);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task LinkingRequiresProviderOptInAndBothAddressesVerified(bool optIn, bool externalVerified, bool localConfirmed)
    {
        var store = Store();
        var users = Users();
        var user = User;
        user.Emails = [new Email("user@example.test", localConfirmed ? Now : null)];
        users.FindByEmailAsync("user@example.test").Returns(user);
        Assert.Equal(None, await Service(store, users)
            .Resolve(Identity with { EmailVerified = externalVerified }, Provider with { LinkByVerifiedEmail = optIn }, default));
        await store.DidNotReceiveWithAnyArgs().Link(default, default!, default!, default!, default);
    }

    [Fact]
    public async Task BoundIdentityUsesSubjectNotChangedEmailAndDeletedUserCannotRelink()
    {
        var store = Store();
        var users = Users();
        var user = User;
        store.FindUser("company", Identity.Issuer, Identity.Subject, default).Returns(user.Id);
        users.FindByIdAsync(user.Id.ToString()).Returns(user);
        Assert.Equal(Some(user), await Service(store, users).Resolve(Identity with { Email = "changed@example.test" }, Provider, default));
        await users.DidNotReceive().FindByEmailAsync(Arg.Any<string>());
        users.FindByIdAsync(user.Id.ToString()).Returns((ApplicationUser?)null);
        Assert.Equal(None, await Service(store, users).Resolve(Identity, Provider, default));
        await users.DidNotReceive().FindByEmailAsync(Arg.Any<string>());
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task AccountCreationRequiresProviderAndGlobalSignUp(bool autoCreate, bool signUp)
    {
        var store = Store();
        var users = Users();
        Assert.Equal(None, await Service(store, users,
            new() { SignUp = signUp }).Resolve(Identity, Provider with { AutoCreateUsers = autoCreate }, default));
        await users.DidNotReceive().CreateAsync(Arg.Any<ApplicationUser>());
    }

    [Fact]
    public async Task NewOidcAccountHasVerifiedEmailAndRetainsModeratedApproval()
    {
        var store = Store();
        var users = Users();
        var access = Substitute.For<IAccessSettingsQueries>();
        access.Current(default).Returns(AccessSettings.Open with { ModeratedSignUp = true });
        users.CreateAsync(Arg.Any<ApplicationUser>()).Returns(IdentityResult.Success);
        var created = await Service(store, users, access: access).Resolve(Identity, Provider, default);
        var createdUser = created.Match(
            () => throw new InvalidOperationException("The new OIDC account should be resolved."),
            user => user);
        Assert.True(createdUser.PendingApproval);
        Assert.Equal(Now, Assert.Single(createdUser.Emails).ConfirmedAt);
        Assert.Equal("User", createdUser.DisplayName);
        await store.Received().CreateAndLinkAtomically(Arg.Any<Func<Task<bool>>>(), createdUser.Id, "company", Identity.Issuer, Identity.Subject, default);
        await store.DidNotReceiveWithAnyArgs().Link(default, default!, default!, default!, default);
    }

    [Fact]
    public async Task CreationFailureNeverLinksOrSynchronizesRoles()
    {
        var store = Store();
        var users = Users();
        var access = Substitute.For<IAccessSettingsQueries>();
        access.Current(default).Returns(AccessSettings.Open);
        users.CreateAsync(Arg.Any<ApplicationUser>()).Returns(IdentityResult.Failed(new IdentityError { Code = "EmailAlreadyExists" }));
        Assert.Equal(None, await Service(store, users, access: access).Resolve(Identity, Provider, default));
        await store.DidNotReceiveWithAnyArgs().Link(default, default!, default!, default!, default);
        await store.DidNotReceiveWithAnyArgs().SynchronizeRoles(default, default!, default!, default!, default);
    }

    [Fact]
    public async Task NewAccountIsCreatedInsideTheLinkingTransaction()
    {
        var store = Substitute.For<IOidcAccountStore>();
        var users = Users();
        var access = Substitute.For<IAccessSettingsQueries>();
        access.Current(default).Returns(AccessSettings.Open);
        users.CreateAsync(Arg.Any<ApplicationUser>()).Returns(IdentityResult.Success);
        store.CreateAndLinkAtomically(default!, default, default!, default!, default!, default)
            .ReturnsForAnyArgs(Task.FromException<bool>(new InvalidOperationException("link failed")));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Service(store, users, access: access).Resolve(Identity, Provider, default));
        await users.DidNotReceive().CreateAsync(Arg.Any<ApplicationUser>());
        await store.DidNotReceiveWithAnyArgs().SynchronizeRoles(default, default!, default!, default!, default);
    }

    [Fact]
    public async Task RedeemUsesExistingBanAndTwoFactorGates()
    {
        var catalog = new OidcProviderCatalog(new() { Providers = [Provider] });
        var tickets = new OidcTicketStore(catalog, new FixedTimeProvider(Now));
        var mail = Substitute.For<IEmailSender>();
        await using var services = new ServiceCollection().AddSingleton(mail).BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Headers.Cookie = $"{OidcExtensions.CookieName("flow")}=proof";
        var signIn = Substitute.For<IOidcSignInService>();
        var user = User;
        signIn.Resolve(Arg.Is<OidcIdentity>(identity => identity.ProviderId == "company"
            && identity.Subject == "subject"), Arg.Any<OidcProviderConfiguration>(), default).Returns(user);
        var sessions = Substitute.For<ISessionCommands>();
        var bans = Substitute.For<IWallOfShameQueries>();
        var secondFactor = Substitute.For<ITwoFactorGate>();
        secondFactor.ChallengeOidc(user.Id, "company", default).Returns(Some(
            new TwoFactorChallengeResponse("challenge", [TwoFactorMethod.Totp], false)));
        var security = Options.Create(new SecurityConfiguration(false, None,
            Some(new JwtSettings("issuer", "audience", new string('k', 64))), None));

        async Task<IResult> Redeem() => await OidcSignInEndpoints.Redeem(
            new(tickets.Issue(Identity, "flow", "proof")), tickets, signIn, Options.Create(new AccountsConfiguration()),
            security, sessions, bans, secondFactor, new FixedTimeProvider(Now), context,
            NullLogger<OidcSignInEndpoints>.Instance);

        Assert.IsType<JsonHttpResult<TwoFactorChallengeResponse>>(await Redeem());
        await sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
        bans.FindActiveBan(user.Id, Now, default).Returns(Some(new IWallOfShameQueries.ActiveBan("blocked", None)));
        Assert.Equal(403, Assert.IsType<JsonHttpResult<SignInEndpoints.BannedResponse>>(await Redeem()).StatusCode);
        await sessions.DidNotReceiveWithAnyArgs().CreateForUserId(default, default!, default);
        bans.FindActiveBan(user.Id, Now, default).Returns(None);
        secondFactor.ChallengeOidc(user.Id, "company", default).Returns(None);
        Assert.IsType<JsonHttpResult<SignInEndpoints.SignInResponse>>(await Redeem());
        await sessions.Received(1).CreateForUserId(user.Id, Arg.Any<ValidSession>(), default);
        await mail.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!);
    }

    [Fact]
    public async Task RedemptionReservesUntilCommitAndRollbackPreservesBrowserProof()
    {
        var store = new OidcTicketStore(new(new() { Providers = [Provider] }), new FixedTimeProvider(Now));
        var code = store.Issue(Identity, "flow", "proof");
        var signIn = Substitute.For<IOidcSignInService>();
        var user = User;
        signIn.Resolve(Arg.Any<OidcIdentity>(), Arg.Any<OidcProviderConfiguration>(), default).Returns(user);
        var secondFactor = Substitute.For<ITwoFactorGate>();
        secondFactor.ChallengeOidc(user.Id, "company", default).Returns(Some(
            new TwoFactorChallengeResponse("challenge", [TwoFactorMethod.Totp], false)));
        var security = Options.Create(new SecurityConfiguration(false, None,
            Some(new JwtSettings("issuer", "audience", new string('k', 64))), None));
        foreach (var commit in new[] { false, true })
        {
            var context = new DefaultHttpContext();
            context.Request.Headers.Cookie = $"{OidcExtensions.CookieName("flow")}=proof";
            await using var transaction = new AuthenticationTransaction(null);
            context.Features.Set(transaction);
            var result = await OidcSignInEndpoints.Redeem(new(code), store, signIn,
                Options.Create(new AccountsConfiguration()), security, Substitute.For<ISessionCommands>(),
                Substitute.For<IWallOfShameQueries>(), secondFactor, new FixedTimeProvider(Now), context,
                NullLogger<OidcSignInEndpoints>.Instance);
            Assert.IsType<JsonHttpResult<TwoFactorChallengeResponse>>(result);
            Assert.Equal(None, store.Reserve(code, _ => "proof"));
            Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
            if (commit)
            {
                await transaction.CommitAsync();
                Assert.True(context.Response.Headers.ContainsKey("Set-Cookie"));
            }
            else
            {
                await transaction.RollbackAsync();
                Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
            }
        }
        Assert.Equal(None, store.Redeem(code, _ => "proof"));
    }

    [Fact]
    public void ProviderListingHonorsGlobalSwitchAndChallengeRequiresHttps()
    {
        var catalog = new OidcProviderCatalog(new() { Providers = [Provider] });
        var security = Options.Create(new SecurityConfiguration(false, None,
            Some(new JwtSettings("issuer", "audience", new string('k', 64))), None));
        var accounts = Options.Create(new AccountsConfiguration());
        var context = new DefaultHttpContext();
        var listing = Assert.IsType<JsonHttpResult<OidcSignInEndpoints.ProviderResponse[]>>(
            OidcSignInEndpoints.Providers(catalog, accounts, security, context));
        Assert.Equal("Company", Assert.Single(listing.Value!).DisplayName);
        Assert.IsType<BadRequest>(OidcSignInEndpoints.Challenge("company", catalog, accounts, security,
            context, NullLogger<OidcSignInEndpoints>.Instance));
        Assert.IsType<NotFound>(OidcSignInEndpoints.Challenge("unknown", catalog, accounts, security,
            context, NullLogger<OidcSignInEndpoints>.Instance));
        Assert.Empty(Assert.IsType<JsonHttpResult<OidcSignInEndpoints.ProviderResponse[]>>(
            OidcSignInEndpoints.Providers(catalog, Options.Create(new AccountsConfiguration { SignIn = false }),
                security, context)).Value!);
    }

    private static async Task<IdentityResult> CreatePendingOidcUser(
        AbstractCoreContext database,
        ApplicationUser user)
    {
        await new UserCommands(database).CreateWithId(
            user.Id, new HumanUser(user.DisplayName, user.Emails, None));
        await new UserApprovalCommands(database).RequireApproval(user.Id);
        return IdentityResult.Success;
    }
}
