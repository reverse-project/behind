using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Domain;
using Behind.Core.WebApi;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Security.Claims;
using static Behind.Common.FunctionalExtensions;
namespace Behind.Tests.CoreDatabase;

public sealed class NotificationStoreTests : IDisposable
{
    [Fact]
    public async Task InboxHidesDisabledAndUnknownModulesAndPrivateModerationWithoutAccess()
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        foreach (var (module, key) in new[]
                 {
                     ("enabled", "news"), ("disabled", "news"), ("unknown", "news"),
                     ("core", "private-moderation:report"), ("core", "private-message:message"),
                     ("core", "ordinary")
                 })
        {
            await store.Raise(new ModuleNotification(module, key, key, "#/path", Some(user), None));
        }

        using var configuration = new ConfigurationManager();
        configuration["Backend:Modules:disabled"] = "false";
        var catalog = ModuleCatalog.Create([new ModuleDescriptor("enabled", "Enabled"),
            new ModuleDescriptor("disabled", "Disabled")]).GetOrElse(ModuleCatalog.Empty);
        var access = Substitute.For<IAccessQueries>();
        access.GetUserAccess(user, Arg.Any<CancellationToken>()).Returns(UserAccess.Empty);
        var moduleAccess = Substitute.For<IModuleNotificationAccess>();
        moduleAccess.ModuleKey.Returns("enabled");
        moduleAccess.CanRead(Arg.Any<HttpContext>(), user, Arg.Any<ModuleNotification>(), Arg.Any<CancellationToken>())
            .Returns(true);
        var inbox = new NotificationInbox(store, new ModuleCreationOrder(context), new Grant(), access,
            new ModuleAvailability(configuration), catalog, [moduleAccess], context,
            new Behind.Core.Database.Queries.UserSettingQueries(context), configuration, TimeProvider.System);

        var page = await inbox.List(new DefaultHttpContext(), user, "inbox", 1, 20);
        Assert.Equal(["news"], page.Items.Select(item => item.TitleKey));
        Assert.Equal(1, page.Total);
    }

    private readonly TestDbContextFactory _factory = new();
    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task IdempotenceAndPerUserVersionedReceipts()
    {
        await using var context = _factory.CreateAuditedContext(new AuditActor(None, None));
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        var other = Guid.NewGuid();
        var notification = new ModuleNotification("core", "event", "title", "#/private", None, Some("Test.Read"));
        var id = await store.Raise(notification);
        Assert.Equal(id, await store.Raise(notification));
        Assert.NotEqual(id, await store.Raise(notification with { RecipientId = Some(user) }));
        await Assert.ThrowsAsync<ArgumentException>(() => store.Raise(notification with { RequiredGrant = None }));

        var row = (await store.Candidates(user)).Single(item => item.Id == id);
        Assert.Equal(0, row.Version);
        Assert.True(await store.Change(row, user, 0, "read"));
        Assert.False(await store.Change(row, user, 0, "archive"));
        row = (await store.Candidates(user)).Single(item => item.Id == id);
        Assert.True(row.IsRead);
        Assert.True(await store.Change(row, user, 1, "archive"));
        var otherRow = (await store.Candidates(other)).Single(item => item.Id == id);
        Assert.False(otherRow.IsRead);
        Assert.False(otherRow.IsArchived);
        Assert.Equal(0, otherRow.Version);
        row = (await store.Candidates(user)).Single(item => item.Id == id);
        Assert.True(row.IsArchived);
        Assert.True(await store.Change(row, user, 2, "restore"));
        Assert.Equal(3, (await store.Candidates(user)).Single(item => item.Id == id).Version);
        Assert.Single(await context.AuditLogEntries.Where(item => item.EntityName == nameof(Notification)
            && item.EntityKey == $"{id}:1").ToListAsync());
        var creation = await new ModuleCreationOrder(context).CreatedAtAsync<Notification>([id]);
        Assert.True(creation[id].Match(() => false, _ => true));
    }

    [Fact]
    public async Task RaiseManyPersistsDistinctRecipientNotificationsTogetherAndRemainsIdempotent()
    {
        await using var context = _factory.CreateAuditedContext(new AuditActor(None, None));
        var store = new NotificationStore(context);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var notification = new ModuleNotification("core", "event", "title", "#/private", None, Some("Test.Read"));
        var audience = new[]
        {
            notification with { RecipientId = Some(first) },
            notification with { RecipientId = Some(second) },
            notification with { RecipientId = Some(first) }
        };

        var ids = await store.RaiseMany(audience);
        await store.RaiseMany(audience);

        Assert.Collection(ids.Distinct(), _ => { }, _ => { });
        Assert.Collection(await context.Notifications.ToListAsync(), _ => { }, _ => { });
        Assert.Single(await store.Candidates(first));
        Assert.Single(await store.Candidates(second));
    }

    [Fact]
    public async Task PublisherPropagatesStorageFailureAndCanRetryWithoutLeakingPendingEntries()
    {
        await using var context = _factory.CreateAuditedContext(new AuditActor(None, None));
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        var first = new ModuleNotification("core", "one", "title", "#/path", Some(user), None);
        var second = first with { EventKey = "two" };
        Assert.Empty(await store.RaiseMany([]));
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TRIGGER RejectNotifications BEFORE INSERT ON Notifications BEGIN SELECT RAISE(ABORT, 'storage unavailable'); END;""");
        await Assert.ThrowsAsync<DbUpdateException>(() => store.Raise(first));
        await Assert.ThrowsAsync<DbUpdateException>(() => store.RaiseMany([first, second]));
        Assert.DoesNotContain(context.ChangeTracker.Entries<Notification>(), entry => entry.State == EntityState.Added);
        Assert.DoesNotContain(context.ChangeTracker.Entries<AuditLogEntry>(), entry => entry.State == EntityState.Added);
        Assert.Empty(await context.Notifications.ToListAsync());
        await context.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectNotifications");
        var ids = await store.RaiseMany([first, second]);
        Assert.Equal(2, ids.Count);
        Assert.Equal(2, (await store.Candidates(user)).Count);
    }

    [Fact]
    public async Task ReceiptStorageFailureLeavesNoPendingChangeAndCanBeRetried()
    {
        await using var context = _factory.CreateAuditedContext(new AuditActor(None, None));
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        await store.Raise(new ModuleNotification("core", "event", "title", "#/path", Some(user), None));
        var row = Assert.Single(await store.Candidates(user));
        await context.Database.ExecuteSqlRawAsync(
            """CREATE TRIGGER RejectReceipts BEFORE INSERT ON NotificationReceipts BEGIN SELECT RAISE(ABORT, 'storage unavailable'); END;""");
        await Assert.ThrowsAsync<DbUpdateException>(() => store.Change(row, user, 0, "read"));
        Assert.DoesNotContain(context.ChangeTracker.Entries<NotificationReceipt>(), entry => entry.State == EntityState.Added);
        Assert.DoesNotContain(context.ChangeTracker.Entries<AuditLogEntry>(), entry => entry.State == EntityState.Added);
        Assert.False(Assert.Single(await store.Candidates(user)).IsRead);
        await context.Database.ExecuteSqlRawAsync("DROP TRIGGER RejectReceipts");
        Assert.True(await store.Change(row, user, 0, "read"));
        Assert.True(Assert.Single(await store.Candidates(user)).IsRead);
    }

    [Fact]
    public async Task VisibilityAppliesBeforeCountsActionsAndPush()
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        var gate = new Gate();
        var grant = new Grant();
        var access = Substitute.For<IAccessQueries>();
        access.GetUserAccess(user, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UserAccess([], [new Behind.Core.Domain.Grant("Test.Read")], [])));
        using var configuration = new ConfigurationManager();
        var settings = new Behind.Core.Database.Queries.UserSettingQueries(context);
        var inbox = new NotificationInbox(store, new ModuleCreationOrder(context), grant,
            access, new ModuleAvailability(configuration), ModuleCatalog.Empty, [gate],
            context, settings, configuration, TimeProvider.System);
        var http = new DefaultHttpContext();
        var id = await store.Raise(new ModuleNotification("core", "private", "title", "#/private", Some(user), Some("Test.Read")));
        Assert.Equal(404, await inbox.Change(http, user, Guid.NewGuid(), 0, "read"));
        var first = await inbox.List(http, user, "inbox", 1, 20);
        Assert.Equal(1, first.UnreadCount);
        Assert.Single(await inbox.ListUnreadForUser(http, user));
        Assert.Single(await inbox.ListUnreadForUserWithAccess(user));
        var noSource = new NotificationInbox(store, new ModuleCreationOrder(context), grant,
            access, new ModuleAvailability(configuration), ModuleCatalog.Empty, [],
            context, settings, configuration, TimeProvider.System);
        Assert.Empty(await noSource.ListUnreadForUserWithAccess(user));
        access.GetUserAccess(user, Arg.Any<CancellationToken>()).Returns(Task.FromResult(UserAccess.Empty));
        Assert.Empty(await inbox.ListUnreadForUserWithAccess(user));
        access.GetUserAccess(user, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new UserAccess([], [new Behind.Core.Domain.Grant("Test.Read")], [])));
        gate.Allowed = false;
        Assert.Empty(await inbox.ListUnreadForUserWithAccess(user));
        gate.Allowed = true;
        grant.Allowed = false;
        Assert.Empty((await inbox.List(http, user, "inbox", 1, 20)).Items);
        Assert.Empty(await inbox.ListUnreadForUser(http, user));
        Assert.Equal(404, await inbox.Change(http, user, id, 0, "read"));
        grant.Allowed = true;
        gate.Allowed = false;
        Assert.Equal(0, (await inbox.List(http, user, "inbox", 1, 20)).UnreadCount);
        Assert.Equal(404, await inbox.Change(http, user, id, 0, "read"));
        gate.Allowed = true;
        Assert.Equal(204, await inbox.Change(http, user, id, 0, "archive"));
        Assert.Equal(409, await inbox.Change(http, user, id, 0, "read"));
        Assert.Equal(0, (await inbox.List(http, user, "inbox", 1, 20)).UnreadCount);
        Assert.Single((await inbox.List(http, user, "archived", 1, 20)).Items);
    }

    [Fact]
    public async Task InboxPaginatesFoldersAndCountsOnlyVisibleUnreadItems()
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        for (var index = 0; index < 3; index++)
        {
            await store.Raise(new ModuleNotification(
                "core", $"event-{index}", "title", "#/private", Some(user), None));
        }

        using var configuration = new ConfigurationManager();
        var access = Substitute.For<IAccessQueries>();
        access.GetUserAccess(user, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(UserAccess.Empty));
        var inbox = new NotificationInbox(store, new ModuleCreationOrder(context), new Grant(), access,
            new ModuleAvailability(configuration), ModuleCatalog.Empty, [new Gate()],
            context, new Behind.Core.Database.Queries.UserSettingQueries(context), configuration, TimeProvider.System);
        var http = new DefaultHttpContext();

        var firstPage = await inbox.List(http, user, "inbox", 1, 2);
        Assert.Equal(3, firstPage.Total);
        Assert.Equal(2, firstPage.PageCount);
        Assert.Equal(3, firstPage.UnreadCount);
        Assert.Equal(2, firstPage.Items.Count);

        var archived = (await store.Candidates(user)).First();
        Assert.True(await store.Change(archived, user, archived.Version, "archive"));
        var secondPage = await inbox.List(http, user, "inbox", 2, 1);
        Assert.Equal(2, secondPage.Total);
        Assert.Equal(2, secondPage.UnreadCount);
        Assert.Single(secondPage.Items);
        Assert.Empty((await inbox.List(http, user, "inbox", 3, 1)).Items);

        var archivedPage = await inbox.List(http, user, "archived", 1, 10);
        Assert.Equal(1, archivedPage.Total);
        Assert.Equal(2, archivedPage.UnreadCount);
        Assert.True(Assert.Single(archivedPage.Items).IsArchived);

        var distantPage = await inbox.List(http, user, "inbox", int.MaxValue, 20);
        Assert.Equal(2, distantPage.Total);
        Assert.Equal(1, distantPage.PageCount);
        Assert.Empty(distantPage.Items);
        var emptyPage = await inbox.List(http, Guid.NewGuid(), "inbox", int.MaxValue, 20);
        Assert.Equal(0, emptyPage.Total);
        Assert.Equal(0, emptyPage.PageCount);
        Assert.Empty(emptyPage.Items);
    }

    [Fact]
    public async Task InboxSeparatesReadAndArchivedItemsFromUnreadResults()
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        foreach (var eventKey in new[] { "read", "archive", "unread" })
        {
            await store.Raise(new ModuleNotification(
                "core", eventKey, eventKey, "#/private", Some(user), None));
        }

        var candidates = await store.Candidates(user);
        Assert.True(await store.Change(candidates.Single(item => item.EventKey == "read"), user, 0, "read"));
        Assert.True(await store.Change(candidates.Single(item => item.EventKey == "archive"), user, 0, "archive"));

        using var configuration = new ConfigurationManager();
        var access = Substitute.For<IAccessQueries>();
        access.GetUserAccess(user, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(UserAccess.Empty));
        var inbox = new NotificationInbox(store, new ModuleCreationOrder(context), new Grant(), access,
            new ModuleAvailability(configuration), ModuleCatalog.Empty, [new Gate()],
            context, new Behind.Core.Database.Queries.UserSettingQueries(context), configuration, TimeProvider.System);
        var http = new DefaultHttpContext();

        var unarchived = await inbox.List(http, user, "inbox", 1, 10);
        Assert.Equal(2, unarchived.Total);
        Assert.Equal(1, unarchived.UnreadCount);
        Assert.Contains(unarchived.Items, item => item.Id == candidates.Single(row => row.EventKey == "read").Id && item.IsRead);
        Assert.Contains(unarchived.Items, item => item.Id == candidates.Single(row => row.EventKey == "unread").Id && !item.IsRead);
        Assert.Single(await inbox.ListUnreadForUser(http, user));

        var archived = await inbox.List(http, user, "archived", 1, 10);
        Assert.Equal(1, archived.Total);
        Assert.Equal(1, archived.UnreadCount);
        Assert.True(Assert.Single(archived.Items).IsArchived);
    }

    [Theory]
    [InlineData("https://example.test/")]
    [InlineData("//example.test")]
    [InlineData("#/unsafe\npath")]
    [InlineData("#/%0a")]
    [InlineData("#/%5c")]
    [InlineData("#/bad%")]
    public async Task PublisherRejectsUnsafeLinks(string link)
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var notification = new ModuleNotification("core", "event", "title", link, Some(Guid.NewGuid()), None);
        await Assert.ThrowsAsync<ArgumentException>(() => store.Raise(notification));
    }

    [Fact]
    public async Task PublisherAndReceiptRejectInvalidInput()
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var user = Guid.NewGuid();
        var notification = new ModuleNotification("core", "event", "title", "#/path", Some(user), None);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.Raise(notification with { EventKey = new string('x', Notification.EventKeyMaxLength + 1) }));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            store.Raise(notification with { RequiredGrant = Some(new string('x', Notification.RequiredGrantMaxLength + 1)) }));
        await store.Raise(notification);
        var row = Assert.Single(await store.Candidates(user));
        Assert.False(await store.Change(row, user, -1, "read"));
        Assert.False(await store.Change(row, user, long.MaxValue, "read"));
        Assert.False(await store.Change(row, user, 0, "delete"));
        Assert.Empty(await context.NotificationReceipts.ToListAsync());
    }

    [Fact]
    public async Task PublisherRejectsMissingOrNullParticipantsLinksAndFields()
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var valid = new ModuleNotification("core", "event", "title", "#/path", Some(Guid.NewGuid()), None);
        ModuleNotification[] invalid =
        [
            valid with { RecipientId = None },
            valid with { ModuleKey = null! },
            valid with { ModuleKey = "" },
            valid with { EventKey = null! },
            valid with { TitleKey = null! },
            valid with { TitleKey = " " },
            valid with { Link = null! },
            valid with { Link = "" }
        ];

        foreach (var notification in invalid)
        {
            await Assert.ThrowsAsync<ArgumentException>(() => store.Raise(notification));
        }

        Assert.Empty(await context.Notifications.ToListAsync());
    }

    [Fact]
    public async Task PublisherAcceptsFieldsAtTheirLengthBounds()
    {
        await using var context = _factory.CreateContext();
        var store = new NotificationStore(context);
        var notification = new ModuleNotification(
            new string('m', Notification.ModuleKeyMaxLength),
            new string('e', Notification.EventKeyMaxLength),
            new string('t', Notification.TitleKeyMaxLength),
            "#/" + new string('p', Notification.LinkMaxLength - 2),
            None,
            Some(new string('g', Notification.RequiredGrantMaxLength)));

        var id = await store.Raise(notification);
        var row = Assert.Single(await store.Candidates(Guid.NewGuid()));
        Assert.Equal(id, row.Id);
        Assert.Equal(Notification.ModuleKeyMaxLength, row.ModuleKey.Length);
        Assert.Equal(Notification.EventKeyMaxLength, row.EventKey.Length);
        Assert.Equal(Notification.TitleKeyMaxLength, row.TitleKey.Length);
        Assert.Equal(Notification.LinkMaxLength, row.Link.Length);
        Assert.Equal(Notification.RequiredGrantMaxLength, row.RequiredGrant!.Length);
    }

    [Fact]
    public async Task AuditEntriesPreserveActingAndOnBehalfOfUsers()
    {
        Guid actorId;
        Guid userId;
        await using (var seed = _factory.CreateContext())
        {
            await DatabaseSeedHelper.EnsureBuiltInUsersAsync(seed);
            actorId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "actor@test.com");
            userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "user@test.com");
        }

        await using var context = _factory.CreateAuditedContext(AuditActor.ForSession(userId, Some(actorId)));
        var store = new NotificationStore(context);
        var notificationId = await store.Raise(
            new ModuleNotification("core", "actor-event", "title", "#/path", Some(userId), None));
        var row = Assert.Single(await store.Candidates(userId));
        Assert.Equal(notificationId, row.Id);
        Assert.True(await store.Change(row, userId, row.Version, "read"));

        var actors = await context.AuditLogEntries
            .Where(entry => entry.EntityName == nameof(Notification)
                            || entry.EntityName == nameof(NotificationReceipt))
            .Select(entry => new
            {
                Actor = EF.Property<Guid?>(entry, "UserId"),
                BehalfOf = EF.Property<Guid?>(entry, "BehalfOfId")
            })
            .ToListAsync();
        Assert.Equal(2, actors.Count);
        Assert.All(actors, entry =>
        {
            Assert.Equal(actorId, entry.Actor);
            Assert.Equal(userId, entry.BehalfOf);
        });
    }

    private sealed class Gate : IModuleNotificationAccess
    {
        public string ModuleKey => "core";
        public bool Allowed { get; set; } = true;
        public Task<bool> CanRead(HttpContext http, Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
            Task.FromResult(Allowed);
        public Task<bool> CanReadForUser(Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
            Task.FromResult(Allowed);
    }

    private sealed class Grant : IAuthorizationService
    {
        public bool Allowed { get; set; } = true;
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, IEnumerable<IAuthorizationRequirement> requirements) =>
            Task.FromResult(Allowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) =>
            Task.FromResult(Allowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
    }
}
