using System.Net.Mail;
using System.Security.Claims;
using Behind.Common;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Behind.Core.WebApi;
using Behind.Core.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.Modules;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreWebApi;

public sealed class ReportResolutionTests : IDisposable
{
    private readonly TestDbContextFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task ReportDeleteRestoreAndHardDeleteManageTheConversationLifecycle()
    {
        await using var context = _factory.CreateAuditedContext(AuditActor.Anonymous);
        var reporter = await DatabaseSeedHelper.SeedHumanUserAsync(context, "lifecycle-reporter@example.test");
        var target = await DatabaseSeedHelper.SeedHumanUserAsync(context, "lifecycle-target@example.test");
        var conversations = new PrivateMessageStore(context);
        var conversationId = await conversations.CreateReport(reporter, "User report", "reason");
        var reports = new ReportStore(context);
        var id = Guid.NewGuid();
        await reports.Save(new(new(id, 1), reporter, conversationId, target.ToString(), "reason",
            "", Guid.Empty, null, "", "open", null, "", "", ""), default);
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(reporter));
        var http = new DefaultHttpContext();
        var dispatcher = new ReportEmailDispatcher(context, reports, Substitute.For<IModuleEmailSender>(),
            TimeProvider.System, Substitute.For<ILogger<ReportEmailDispatcher>>());
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Retry(id, http, identity, reports, dispatcher)).StatusCode);

        http.Request.Path = "/reports/delete";
        Assert.IsType<NoContent>(await ReportEndpoints.Delete(id, http, identity, reports, conversations, context));
        Assert.False((await reports.Find(id, true, default)).IsNone());
        Assert.False((await conversations.Find(reporter, conversationId)).IsNone());
        http.Request.Path = "/reports/restore";
        Assert.IsType<NoContent>(await ReportEndpoints.Delete(id, http, identity, reports, conversations, context));
        Assert.False((await reports.Find(id, false, default)).IsNone());
        http.Request.Path = "/reports/delete";
        Assert.IsType<NoContent>(await ReportEndpoints.Delete(id, http, identity, reports, conversations, context));
        http.Request.Path = "/reports/hard/delete";
        Assert.IsType<NoContent>(await ReportEndpoints.Delete(id, http, identity, reports, conversations, context));
        Assert.True((await reports.Find(id, true, default)).IsNone());
        Assert.True((await conversations.Find(reporter, conversationId)).IsNone());
    }

    [Fact]
    public async Task ReportReadAndLifecycleGuardsCoverAuthenticationAndMissingRecords()
    {
        await using var context = _factory.CreateAuditedContext(AuditActor.Anonymous);
        var reports = new ReportStore(context);
        var messages = new PrivateMessageStore(context);
        var missingId = Guid.NewGuid();
        var unauthenticated = Substitute.For<IModuleIdentity>();
        unauthenticated.UserId(Arg.Any<HttpContext>())
            .Returns(None);
        var authenticated = Substitute.For<IModuleIdentity>();
        authenticated.UserId(Arg.Any<HttpContext>())
            .Returns(Some(Guid.NewGuid()));
        var users = Substitute.For<IModuleUsers>();
        var authorization = Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(Microsoft.AspNetCore.Authorization.AuthorizationResult.Failed());

        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Get(missingId, new DefaultHttpContext(), unauthenticated,
                reports, users, authorization, context)).StatusCode);
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.List(new DefaultHttpContext(), unauthenticated,
                reports, users, authorization, context)).StatusCode);
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Conversation(missingId, new DefaultHttpContext(),
                unauthenticated, reports, messages)).StatusCode);
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Retry(missingId, new DefaultHttpContext(),
                unauthenticated, reports,
                new ReportEmailDispatcher(context, reports, Substitute.For<Behind.Common.WebApi.IModuleEmailSender>(),
                    TimeProvider.System, Substitute.For<ILogger<ReportEmailDispatcher>>()))).StatusCode);
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Delete(missingId, new DefaultHttpContext(),
                unauthenticated, reports, messages, context)).StatusCode);

        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Get(missingId, new DefaultHttpContext(), authenticated,
                reports, users, authorization, context)).StatusCode);
        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Conversation(missingId, new DefaultHttpContext(),
                authenticated, reports, messages)).StatusCode);
        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Retry(missingId, new DefaultHttpContext(),
                authenticated, reports,
                new ReportEmailDispatcher(context, reports, Substitute.For<Behind.Common.WebApi.IModuleEmailSender>(),
                    TimeProvider.System, Substitute.For<ILogger<ReportEmailDispatcher>>()))).StatusCode);
        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await ReportEndpoints.Delete(missingId, new DefaultHttpContext(),
                authenticated, reports, messages, context)).StatusCode);
        Assert.IsType<ForbidHttpResult>(await ReportEndpoints.Get(missingId, new DefaultHttpContext(),
            authenticated, reports, users, authorization, context, deleted: true));
        Assert.IsType<ForbidHttpResult>(await ReportEndpoints.List(new DefaultHttpContext(),
            authenticated, reports, users, authorization, context, deleted: true));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BanResolutionIsAtomicProtectsDevelopersAndPersistsFailedNotifications(bool developerTarget)
    {
        await using var context = _factory.CreateAuditedContext(AuditActor.Anonymous);
        var reporter = await DatabaseSeedHelper.SeedHumanUserAsync(context, "reporter@example.test");
        var target = await DatabaseSeedHelper.SeedHumanUserAsync(context, "reported@example.test");
        var actor = await DatabaseSeedHelper.SeedHumanUserAsync(context, "moderator@example.test");
        var email = new Email("confirmed@example.test", DateTimeOffset.UtcNow);
        context.Add(email).Property<Guid>("UserId").CurrentValue = target;
        await context.SaveChangesAsync();
        var conversations = new PrivateMessageStore(context);
        var conversationId = await conversations.CreateReport(reporter, "User report", "Private reason");
        var reports = new ReportStore(context);
        var id = Guid.NewGuid();
        await reports.Save(new(new(id, 1), reporter, conversationId, target.ToString(), "Private reason",
            "", Guid.Empty, null, "", "open", null, "", "", ""), default);
        var sessionId = Guid.NewGuid();
        var sessionQueries = Substitute.For<ISessionQueries>();
        sessionQueries.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((new ValidSession(
                AccessToken.Create(new GuestUser(None)), RefreshToken.Create(new GuestUser(None)),
                "127.0.0.1", "test"), actor)));
        var access = Substitute.For<IAccessQueries>();
        access.GetUserAccess(actor, Arg.Any<CancellationToken>())
            .Returns(new UserAccess([(Role)BuiltInAccess.Administrators.Role], [], []));
        var users = Substitute.For<IUserManagementQueries>();
        users.TryFindUser(target, Behind.Common.Database.DeletionState.Active, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
            .Returns(Some(new IUserManagementQueries.ManagedUser(target, "Reported", ["confirmed@example.test"],
                developerTarget ? [DomainConstants.DevelopersRole] : [DomainConstants.UsersRole], None)));
        var gate = new UserManagementGate(sessionQueries, access, users, AccessCatalog.Core, TimeProvider.System,
            Substitute.For<ILogger<UserManagementGate>>());
        var sessions = Substitute.For<ISessionCommands>();
        var sender = Substitute.For<Behind.Common.WebApi.IModuleEmailSender>();
        sender.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new SmtpException("Unavailable")));
        var dispatcher = new ReportEmailDispatcher(context, reports, sender, TimeProvider.System,
            Substitute.For<ILogger<ReportEmailDispatcher>>());
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("session_id", sessionId.ToString())], "test"))
        };
        var until = DateTimeOffset.UtcNow.AddDays(1);
        var result = await ReportEndpoints.Resolve(id, new("ban", until, "Thank you", "Please follow the rules"),
            http, gate, users, new WallOfShameCommands(context), sessions, context, reports, conversations, dispatcher);
        if (developerTarget)
        {
            Assert.IsType<ForbidHttpResult>(result);
        }
        else
        {
            Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        var report = (await reports.Find(id, false, default)).Match(
            () => throw new InvalidOperationException("The report should be available."),
            item => item);
        if (developerTarget)
        {
            Assert.Equal("open", report.Status);
            Assert.Empty(await reports.Deliveries(id, default));
            Assert.False((await new WallOfShameQueries(context).FindActiveBan(target, DateTimeOffset.UtcNow)).Match(() => false, _ => true));
            await sessions.DidNotReceive().InvalidateAllSessions(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
        }
        else
        {
            Assert.Equal("resolved", report.Status);
            Assert.Equal(actor, report.ResolvedById);
            Assert.Equal("Thank you", report.ReporterMessage);
            Assert.Equal("failed", Assert.Single(await reports.Deliveries(id, default)).Status);
            var ban = await new WallOfShameQueries(context).FindActiveBan(target, DateTimeOffset.UtcNow);
            Assert.True(ban.Match(() => false, active => active.Expires.Match(() => false, expires => expires == until)));
            Assert.Equal("Misconduct", ban.Match(() => "", active => active.Reason));
            await sessions.Received(1).InvalidateAllSessions(target, actor, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>());
            Assert.Equal(2, (await conversations.Find(reporter, conversationId))
                .Match(() => throw new InvalidOperationException("Expected the report conversation."), value => value)
                .Messages.Count);
            var repeated = await ReportEndpoints.Resolve(id, new("ban", until, null, null),
                http, gate, users, new WallOfShameCommands(context), sessions, context, reports, conversations, dispatcher);
            Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(repeated).StatusCode);
        }
    }
}
