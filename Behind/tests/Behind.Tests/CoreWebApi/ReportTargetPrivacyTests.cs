using Behind.Common.WebApi;
using Behind.Common.Database.Modules;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Http;
using Behind.Core.Common.Configuration;
using Microsoft.Extensions.Options;
using Behind.Core.Database;
using Behind.Core.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Behind.Tests.Helpers;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Aggregates;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreWebApi;

public sealed class ReportTargetPrivacyTests
{
    [Fact]
    public async Task CreateRejectsOversizedRequestsAndUnavailableEvidence()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var conversations = Substitute.For<IReportConversations>();
        var source = Substitute.For<IReportEvidenceSource>();
        source.SourceType.Returns("adapter");
        source.Find(Arg.Any<HttpContext>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(None);
        var comments = Substitute.For<IOptionsMonitor<CommentsConfiguration>>();
        comments.CurrentValue.Returns(new CommentsConfiguration { News = false });
        var authorization = Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<System.Security.Claims.ClaimsPrincipal>(), Arg.Any<object?>(), ChatEndpoints.ReadGrant)
            .Returns(Microsoft.AspNetCore.Authorization.AuthorizationResult.Failed());
        var cases = new (ReportEndpoints.CreateRequest Request, int Status)[]
        {
            (new([Guid.NewGuid()], null!, null, null), 400),
            (new([Guid.NewGuid()], new string('x', UserReport.MaxReasonLength + 1), null, null), 400),
            (new(Enumerable.Range(0, UserReport.MaxTargets + 1).Select(_ => Guid.NewGuid()).ToArray(), "reason", null, null), 400),
            (new(null, "reason", "unknown", Guid.NewGuid()), 404),
            (new([], "reason", "adapter", Guid.NewGuid()), 404),
            (new([], "reason", "newsComment", Guid.NewGuid()), 404),
            (new([], "reason", "chatMessage", Guid.NewGuid()), 404)
        };
        foreach (var (request, status) in cases)
        {
            var result = await ReportEndpoints.Create(request, new DefaultHttpContext(), identity, [source], null!,
                authorization, null!, null!, conversations, TimeProvider.System, comments);
            Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        await conversations.DidNotReceiveWithAnyArgs().CreateReport(default, default!, default!, default);
    }

    [Theory]
    [InlineData(0, 20, null)]
    [InlineData(1000001, 20, null)]
    [InlineData(1, 0, null)]
    [InlineData(1, 101, null)]
    [InlineData(1, 20, "invalid")]
    public async Task ListRejectsEachInvalidQueryDimension(int page, int pageSize, string? status)
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var result = await ReportEndpoints.List(new DefaultHttpContext(), identity, null!, Substitute.For<IModuleUsers>(),
            Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>(), null!, page, pageSize, status);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task CreateRejectsForbiddenOrMissingTargetsBeforeCreatingConversations()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(AuditActor.Anonymous);
        var reporter = await DatabaseSeedHelper.SeedHumanUserAsync(context, "target-guard-reporter@example.test");
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(reporter));
        var conversations = Substitute.For<IReportConversations>();
        Guid[][] invalidTargets =
        [
            [],
            [reporter],
            [Guid.Empty],
            [BuiltInEntityIds.SystemUserId],
            [BuiltInEntityIds.GuestUserId],
            [Guid.NewGuid()]
        ];
        foreach (var targets in invalidTargets)
        {
            var result = await ReportEndpoints.Create(
                new(targets, "reason", null, null), new DefaultHttpContext(), identity, [], null!, null!,
                context, new ReportStore(context), conversations, TimeProvider.System, null!);
            Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        await conversations.DidNotReceiveWithAnyArgs().CreateReport(default, default!, default!, default);
    }

    [Fact]
    public async Task CreateRejectsOversizedEvidenceFromAdapter()
    {
        var reporter = Guid.NewGuid();
        var target = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(reporter));
        var source = Substitute.For<IReportEvidenceSource>();
        source.SourceType.Returns("adapter");
        source.Find(Arg.Any<HttpContext>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Some(new ReportEvidence("adapter", Guid.NewGuid(), target, new string('x', UserReport.MaxEvidenceLength + 1))));
        var result = await ReportEndpoints.Create(
            new([], "reason", "adapter", Guid.NewGuid()), new DefaultHttpContext(), identity, [source], null!, null!,
            null!, null!, null!, TimeProvider.System, null!);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task SourceReportsReserveCapacityBeforeResolvingPrivateEvidence()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var source = Substitute.For<IReportEvidenceSource>();
        source.SourceType.Returns("test");
        var targets = Enumerable.Range(0, UserReport.MaxTargets).Select(_ => Guid.NewGuid()).ToArray();
        var result = await ReportEndpoints.Create(new(targets, "reason", "test", Guid.NewGuid()),
            new DefaultHttpContext(), identity, [source], null!, null!, null!, null!, null!, TimeProvider.System, null!);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await source.DidNotReceive().Find(Arg.Any<HttpContext>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateRequiresAuthenticatedReporter()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        var result = await ReportEndpoints.Create(
            new([Guid.NewGuid()], "reason", null, null),
            new DefaultHttpContext(), identity, [], null!, null!, null!, null!, null!,
            TimeProvider.System, null!);

        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("reason", "profile", null)]
    [InlineData("reason", null, "00000000-0000-0000-0000-000000000001")]
    public async Task CreateRejectsInvalidReasonAndSourceShapes(
        string reason,
        string? sourceType,
        string? sourceIdText)
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        Guid? sourceId = sourceIdText is null ? null : Guid.Parse(sourceIdText);

        var result = await ReportEndpoints.Create(
            new([Guid.NewGuid()], reason, sourceType, sourceId),
            new DefaultHttpContext(), identity, [], null!, null!, null!, null!, null!,
            TimeProvider.System, null!);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ListRejectsInvalidPaginationOrStatus(bool invalidPage)
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var result = await ReportEndpoints.List(
            new DefaultHttpContext(),
            identity,
            null!,
            Substitute.For<IModuleUsers>(),
            Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>(),
            null!,
            invalidPage ? 0 : 1,
            invalidPage ? 20 : 101,
            "unknown");

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task CreateRejectsUnknownEvidenceSource()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var result = await ReportEndpoints.Create(
            new([Guid.NewGuid()], "reason", "unknown", Guid.NewGuid()),
            new DefaultHttpContext(), identity, [], null!, null!, null!, null!, null!,
            TimeProvider.System, null!);

        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task CreateWithProfileEvidencePersistsAReport()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(AuditActor.Anonymous);
        var reporter = await DatabaseSeedHelper.SeedHumanUserAsync(context, "reporter@example.test");
        var target = await DatabaseSeedHelper.SeedHumanUserAsync(context, "target@example.test");
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>())
            .Returns(Some(reporter));
        var conversations = new PrivateMessageStore(context);
        var reports = new ReportStore(context);
        var comments = Substitute.For<IOptionsMonitor<CommentsConfiguration>>();
        comments.CurrentValue.Returns(new CommentsConfiguration());

        var result = await ReportEndpoints.Create(
            new([target], "reason", "profile", target),
            new DefaultHttpContext(),
            identity,
            [],
            new CoreReportEvidenceQueries(context),
            Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>(),
            context,
            reports,
            conversations,
            TimeProvider.System,
            comments);

        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var page = await reports.List(null, 1, 20, false, default);
        Assert.Single(page.Items);
    }

    [Fact]
    public async Task CreateWithoutEvidencePersistsDistinctTargetsAndEmptyEvidence()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(AuditActor.Anonymous);
        var reporter = await DatabaseSeedHelper.SeedHumanUserAsync(context, "direct-reporter@example.test");
        var target = await DatabaseSeedHelper.SeedHumanUserAsync(context, "direct-target@example.test");
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(reporter));
        var reports = new ReportStore(context);

        var result = await ReportEndpoints.Create(
            new([target, target], "  reason  ", null, null), new DefaultHttpContext(), identity,
            [], null!, null!, context, reports, new PrivateMessageStore(context), TimeProvider.System, null!);

        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var report = Assert.Single((await reports.List(null, 1, 20, false, default)).Items);
        Assert.Equal([target], report.Users);
        Assert.Equal("reason", report.Reason);
        Assert.Equal("", report.SourceType);
        Assert.Equal(Guid.Empty, report.SourceId);
        Assert.Null(report.SourceAuthorId);
        Assert.Equal("", report.EvidenceContent);
    }

    [Fact]
    public async Task CreateWithChatEvidencePersistsAReport()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(AuditActor.Anonymous);
        var reporter = await DatabaseSeedHelper.SeedHumanUserAsync(context, "chat-reporter@example.test");
        var author = await DatabaseSeedHelper.SeedHumanUserAsync(context, "chat-author@example.test");
        var chatId = Guid.NewGuid();
        var chat = new ChatMessage("Sensitive chat evidence");
        context.ChatMessages.Add(chat);
        context.Entry(chat).StampVersionedKey(chatId, 1);
        context.Entry(chat).Property<Guid>(ChatMessageConfiguration.AuthorIdProperty).CurrentValue = author;
        await context.SaveChangesAsync();

        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>())
            .Returns(Some(reporter));
        var authorization = Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        authorization.AuthorizeAsync(
                Arg.Any<System.Security.Claims.ClaimsPrincipal>(),
                Arg.Any<object?>(),
                ChatEndpoints.ReadGrant)
            .Returns(Microsoft.AspNetCore.Authorization.AuthorizationResult.Success());
        var comments = Substitute.For<IOptionsMonitor<CommentsConfiguration>>();
        comments.CurrentValue.Returns(new CommentsConfiguration());

        var result = await ReportEndpoints.Create(
            new([author], "chat reason", "chatMessage", chatId),
            new DefaultHttpContext(),
            identity,
            [],
            new CoreReportEvidenceQueries(context),
            authorization,
            context,
            new ReportStore(context),
            new PrivateMessageStore(context),
            TimeProvider.System,
            comments);

        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task CreateWithAdapterEvidencePersistsAReport()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(AuditActor.Anonymous);
        var reporter = await DatabaseSeedHelper.SeedHumanUserAsync(context, "adapter-reporter@example.test");
        var target = await DatabaseSeedHelper.SeedHumanUserAsync(context, "adapter-target@example.test");
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>())
            .Returns(Some(reporter));
        var source = Substitute.For<IReportEvidenceSource>();
        source.SourceType.Returns("adapter");
        source.Find(
                Arg.Any<HttpContext>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(Some(new ReportEvidence("adapter", target, target, "adapter evidence")));
        var result = await ReportEndpoints.Create(
            new([target], "reason", "adapter", target),
            new DefaultHttpContext(),
            identity,
            [source],
            null!,
            Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>(),
            context,
            new ReportStore(context),
            new PrivateMessageStore(context),
            TimeProvider.System,
            Substitute.For<IOptionsMonitor<CommentsConfiguration>>());

        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Theory]
    [InlineData("profile", false, false)]
    [InlineData("chatMessage", false, true)]
    [InlineData("newsComment", false, true)]
    [InlineData("chatMessage", true, false)]
    [InlineData("newsComment", true, true)]
    public async Task CreateRejectsUnavailableBuiltInEvidence(
        string sourceType,
        bool authorizeChat,
        bool newsEnabled)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        TestDbContextFactory.InitializeSchema(context);
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var authorization = Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        authorization.AuthorizeAsync(
                Arg.Any<System.Security.Claims.ClaimsPrincipal>(),
                Arg.Any<object?>(),
                ChatEndpoints.ReadGrant)
            .Returns(authorizeChat
                ? Microsoft.AspNetCore.Authorization.AuthorizationResult.Success()
                : Microsoft.AspNetCore.Authorization.AuthorizationResult.Failed());
        var comments = Substitute.For<IOptionsMonitor<CommentsConfiguration>>();
        comments.CurrentValue.Returns(new CommentsConfiguration { News = newsEnabled });

        var result = await ReportEndpoints.Create(
            new([Guid.NewGuid()], "reason", sourceType, Guid.NewGuid()),
            new DefaultHttpContext(),
            identity,
            [],
            new CoreReportEvidenceQueries(context),
            authorization,
            context,
            null!,
            null!,
            TimeProvider.System,
            comments);

        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task ListDeletedRecordsRequiresDeletedListGrant()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var authorization = Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        authorization.AuthorizeAsync(
                Arg.Any<System.Security.Claims.ClaimsPrincipal>(),
                Arg.Any<object?>(),
                ManagedListExtensions.DeletedRecordsGrant)
            .Returns(Microsoft.AspNetCore.Authorization.AuthorizationResult.Failed());
        var result = await ReportEndpoints.List(
            new DefaultHttpContext(),
            identity,
            null!,
            Substitute.For<IModuleUsers>(),
            authorization,
            null!,
            deleted: true);

        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(result);
    }
}
