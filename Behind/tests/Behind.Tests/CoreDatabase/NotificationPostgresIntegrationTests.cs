using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Contact.Database.Commands;
using Behind.Contact.Domain;
using Behind.Contact.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Commands;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Database.Postgres;
using Behind.Core.Domain;
using Behind.Forum.Database;
using Behind.Forum.Database.Commands;
using Behind.Forum.Domain;
using Behind.Forum.WebApi;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Quotes.WebApi;
using Behind.Sport.WebApi;
using Behind.Web.Database.Postgres;
using Behind.Tests.Helpers;
using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreDatabase;

[Trait("Category", "Integration")]
public sealed class NotificationPostgresIntegrationTests
{
    [Fact]
    public async Task FanSubRegistrationNotificationsCommitWithRegistration()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "fansub-notifications").Build();
        await postgres.StartAsync();
        var catalog = ModuleCatalog.Create([
            FanSubModule.Descriptor, ForumModule.Descriptor, ContactModule.Descriptor,
            QuotesModule.Descriptor, SportModule.Descriptor
        ]).GetOrElse(ModuleCatalog.Empty);
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextPostgres(options, catalog);
        await context.Database.EnsureCreatedAsync();
        var store = new NotificationStore(context);
        var notifications = Substitute.For<IModuleNotifications>();
        var fail = false;
        notifications.Raise(Arg.Any<ModuleNotification>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var id = await store.Raise(call.Arg<ModuleNotification>(), call.Arg<CancellationToken>());
                if (fail)
                {
                    throw new InvalidOperationException("Notification failure.");
                }
                return id;
            });
        notifications.RaiseMany(Arg.Any<IEnumerable<ModuleNotification>>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                var ids = await store.RaiseMany(
                    call.Arg<IEnumerable<ModuleNotification>>(), call.Arg<CancellationToken>());
                if (fail)
                {
                    throw new InvalidOperationException("Notification failure.");
                }
                return ids;
            });
        var commands = new FanSubTeamRegistrationCommands(
            context, new FanSubTeamCommands(context, Substitute.For<IModuleFiles>()), TimeProvider.System, notifications);
        var user = Guid.NewGuid();
        var draft = new FanSubTeamDraft("Test team", "TEST", ["Member"], None, "A team", None);
        var submitted = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(
            await commands.Submit(draft, user));
        Assert.Single(await context.FanSubTeamRegistrationRequests.AsNoTracking().ToListAsync());
        Assert.Single(await context.Notifications.AsNoTracking().ToListAsync());
        Assert.True(await new FanSubNotificationAccess(context).CanReadForUser(user,
            new ModuleNotification(FanSubModuleNames.Key, $"registration:{submitted.Request.Key}:1",
                "fansub.notifications.registrationPending", "#/manage/fansub/team-registration-requests",
                None, Some(FanSubModuleNames.TeamRegistrationModerationGrant)), default));

        fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            commands.Submit(draft with { FullName = "Other team", ShortCode = "OTHER" }, user));
        context.ChangeTracker.Clear();
        Assert.Single(await context.FanSubTeamRegistrationRequests.AsNoTracking().ToListAsync());
        Assert.Single(await context.Notifications.AsNoTracking().ToListAsync());
        Assert.Single(await context.FanSubTeams.AsNoTracking().ToListAsync());

        fail = false;
        var linkCommands = new FanSubTeamMemberAccountLinkCommands(context, TimeProvider.System, notifications);
        var pendingLink = Assert.IsType<VersionedSaveResult.Saved>(await linkCommands.RequestLink(
            submitted.Team.Key, submitted.Team.Version, 0, user, user));
        var linkNotice = new ModuleNotification(FanSubModuleNames.Key,
            $"account-link:{pendingLink.Id.Key}:{pendingLink.Id.Version}", "fansub.notifications.accountLinkPending",
            "#/manage/fansub/team-member-account-links", None,
            Some(FanSubModuleNames.TeamMemberAccountModerationGrant));
        Assert.True(await new FanSubNotificationAccess(context).CanReadForUser(user, linkNotice, default));
        var countBeforeReview = await context.Notifications.AsNoTracking().CountAsync();
        fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => linkCommands.Review(
            pendingLink.Id.Key, pendingLink.Id.Version, Guid.NewGuid(), FanSubTeamMemberAccountLinkDecision.Approve, None));
        context.ChangeTracker.Clear();
        Assert.Equal(countBeforeReview, await context.Notifications.AsNoTracking().CountAsync());
        Assert.Equal(FanSubTeamMemberAccountLinkStatus.Pending,
            (await context.FanSubTeamMemberAccountLinks.AsNoTracking().SingleAsync()).Status);
        fail = false;
        Assert.IsType<VersionedSaveResult.Saved>(await linkCommands.Review(
            pendingLink.Id.Key, pendingLink.Id.Version, Guid.NewGuid(), FanSubTeamMemberAccountLinkDecision.Approve, None));

        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var property = new IntellectualProperty("Property", "");
        var work = new Work("Work", "", WorkKind.Manga);
        var unit = new WorkUnit("Episode", 1);
        var release = new Release("en-US", ReleaseStatus.Draft, "");
        var membership = new ReleaseTeamMembership();
        context.AddRange(property, work, unit, release, membership);
        context.Entry(property).StampVersionedKey(propertyId, 1);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        context.Entry(unit).StampVersionedKey(unitId, 1);
        context.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        context.Entry(release).StampVersionedKey(releaseId, 1);
        context.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        context.Entry(membership).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
        context.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(membership).Property<Guid>("TeamId").CurrentValue = submitted.Team.Key;
        context.Entry(membership).Property<long>("TeamVersion").CurrentValue = submitted.Team.Version;
        await context.SaveChangesAsync();
        var approvedRegistration = await commands.Review(submitted.Request.Key, submitted.Request.Version,
            Guid.NewGuid(), FanSubTeamRegistrationStatus.Approved, None);
        Assert.IsType<VersionedSaveResult.Saved>(approvedRegistration);
        var submissions = new FanSubReleaseSubmissionCommands(context, TimeProvider.System, notifications);
        var releaseSubmission = Assert.IsType<VersionedSaveResult.Saved>(
            await submissions.Submit(releaseId, 1, submitted.Team.Key, user));
        var notice = new ModuleNotification(FanSubModuleNames.Key,
            $"release-submission:{releaseSubmission.Id.Key}:1", "fansub.notifications.releasePending",
            "#/manage/fansub/release-submissions", None, Some(FanSubModuleNames.ReleaseSubmissionModerationGrant));
        Assert.True(await new FanSubNotificationAccess(context).CanReadForUser(user, notice, default));
        var notificationCount = await context.Notifications.AsNoTracking().CountAsync();
        fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => submissions.Review(
            releaseSubmission.Id.Key, releaseSubmission.Id.Version, Guid.NewGuid(),
            FanSubReleaseSubmissionStatus.Rejected, None));
        context.ChangeTracker.Clear();
        Assert.Equal(notificationCount, await context.Notifications.AsNoTracking().CountAsync());
        var persisted = await context.FanSubReleaseSubmissions.AsNoTracking().SingleAsync();
        Assert.Equal(FanSubReleaseSubmissionStatus.Pending, persisted.Status);

        fail = false;
        Assert.IsType<VersionedSaveResult.Saved>(await submissions.Review(
            releaseSubmission.Id.Key, releaseSubmission.Id.Version, Guid.NewGuid(),
            FanSubReleaseSubmissionStatus.Approved, None));
        var delivery = new ReleaseDeliveryItem(ReleaseDeliveryKind.WebLink, "Subtitles", null,
            "https://example.org/subtitles.srt");
        context.Add(delivery);
        context.Entry(delivery).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(delivery).Property<Guid>("ReleaseId").CurrentValue = releaseId;
        context.Entry(delivery).Property<long>("ReleaseVersion").CurrentValue = 1;
        await context.SaveChangesAsync();
        Assert.True(await new FanSubWorkSubscriptions(context).Set(user, workId, true));
        var secondSubscriber = Guid.NewGuid();
        Assert.True(await new FanSubWorkSubscriptions(context).Set(secondSubscriber, workId, true));
        var releaseCommands = new ReleaseCommands(context, Substitute.For<IModuleFiles>(), notifications);
        notificationCount = await context.Notifications.AsNoTracking().CountAsync();
        fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => releaseCommands.Publish(releaseId, 1, 1024, 1024));
        context.ChangeTracker.Clear();
        Assert.Equal(notificationCount, await context.Notifications.AsNoTracking().CountAsync());
        Assert.False(await context.Releases.AnyAsync(row => row.Status == ReleaseStatus.Published));
        fail = false;
        var published = Assert.IsType<VersionedSaveResult.Saved>(
            await releaseCommands.Publish(releaseId, 1, 1024, 1024));
        var workNotice = new ModuleNotification(FanSubModuleNames.Key,
            $"work-release:{releaseId}:{published.Id.Version}", "fansub.notifications.workRelease",
            $"#/fansub/reader/{releaseId}", Some(user), Some(FanSubModuleNames.TranslationReadGrant));
        Assert.True(await new FanSubNotificationAccess(context).CanReadForUser(user, workNotice, default));
        Assert.Single(await store.Candidates(user), row => row.EventKey == workNotice.EventKey && row.RecipientId == user);
        Assert.Single(await store.Candidates(secondSubscriber),
            row => row.EventKey == workNotice.EventKey && row.RecipientId == secondSubscriber);
        Assert.Equal(notificationCount + 2, await context.Notifications.AsNoTracking().CountAsync());
        await notifications.Received(2).RaiseMany(
            Arg.Any<IEnumerable<ModuleNotification>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ModuleHooksPersistAndCheckSourcesInFlattenedPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "notification-modules").Build();
        await postgres.StartAsync();
        var catalog = ModuleCatalog.Create([
            ForumModule.Descriptor, ContactModule.Descriptor, QuotesModule.Descriptor, SportModule.Descriptor
        ]).GetOrElse(ModuleCatalog.Empty);
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextPostgres(options, catalog);
        await context.Database.EnsureCreatedAsync();
        await using (var versions = new VersioningContextPostgres(
                         new DbContextOptionsBuilder<VersioningContextPostgres>()
                             .UseNpgsql(postgres.GetConnectionString(), provider =>
                                 provider.MigrationsHistoryTable(VersioningContextPostgres.MigrationsHistoryTable)).Options))
        {
            await versions.Database.MigrateAsync();
        }
        var author = new HumanUser();
        context.Users.Add(author);
        await context.SaveChangesAsync();
        var authorId = context.Entry(author).Property<Guid>("Id").CurrentValue;
        var store = new NotificationStore(context);
        var board = Assert.IsType<VersionedSaveResult.Saved>(
            await new ForumBoardCommands(context).Create(new ForumBoard("Board", "", null)));
        var draft = new ForumPost("Topic", "Forum body", PublicationState.Pending);
        var posts = new ForumPostCommands(context, store);
        var post = Assert.IsType<VersionedSaveResult.Saved>(await posts.Create(board.Id.Key, null, authorId, draft));
        Assert.IsType<VersionedSaveResult.Saved>(await posts.UpdatePost(post.Id.Key, post.Id.Version,
            draft with { State = PublicationState.Published }));
        var form = Assert.IsType<VersionedSaveResult.Saved>(await new ContactFormCommands(context).Create(
            new ContactForm("Contact", "", "", ContactSubjectMode.FreeText, new ContactSubjects([]), new ContactFieldSchema([]))));
        var request = Assert.IsType<VersionedSaveResult.Saved>(await new ContactRequestCommands(context, store).Create(
            form.Id.Key, new ContactRequest("Contact", "", "Name", "sender@example.test", "Subject",
                "Contact body", ContactFieldValues.Empty, ContactDeliveryStatus.NotRequested)));
        var notices = await context.Notifications.AsNoTracking().ToListAsync();
        Assert.Equal(3, notices.Count);
        Assert.Contains(notices, item => item.TitleKey == "notifications.forumModeration" && item.RequiredGrant == "ForumModeration.Manage");
        var review = Assert.Single(notices, item => item.TitleKey == "notifications.forumReview");
        var notice = new ModuleNotification(review.ModuleKey, review.EventKey, review.TitleKey, review.Link, Some(authorId), Some("Forum.Read"));
        var forum = new ForumNotificationAccess(new ForumQueries(context));
        Assert.True(await forum.CanReadForUser(authorId, notice, default));
        Assert.False(await forum.CanReadForUser(Guid.NewGuid(), notice, default));
        Assert.True(await new ForumBoardCommands(context).Delete(board.Id.Key));
        Assert.False(await forum.CanReadForUser(authorId, notice, default));
        var contact = new ContactNotificationAccess(context);
        var contactNotice = new ModuleNotification("contact", $"contact-request:{request.Id.Key}",
            "notifications.contactRequest", "#/administration/contact", None, Some("Contact.Read"));
        Assert.True(await contact.CanReadForUser(authorId, contactNotice, default));
        Assert.True(await new ContactRequestCommands(context, store).Delete(request.Id.Key));
        Assert.False(await contact.CanReadForUser(authorId, contactNotice, default));
        Assert.DoesNotContain("Forum body", System.Text.Json.JsonSerializer.Serialize(notices));
        Assert.DoesNotContain("Contact body", System.Text.Json.JsonSerializer.Serialize(notices));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FreshAndUpgradePreserveDataAndConcurrentPublicationIsIdempotent(bool upgrade)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "notifications").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(() => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new CoreContextPostgres(options);
        var existingId = Guid.NewGuid();
        if (upgrade)
        {
            await context.GetService<IMigrator>().MigrateAsync("20261127201546_AddServiceUsers");
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO "ContentRestrictions" ("Key", "Version", "EntityType", "EntityId", "MinimumAge")
                VALUES ({existingId}, {1L}, {"News"}, {existingId}, {18})
                """);
        }

        await context.Database.MigrateAsync();
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Equal(upgrade ? 1 : 0, await context.ContentRestrictions.CountAsync(item =>
            EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == existingId));

        var user = Guid.NewGuid();
        var notice = new ModuleNotification("core", "event", "title", "#/resource", Some(user), None);
        async Task<Guid> Publish()
        {
            await using var connection = new CoreContextPostgres(options);
            return await new NotificationStore(connection).Raise(notice);
        }
        var ids = await Task.WhenAll(Publish(), Publish());
        Assert.Equal(ids[0], ids[1]);
        Assert.Single(await context.Notifications.ToListAsync());
        var audit = await context.AuditLogEntries.SingleAsync(item => item.EntityName == nameof(Notification));
        Assert.Equal(TimeSpan.Zero, audit.Timestamp.Offset);
        Assert.Equal($"{ids[0]}:1", audit.EntityKey);
        var store = new NotificationStore(context);
        var row = Assert.Single(await store.Candidates(user));
        async Task<bool> Change(string action)
        {
            await using var connection = new CoreContextPostgres(options);
            return await new NotificationStore(connection).Change(row, user, 0, action);
        }
        var changes = await Task.WhenAll(Change("archive"), Change("read"));
        Assert.Single(changes, result => result);
        Assert.False(await store.Change(row, user, 0, "read"));
        Assert.Single(await context.NotificationReceipts.ToListAsync());
        var subscriptionId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var subscription = new WebPushSubscription("https://push.example.test", "key", "secret", true);
        context.Add(subscription).StampVersionedKey(subscriptionId, 1);
        context.Entry(subscription).Property<Guid>("UserId").CurrentValue = user;
        context.Entry(subscription).Property<Guid>("SessionId").CurrentValue = sessionId;
        var deliveryId = Guid.NewGuid();
        var delivery = new WebPushDelivery("pending", 0);
        context.Add(delivery).StampVersionedKey(deliveryId, 1);
        context.Entry(delivery).Property<Guid>("NotificationId").CurrentValue = ids[0];
        context.Entry(delivery).Property<Guid>("SubscriptionId").CurrentValue = subscriptionId;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        Assert.Single(await context.WebPushSubscriptions.ToListAsync());
        Assert.Single(await context.WebPushDeliveries.ToListAsync());
        Assert.Empty(await store.Candidates(Guid.NewGuid()));
        await context.Database.MigrateAsync();
        Assert.Single(await context.Notifications.ToListAsync());

        await using (var versions = new VersioningContextPostgres(
                         new DbContextOptionsBuilder<VersioningContextPostgres>()
                             .UseNpgsql(postgres.GetConnectionString(), provider =>
                                 provider.MigrationsHistoryTable(VersioningContextPostgres.MigrationsHistoryTable)).Options))
        {
            await versions.Database.MigrateAsync();
        }
        var sender = new HumanUser();
        var recipient = new HumanUser();
        context.AddRange(sender, recipient);
        await context.SaveChangesAsync();
        var senderId = context.Entry(sender).Property<Guid>("Id").CurrentValue;
        var recipientId = context.Entry(recipient).Property<Guid>("Id").CurrentValue;
        var messages = new PrivateMessageStore(context);
        Assert.True((await messages.Create(senderId, "Private subject", "Private body",
            [recipientId], [], [], [], false, false)).Succeeded);
        var approvals = new UserApprovalCommands(context);
        await approvals.RequireApproval(recipientId);
        Assert.True(await approvals.Approve(recipientId));
        var report = new UserReportDto(new(Guid.NewGuid(), 1), recipientId, Guid.NewGuid(),
            Guid.NewGuid().ToString(), "Private reason", "", Guid.Empty, null, "", "open", null, "", "", "");
        await new ReportStore(context).Save(report, default);
        context.ChangeTracker.Clear();
        var emitted = await context.Notifications
            .Select(item => new
            {
                item.TitleKey,
                item.RequiredGrant,
                RecipientId = EF.Property<Guid?>(item, NotificationConfiguration.RecipientIdProperty)
            })
            .ToListAsync();
        Assert.Equal(5, emitted.Count);
        Assert.Contains(emitted, item => item.TitleKey == "notifications.privateMessage" && item.RecipientId == recipientId);
        Assert.Contains(emitted, item => item.TitleKey == "notifications.registrationApproved" && item.RecipientId == recipientId);
        Assert.Contains(emitted, item => item.TitleKey == "notifications.report" && item.RequiredGrant == "Report.Manage");
        var completeNotifications = await context.Notifications.AsNoTracking().ToListAsync();
        Assert.DoesNotContain("Private body", System.Text.Json.JsonSerializer.Serialize(completeNotifications));
        Assert.DoesNotContain("Private reason", System.Text.Json.JsonSerializer.Serialize(completeNotifications));
    }

}
