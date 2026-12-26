using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Commands;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Behind.Core.WebApi;
using Behind.Forum.Database.Commands;
using Behind.Forum.Domain;
using Behind.Forum.WebApi;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Security.Claims;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreWebApi;

public sealed class NotificationWorkflowTests
{
    [Fact]
    public async Task ForumNotificationsRequireValidEventsAndVisibleTopic()
    {
        using var bed = new SportTestBed();
        await using var context = bed.Read();
        var author = new HumanUser();
        context.Users.Add(author);
        await context.SaveChangesAsync();
        var authorId = context.Entry(author).Property<Guid>("Id").CurrentValue;
        var boards = new ForumBoardCommands(context);
        var board = Assert.IsType<VersionedSaveResult.Saved>(await boards.Create(new ForumBoard("Board", "", null)));
        var posts = new ForumPostCommands(context, Substitute.For<IModuleNotifications>());
        var topic = Assert.IsType<VersionedSaveResult.Saved>(await posts.Create(
            board.Id.Key, null, authorId, new ForumPost("Topic", "Body", PublicationState.Published)));
        var reply = Assert.IsType<VersionedSaveResult.Saved>(await posts.Create(
            board.Id.Key, topic.Id.Key, authorId, new ForumPost("", "Reply", PublicationState.Pending)));
        var access = new ForumNotificationAccess(new Behind.Forum.Database.ForumQueries(context));
        var notice = new ModuleNotification("forum", $"forum-review:{reply.Id.Key}:1", "review", "#/forum", Some(authorId), None);
        foreach (var key in new[] { "", "forum-review", $"other:{reply.Id.Key}:1", "forum-review:not-a-guid:1",
                     $"forum-review:{Guid.NewGuid()}:1" })
        {
            Assert.False(await access.CanReadForUser(authorId, notice with { EventKey = key }, default));
        }
        Assert.True(await access.CanReadForUser(authorId, notice, default));
        Assert.False(await access.CanReadForUser(Guid.NewGuid(), notice, default));
        Assert.True(await access.CanReadForUser(Guid.NewGuid(),
            notice with { EventKey = $"forum-moderation:{reply.Id.Key}:1" }, default));
        Assert.True(await posts.Delete(topic.Id.Key));
        Assert.False(await access.CanReadForUser(authorId, notice, default));
    }

    [Fact]
    public async Task CoreNotificationAccessChecksEventShapeAndCurrentTargets()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(AuditActor.Anonymous);
        var user = await DatabaseSeedHelper.SeedHumanUserAsync(context, "notice-access@example.test");
        var other = Guid.NewGuid();
        var access = new CoreNotificationAccess(context, new PrivateMessageStore(context), Substitute.For<IAccessQueries>());
        var notice = new ModuleNotification("core", "", "notification", "#/notifications", Some(user), None);
        foreach (var eventKey in new[] { "", "registration", "registration:not-a-guid", $"unknown:{user}" })
        {
            Assert.False(await access.CanReadForUser(user, notice with { EventKey = eventKey }, default));
        }
        Assert.False(await access.CanReadForUser(user, notice with { EventKey = $"registration:{other}" }, default));
        Assert.True(await access.CanReadForUser(user, notice with { EventKey = $"registration:{user}" }, default));
        Assert.False(await access.CanReadForUser(other, notice with { EventKey = $"registration-approved:{user}" }, default));
        Assert.True(await access.CanReadForUser(user, notice with { EventKey = $"registration-approved:{user}" }, default));
        Assert.False(await access.CanReadForUser(user, notice with { EventKey = $"report:{Guid.NewGuid()}" }, default));
    }

    [Theory]
    [InlineData(ScheduleNotification.Never, true, 0)]
    [InlineData(ScheduleNotification.Never, false, 0)]
    [InlineData(ScheduleNotification.Always, true, 2)]
    [InlineData(ScheduleNotification.Always, false, 2)]
    [InlineData(ScheduleNotification.Success, true, 2)]
    [InlineData(ScheduleNotification.Success, false, 0)]
    [InlineData(ScheduleNotification.Failure, true, 0)]
    [InlineData(ScheduleNotification.Failure, false, 2)]
    public async Task ScheduleNoticesRespectPolicyAndLiveParticipantAudience(
        ScheduleNotification policy, bool succeeded, int expected)
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(new AuditActor(None, None));
        var direct = new HumanUser();
        var member = new HumanUser();
        var outsider = new HumanUser();
        var role = new UserRole("Schedule participants");
        context.AddRange(direct, member, outsider, role);
        await context.SaveChangesAsync();
        var directId = context.Entry(direct).Property<Guid>("Id").CurrentValue;
        var memberId = context.Entry(member).Property<Guid>("Id").CurrentValue;
        var outsiderId = context.Entry(outsider).Property<Guid>("Id").CurrentValue;
        var roleId = context.Entry(role).Property<Guid>("Id").CurrentValue;
        var membership = new Dictionary<string, object> { ["UserId"] = memberId, ["RoleId"] = roleId };
        context.Set<Dictionary<string, object>>("UserRoles").Add(membership);
        await context.SaveChangesAsync();
        var participants = new ScheduleParticipants([
            new(ScheduleParticipantKind.User, directId.ToString()),
            new(ScheduleParticipantKind.User, directId.ToString()),
            new(ScheduleParticipantKind.Role, roleId.ToString()),
            new(ScheduleParticipantKind.Email, "external@example.test")
        ]);
        var cron = Behind.Common.Scheduling.CronExpression.TryParse("0 * * * *")
            .Match(() => throw new InvalidOperationException(), value => value);
        var schedule = Assert.IsType<VersionedSaveResult.Saved>(await new ScheduleCommands(context)
            .Create(new IScheduleCommands.ScheduleDraft("Schedule", cron, "test", ScheduleParameters.Empty, true, policy, participants)));
        var commands = new ScheduleRunCommands(context);
        var now = DateTimeOffset.UtcNow;
        var draft = new IScheduleRunCommands.ScheduleRunDraft(schedule.Id.Key, "Schedule", "test",
            now, now, None, ScheduleRunStatus.Running, "", Some("#/notifications"), ScheduleRunEmail.NotRequested, 0);
        var running = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(draft));
        await commands.Notify(running.Id.Key);
        Assert.Empty(await context.Notifications.ToListAsync());
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Update(running.Id.Key, running.Id.Version,
            draft with { FinishedAt = Some(now), Status = succeeded ? ScheduleRunStatus.Succeeded : ScheduleRunStatus.Failed }));
        await commands.Notify(running.Id.Key);
        await commands.Notify(running.Id.Key);
        var notices = await context.Notifications
            .Select(notice => new
            {
                notice.TitleKey,
                notice.RequiredGrant,
                RecipientId = EF.Property<Guid?>(notice, NotificationConfiguration.RecipientIdProperty)
            })
            .ToListAsync();
        Assert.Equal(expected, notices.Count);
        var store = new NotificationStore(context);
        Assert.Empty(await store.Candidates(outsiderId));
        Assert.Equal(["external@example.test"], await new ScheduleParticipantQueries(context).Emails(participants));
        if (expected > 0)
        {
            Assert.Single(await store.Candidates(directId));
            var row = Assert.Single(await store.Candidates(memberId));
            var source = new CoreNotificationAccess(context, new PrivateMessageStore(context), Substitute.For<IAccessQueries>());
            var notice = new ModuleNotification(row.ModuleKey, row.EventKey, row.TitleKey, row.Link, Some(memberId), None);
            Assert.True(await source.CanReadForUser(memberId, notice, default));
            context.Set<Dictionary<string, object>>("UserRoles").Remove(membership);
            await context.SaveChangesAsync();
            Assert.False(await source.CanReadForUser(memberId, notice, default));
        }
    }

    [Fact]
    public async Task ScheduleRunNoticeWithoutRunIsNotReadable()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(new AuditActor(None, None));
        var userId = Guid.NewGuid();
        var source = new CoreNotificationAccess(context, new PrivateMessageStore(context), Substitute.For<IAccessQueries>());
        var notice = new ModuleNotification(
            "core", $"schedule-run:{Guid.NewGuid():D}", "notifications.schedule", "#/notifications", Some(userId), None);

        Assert.False(await source.CanReadForUser(userId, notice, default));
    }

    [Fact]
    public async Task RootWorkerAndManifestAreServedWithoutAuthentication()
    {
        await using var host = await StaticFrontendHost.StartAsync(EmbeddedFrontend.CreateFileProvider());
        var worker = await host.Client.GetAsync("/notification-worker.js");
        Assert.True(worker.IsSuccessStatusCode);
        Assert.Contains("javascript", worker.Content.Headers.ContentType!.MediaType!);
        Assert.Contains("addEventListener", await worker.Content.ReadAsStringAsync());
        var manifest = await host.Client.GetAsync("/site.webmanifest");
        Assert.True(manifest.IsSuccessStatusCode);
        var content = await manifest.Content.ReadAsStringAsync();
        Assert.Contains("\"start_url\"", content);
        Assert.Contains("\"scope\"", content);
    }

    [Fact]
    public async Task PrivateMessagesNotifyWithoutEmailAndHiddenRepliesKeepTheirAudience()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(new AuditActor(None, None));
        async Task<Guid> User()
        {
            var user = new HumanUser();
            context.Users.Add(user);
            await context.SaveChangesAsync();
            return context.Entry(user).Property<Guid>("Id").CurrentValue;
        }
        var sender = await User();
        var recipient = await User();
        var hidden = await User();
        var messages = new PrivateMessageStore(context);
        var created = await messages.Create(sender, "private subject", "private text",
            [recipient], [], [hidden], [], true, false);
        Assert.True(created.Succeeded);
        var notifications = new NotificationStore(context);
        Assert.Single(await notifications.Candidates(recipient));
        Assert.Single(await notifications.Candidates(hidden));
        Assert.Empty(await notifications.Candidates(sender));
        Assert.Empty(await context.Set<PrivateMessageEmailDelivery>().ToListAsync());
        var createdId = created.Id.Match(
            () => throw new InvalidOperationException("Expected the created conversation identifier."),
            id => id);
        var reply = await messages.Reply(hidden, createdId, "hidden reply");
        Assert.True(reply.Succeeded);
        Assert.Single(await notifications.Candidates(recipient));
        Assert.Single(await notifications.Candidates(sender));
        var access = Substitute.For<IAccessQueries>();
        access.GetUserAccess(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(UserAccess.Empty);
        var source = new CoreNotificationAccess(context, messages, access);
        var item = Assert.Single(await notifications.Candidates(recipient));
        var notice = new ModuleNotification(item.ModuleKey, item.EventKey, item.TitleKey, item.Link, Some(recipient), None);
        Assert.True(await source.CanReadForUser(recipient, notice, default));
        await messages.Reply(sender, createdId, "second visible reply");
        var recipientRows = await notifications.Candidates(recipient);
        Assert.Collection(recipientRows, _ => { }, _ => { });
        var authorization = new AllowAuthorizationService();
        using var configuration = new ConfigurationManager();
        var inbox = new NotificationInbox(
            notifications, new ModuleCreationOrder(context), authorization, access,
            new ModuleAvailability(configuration), ModuleCatalog.Empty, [source], context,
            new UserSettingQueries(context), configuration, TimeProvider.System);
        access.ClearReceivedCalls();
        var http = new DefaultHttpContext();
        var page = await inbox.List(http, recipient, "inbox", 1, 20);
        Assert.Collection(page.Items, _ => { }, _ => { });
        Assert.Equal(1, authorization.Checks);
        await access.Received(1).GetUserAccess(recipient, Arg.Any<CancellationToken>());
        Assert.True((await messages.SetMailbox(recipient, createdId, "delete")).Succeeded);
        Assert.False(await source.CanReadForUser(recipient, notice, default));
        Assert.Empty((await inbox.List(http, recipient, "inbox", 1, 20)).Items);
        Assert.DoesNotContain("private text", System.Text.Json.JsonSerializer.Serialize(await context.Notifications.ToListAsync()));
    }

    [Fact]
    public async Task ReportsAndApprovalTransitionsRaiseIndependentInboxEvents()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateAuditedContext(new AuditActor(None, None));
        var user = new HumanUser();
        context.Users.Add(user);
        await context.SaveChangesAsync();
        var userId = context.Entry(user).Property<Guid>("Id").CurrentValue;
        var approvals = new UserApprovalCommands(context);
        await approvals.RequireApproval(userId);
        await approvals.RequireApproval(userId);
        Assert.Single(await context.Notifications.ToListAsync());
        Assert.True(await approvals.Approve(userId));
        Assert.False(await approvals.Approve(userId));
        var report = new UserReportDto(new(Guid.NewGuid(), 1), userId, Guid.NewGuid(),
            Guid.NewGuid().ToString(), "private reason", "", Guid.Empty, null, "", "open", null, "", "", "");
        await new ReportStore(context).Save(report, default);
        var notices = await context.Notifications.ToListAsync();
        Assert.Equal(3, notices.Count);
        Assert.Contains(notices, notice => notice.TitleKey == "notifications.report"
            && notice.RequiredGrant == "Report.Manage");
        Assert.Contains(notices, notice => notice.TitleKey == "notifications.registrationApproved"
            && context.Entry(notice).Property<Guid?>(NotificationConfiguration.RecipientIdProperty).CurrentValue == userId);
        Assert.DoesNotContain("private reason", System.Text.Json.JsonSerializer.Serialize(notices));
    }

    [Fact]
    public async Task ForumRaisesModerationAndReviewEventsAndRollsBackFailedPublication()
    {
        using var bed = new SportTestBed();
        await using var context = bed.Read();
        var publisher = Substitute.For<IModuleNotifications>();
        var board = Assert.IsType<VersionedSaveResult.Saved>(
            await new ForumBoardCommands(context).Create(new ForumBoard("Board", "", null)));
        var author = Guid.NewGuid();
        var draft = new ForumPost("Topic", "text", PublicationState.Pending);
        var commands = new ForumPostCommands(context, publisher);
        var post = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(board.Id.Key, null, author, draft));
        await publisher.Received(1).Raise(Arg.Is<ModuleNotification>(notice =>
            notice.ModuleKey == "forum" && notice.TitleKey == "notifications.forumModeration"
            && notice.RequiredGrant == Some("ForumModeration.Manage")), Arg.Any<CancellationToken>());
        await commands.UpdatePost(post.Id.Key, post.Id.Version, draft with { State = PublicationState.Published });
        await publisher.Received(1).Raise(Arg.Is<ModuleNotification>(notice =>
            notice.TitleKey == "notifications.forumReview" && notice.RecipientId == Some(author)), Arg.Any<CancellationToken>());
        publisher.Raise(Arg.Any<ModuleNotification>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<Guid>(new InvalidOperationException("publication failed")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => commands.Create(board.Id.Key, null, author, draft));
        context.ChangeTracker.Clear();
        Assert.Equal(2, await context.ForumPosts.CountAsync());
    }

    [Fact]
    public async Task BackgroundVisibilityAppliesAgeAndLocaleAndRestoresScope()
    {
        using var bed = new SportTestBed();
        await using var context = bed.Read();
        var board = Assert.IsType<VersionedSaveResult.Saved>(
            await new ForumBoardCommands(context).Create(new ForumBoard("Board", "", null)));
        var user = new HumanUser { Birthday = new DateOnly(2015, 1, 1) };
        context.Users.Add(user);
        await context.SaveChangesAsync();
        var userId = context.Entry(user).Property<Guid>("Id").CurrentValue;
        var post = Assert.IsType<VersionedSaveResult.Saved>(await new ForumPostCommands(context, Substitute.For<IModuleNotifications>())
            .Create(board.Id.Key, null, userId, new ForumPost("Topic", "text", PublicationState.Pending)));
        var restriction = new ContentRestriction(nameof(ForumPost), 18);
        context.ContentRestrictions.Add(restriction);
        context.Entry(restriction).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(restriction).Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue = post.Id.Key;
        await context.SaveChangesAsync();
        var notification = new ModuleNotification("forum", $"forum-moderation:{post.Id.Key}:1",
            "notifications.forumModeration", "#/manage/forum", None, Some("ForumModeration.Manage"));
        var source = new ForumNotificationAccess(new Behind.Forum.Database.ForumQueries(context));
        using var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Backend:ContentRestrictions:Enabled"] = "true"
        });
        var oldHidden = new[] { Guid.NewGuid() };
        context.HiddenContentIds = oldHidden;
        using (await NotificationUserScope.Create(context, userId, new UserSettingQueries(context),
                   configuration, new FixedTimeProvider(new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero)), default))
        {
            Assert.False(await source.CanReadForUser(userId, notification, default));
        }
        Assert.Same(oldHidden, context.HiddenContentIds);
        context.HiddenContentIds = [];
        Assert.True(await source.CanReadForUser(userId, notification, default));
        var locale = new ContentLocale(nameof(ForumPost), "hu-HU");
        context.ContentLocales.Add(locale);
        context.Entry(locale).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(locale).Property<Guid>(ContentLocaleConfiguration.EntityIdProperty).CurrentValue = post.Id.Key;
        await context.SaveChangesAsync();
        using (await NotificationUserScope.Create(context, userId, new UserSettingQueries(context),
                   new ConfigurationBuilder().Build(), TimeProvider.System, default))
        {
            Assert.False(await source.CanReadForUser(userId, notification, default));
        }
        Assert.True(context.IncludeAllContentLocales);
    }

    private sealed class AllowAuthorizationService : IAuthorizationService
    {
        public int Checks { get; private set; }

        public Task<AuthorizationResult> AuthorizeAsync(
            ClaimsPrincipal user,
            object? resource,
            IEnumerable<IAuthorizationRequirement> requirements) =>
            Task.FromResult(AuthorizationResult.Success());

        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName)
        {
            Checks++;
            return Task.FromResult(AuthorizationResult.Success());
        }
    }
}
