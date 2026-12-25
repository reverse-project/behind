using System.Security.Claims;
using Behind.Core.Common;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Identity;
using Behind.Core.WebApi.MagicLinks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.MagicLinks;

public sealed class PinMagicProofTests
{
    [Theory]
    [InlineData("missing-user", StatusCodes.Status400BadRequest)]
    [InlineData("unconfirmed-email", StatusCodes.Status400BadRequest)]
    [InlineData("missing-settings", StatusCodes.Status400BadRequest)]
    [InlineData("missing-jwt", StatusCodes.Status400BadRequest)]
    [InlineData("missing-frontend", StatusCodes.Status400BadRequest)]
    [InlineData("cooldown", StatusCodes.Status429TooManyRequests)]
    [InlineData("queue-full", StatusCodes.Status503ServiceUnavailable)]
    public async Task RequestRejectsUnavailablePrerequisitesAndReportsQueueFailure(string scenario, int expected)
    {
        using var factory = new TestDbContextFactory();
        await using var db = factory.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var parent = new HumanUser("Parent", [new Email("parent@example.test", now)], None);
        var child = new HumanUser { DisplayName = "Child" };
        db.Subaccounts.Add(new Subaccount(parent, child, true));
        await db.SaveChangesAsync();
        var parentId = db.GetKey(parent);
        var childId = db.GetKey(child);
        var sessionId = Guid.NewGuid();
        var sessions = Substitute.For<ISessionQueries>();
        sessions.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((new ValidSession(AccessToken.Create(parent),
                RefreshToken.Create(parent), "127.0.0.1", "test"), parentId)));
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("session_id", sessionId.ToString())], "test"))
        };
        var manager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        if (scenario != "missing-user")
        {
            manager.FindByIdAsync(parentId.ToString()).Returns(new ApplicationUser
            {
                Id = parentId,
                Emails = scenario == "unconfirmed-email" ? [new Email("parent@example.test")] : parent.Emails
            });
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Frontend:Url"] = scenario == "missing-frontend" ? null : "https://example.test/"
        }).Build();
        var settings = new MagicLinkSettings(Uuid.CreateVersion7(now), None);
        var store = new MagicLinkSettingsStore(scenario == "missing-settings" ? None : Some(settings));
        var security = Options.Create(new SecurityConfiguration(false, None,
            scenario == "missing-jwt" ? None : Some(new JwtSettings("issuer", "audience", new string('k', 64))), None));
        var queries = Substitute.For<IMagicLinkQueries>();
        queries.HasIssuedSince(parentId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(scenario == "cooldown");
        var commands = Substitute.For<IMagicLinkCommands>();
        var queue = Substitute.For<IMagicLinkMailQueue>();

        var result = await PinMagicProof.Request(childId, new("remove"), http, sessions, db, manager,
            config, store, security, commands, queries, queue, new FixedTimeProvider(now));

        Assert.Equal(expected, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
        await commands.Received(scenario == "queue-full" ? 1 : 0)
            .Issue(parentId, Arg.Any<MagicLink>(), Arg.Any<CancellationToken>());
        queue.Received(scenario == "queue-full" ? 1 : 0).TryEnqueue(Arg.Any<MagicLinkMail>());
    }

    [Fact]
    public async Task CreatingProofForChildIsForbidden()
    {
        using var factory = new TestDbContextFactory();
        await using var db = factory.CreateContext();
        var parent = new HumanUser("Parent", [new Email("parent@example.test")], None);
        var child = new HumanUser { DisplayName = "Child" };
        db.Subaccounts.Add(new Subaccount(parent, child, true));
        await db.SaveChangesAsync();
        var parentId = db.GetKey(parent);
        var sessionId = Guid.NewGuid();
        var sessions = Substitute.For<ISessionQueries>();
        sessions.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((new ValidSession(AccessToken.Create(parent),
                RefreshToken.Create(parent), "127.0.0.1", "test"), parentId)));
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("session_id", sessionId.ToString())], "test"))
        };
        var manager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        var commands = Substitute.For<IMagicLinkCommands>();

        var result = await PinMagicProof.Request(db.GetKey(child), new("create"), http, sessions, db, manager,
            new ConfigurationBuilder().Build(), new MagicLinkSettingsStore(None),
            Options.Create(new SecurityConfiguration()), commands, Substitute.For<IMagicLinkQueries>(),
            Substitute.For<IMagicLinkMailQueue>(), TimeProvider.System);

        Assert.IsType<ForbidHttpResult>(result);
        await manager.DidNotReceive().FindByIdAsync(Arg.Any<string>());
    }

    [Fact]
    public async Task ConsumingProofIsDisabledWhenMagicLinksAreDisabled()
    {
        var options = Substitute.For<IOptionsSnapshot<AccountsConfiguration>>();
        options.Value.Returns(new AccountsConfiguration { MagicLink = false });
        using var services = new ServiceCollection()
            .AddSingleton(options)
            .BuildServiceProvider();
        var http = new DefaultHttpContext { RequestServices = services };

        Assert.False(await PinMagicProof.Consume("token", Guid.NewGuid(), Guid.NewGuid(), PinProofOperation.Change, http));
    }

    [Fact]
    public async Task SwitchedAdultCanSetFirstPinWithScopedEmailProof()
    {
        using var factory = new TestDbContextFactory();
        await using var db = factory.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var adult = new HumanUser("Adult", [new Email("adult@example.test", now)], None);
        var child = new HumanUser { DisplayName = "Child" };
        db.Subaccounts.Add(new Subaccount(adult, child, true));
        await db.SaveChangesAsync();
        var adultId = db.GetKey(adult);
        var childId = db.GetKey(child);
        var sessionId = Guid.NewGuid();
        var sessions = Substitute.For<ISessionQueries>();
        sessions.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((new ValidSession(AccessToken.Create(adult),
                RefreshToken.Create(adult), "127.0.0.1", "test")
                { FamilyPrimaryUser = Some<User>(new UnknownUser(childId)) }, adultId)));
        sessions.TryFindActor(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some(new SessionActor(adultId, None, false, Some(childId))));
        var manager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        manager.FindByIdAsync(adultId.ToString()).Returns(new ApplicationUser { Id = adultId, Emails = adult.Emails });
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Frontend:Url"] = "https://example.test/" }).Build();
        var store = new MagicLinkSettingsStore(Some(new MagicLinkSettings(Uuid.CreateVersion7(now), None,
            LinkLifetime: Some(TimeSpan.FromMinutes(5)))));
        var security = Options.Create(new SecurityConfiguration(false, None,
            Some(new JwtSettings("issuer", "audience", new string('k', 64))), None));
        var commands = new MagicLinkCommands(db);
        var queue = new MagicLinkMailQueue();
        using var services = new ServiceCollection().AddOptions()
            .AddSingleton<IMagicLinkSettingsStore>(store).AddSingleton(security)
            .AddSingleton<IMagicLinkCommands>(commands).AddSingleton<TimeProvider>(new FixedTimeProvider(now))
            .BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("session_id", sessionId.ToString())], "test"))
        };
        Assert.IsType<NoContent>(await PinMagicProof.Request(adultId, new("change"), http, sessions, db, manager,
            config, store, security, commands, new MagicLinkQueries(db), queue, new FixedTimeProvider(now)));
        Assert.True(queue.Reader.TryRead(out var mail));
        var query = QueryHelpers.ParseQuery(new Uri(mail.Link).Fragment.Split('?')[1]);
        var token = query["pinProof"].ToString();
        Assert.False(await PinMagicProof.Consume(token, childId, adultId, PinProofOperation.Change, http));
        Assert.False(await PinMagicProof.Consume(token, adultId, childId, PinProofOperation.Change, http));
        Assert.False(await PinMagicProof.Consume(token, adultId, adultId, PinProofOperation.Remove, http));
        Assert.IsType<NoContent>(await SubaccountEndpoints.ChangePin(adultId, new("1234", false, new(MagicToken: token)),
            http, sessions, db));
        db.ChangeTracker.Clear();
        var storedPin = await db.UserSwitchPins.SingleAsync();
        Assert.Equal(adultId, db.Entry(storedPin).Property<Guid>("UserId").CurrentValue);
        Assert.True(PasswordHash.CreateFromExisting(storedPin.PinHash.ToString()).Verify("1234"));
        Assert.False(await db.UserSwitchPins.AnyAsync(pin => EF.Property<Guid>(pin, "UserId") == childId));
        Assert.False(await PinMagicProof.Consume(token, adultId, adultId, PinProofOperation.Change, http));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EmailedProofIsOneTimeScopedAndExpires(bool expire)
    {
        Assert.Equal(Some(PinProofOperation.Create), PinProofOperations.Parse("create"));
        Assert.Equal(None, PinProofOperations.Parse("unknown"));

        using var factory = new TestDbContextFactory();
        await using var db = factory.CreateContext();
        var now = DateTimeOffset.UtcNow;
        var parent = new HumanUser("Parent", [new Email("parent@example.test", now)], None);
        var child = new HumanUser { DisplayName = "Child" };
        db.Subaccounts.Add(new Subaccount(parent, child, true));
        db.UserSwitchPins.Add(new UserSwitchPin(child, new PinHash(PasswordHash.Create("0007"))));
        await db.SaveChangesAsync();
        var actorId = db.GetKey(parent);
        var targetId = db.GetKey(child);
        var sessionId = Guid.NewGuid();
        var sessions = Substitute.For<ISessionQueries>();
        sessions.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((new ValidSession(AccessToken.Create(parent),
                RefreshToken.Create(parent), "127.0.0.1", "test"), actorId)));
        var manager = Substitute.For<UserManager<ApplicationUser>>(
            Substitute.For<IUserStore<ApplicationUser>>(), null, null, null, null, null, null, null, null);
        manager.FindByIdAsync(actorId.ToString()).Returns(new ApplicationUser { Id = actorId, Emails = parent.Emails });
        var config = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Frontend:Url"] = "https://example.test/" }).Build();
        var store = new MagicLinkSettingsStore(Some(new MagicLinkSettings(Uuid.CreateVersion7(now), None,
            LinkLifetime: Some(TimeSpan.FromMinutes(5)))));
        var security = Options.Create(new SecurityConfiguration(false, None,
            Some(new JwtSettings("issuer", "audience", new string('k', 64))), None));
        var commands = new MagicLinkCommands(db);
        var queue = new MagicLinkMailQueue();
        using var services = new ServiceCollection().AddOptions()
            .AddSingleton<IMagicLinkSettingsStore>(store).AddSingleton(security)
            .AddSingleton<IMagicLinkCommands>(commands)
            .AddSingleton<TimeProvider>(new FixedTimeProvider(expire ? now.AddMinutes(5) : now))
            .BuildServiceProvider();
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("session_id", sessionId.ToString())], "test"))
        };
        Task<IResult> Issue(Guid target) => PinMagicProof.Request(target, new("remove"), http, sessions, db, manager,
            config, store, security, commands, new MagicLinkQueries(db), queue, new FixedTimeProvider(now));
        Assert.IsType<BadRequest>(await PinMagicProof.Request(targetId, new("unknown"), http, sessions, db, manager,
            config, store, security, commands, new MagicLinkQueries(db), queue, new FixedTimeProvider(now)));
        Assert.IsType<ForbidHttpResult>(await Issue(Guid.NewGuid()));
        Assert.False(queue.Reader.TryRead(out _));
        Assert.IsType<NoContent>(await Issue(targetId));
        Assert.True(queue.Reader.TryRead(out var mail));
        Assert.Equal("parent@example.test", mail.Email);
        Assert.Equal(MagicLinkFunction.SwitchPin, mail.Function);
        var url = new Uri(mail.Link);
        Assert.Empty(url.Query);
        Assert.StartsWith("#/profile/pin-proof?", url.Fragment);
        var query = QueryHelpers.ParseQuery(url.Fragment.Split('?')[1]);
        var token = query["pinProof"].ToString();
        Assert.False(await PinMagicProof.Consume(token, actorId, targetId, PinProofOperation.Change, http));
        Assert.False(await PinMagicProof.Consume(token, actorId, actorId, PinProofOperation.Remove, http));
        Assert.False(await PinMagicProof.Consume(token, targetId, targetId, PinProofOperation.Remove, http));
        var remove = new SubaccountEndpoints.PinRequest(null, true, new(MagicToken: token));
        var result = await SubaccountEndpoints.ChangePin(targetId, remove, http, sessions, db);
        Assert.IsType(expire ? typeof(ForbidHttpResult) : typeof(NoContent), result);
        Assert.Equal(expire, await db.UserSwitchPins.AnyAsync());
        Assert.False(await PinMagicProof.Consume(token, actorId, targetId, PinProofOperation.Remove, http));
    }
}
