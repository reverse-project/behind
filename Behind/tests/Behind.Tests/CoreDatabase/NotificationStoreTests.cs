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
