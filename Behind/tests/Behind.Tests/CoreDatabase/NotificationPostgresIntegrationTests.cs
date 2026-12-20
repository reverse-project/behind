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
