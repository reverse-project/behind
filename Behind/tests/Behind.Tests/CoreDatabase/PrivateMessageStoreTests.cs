using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Sqlite;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Behind.Common.Database;
using Behind.Common;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreDatabase;

public sealed class PrivateMessageStoreTests : IDisposable
{
    private readonly TestDbContextFactory _factory = new();
    private readonly Guid _sender;
    private readonly Guid _recipient;
    private readonly Guid _hidden;
    private readonly Guid _other;
    private readonly Guid _role;

    private static T Value<T>(Option<T> option) =>
        option.Match(() => throw new InvalidOperationException("Expected an option value."), value => value);

    public PrivateMessageStoreTests()
    {
        using var context = Context();
        _sender = SeedUser(context, "sender@example.test");
        _recipient = SeedUser(context, "recipient@example.test");
        _hidden = SeedUser(context, "hidden@example.test");
        _other = SeedUser(context, "other@example.test");
        var role = new UserRole("members");
        context.Roles.Add(role);
        context.SaveChangesAsync().GetAwaiter().GetResult();
        _role = context.Entry(role).Property<Guid>("Id").CurrentValue;
    }

    [Fact]
    public async Task BlockedHiddenRecipientCannotReplyPrivatelyInMultiRecipientConversation()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var created = await store.Create(_sender, "subject", "initial", [_recipient], [], [_hidden], [], true, false);
        Assert.True(created.Succeeded);
        Assert.True((await store.SetBlock(_sender, _hidden, true)).Succeeded);
        var reply = await store.Reply(_hidden, MessageId(created), "blocked private contact");
        Assert.False(reply.Succeeded);
        Assert.Single(Value(await store.Find(_sender, MessageId(created))).Messages);
    }

    [Fact]
    public async Task HiddenRepliesDoNotAffectOtherViewersOrExposeEvidence()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var created = await store.Create(_sender, "subject", "initial", [_recipient], [], [_hidden], [], true, false);
        Assert.True(created.Succeeded);
        var id = MessageId(created);
        var before = Assert.Single((await store.List(_recipient, "inbox")).Items);
        var reply = await store.Reply(_hidden, id, "secret");
        Assert.True(reply.Succeeded);
        var after = Assert.Single((await store.List(_recipient, "inbox")).Items);
        Assert.Equal(before, after);
        var visible = Value(await store.Find(_recipient, id));
        Assert.Single(visible.Messages);
        Assert.DoesNotContain(visible.Participants, x => x.Id == _hidden);
        Assert.True((await store.FindEvidence(_recipient, MessageId(reply))).IsNone());
        Assert.Equal("secret", Value(await store.FindEvidence(_sender, MessageId(reply))).Content);
        Assert.Equal(2, Value(await store.Find(_hidden, id)).Messages.Count);
        Assert.False((await store.Reply(_recipient, id, "probe", MessageId(reply))).Succeeded);
    }

    [Fact]
    public async Task RoleMembershipIsLiveAndMailboxStateIsPerUser()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        Assert.False((await store.Create(_sender, "empty", "initial", [], [_role], [], [], true, false, true)).Succeeded);
        await AddRole(context, _other, _role);
        var created = await store.Create(_sender, "subject", "initial", [], [_role], [], [], true, false, true);
        var id = MessageId(created);
        Assert.True((await store.Find(_recipient, id)).IsNone());
        await AddRole(context, _recipient, _role);
        Assert.Single(Value(await store.Find(_recipient, id)).Messages);
        Assert.True((await store.SetMailbox(_recipient, id, "read")).Succeeded);
        Assert.Single((await store.List(_recipient, "read")).Items);
        Assert.Single((await store.List(_other, "inbox")).Items);
        Assert.True((await store.SetMailbox(_recipient, id, "delete")).Succeeded);
        Assert.Single((await store.List(_recipient, "deleted")).Items);
        Assert.False((await store.Find(_other, id)).IsNone());
        Assert.True((await store.SetMailbox(_recipient, id, "restore")).Succeeded);
        Assert.Single((await store.List(_recipient, "read")).Items);
        Assert.True((await store.Leave(_recipient, id)).Succeeded);
        Assert.True((await store.Find(_recipient, id)).IsNone());
        Assert.True((await store.Join(_recipient, id)).Succeeded);
        Assert.False((await store.Find(_recipient, id)).IsNone());
        var membership = await context.Set<Dictionary<string, object>>("UserRoles")
            .SingleAsync(x => EF.Property<Guid>(x, "UserId") == _recipient && EF.Property<Guid>(x, "RoleId") == _role);
        context.Remove(membership);
        await context.SaveChangesAsync();
        Assert.True((await store.Find(_recipient, id)).IsNone());
    }

    [Fact]
    public async Task BlocksApplyBothWaysAndSystemRepliesArePrivate()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        Assert.True((await store.SetBlock(_recipient, _sender, true)).Succeeded);
        Assert.False((await store.Create(_sender, "subject", "initial", [_recipient], [], [], [], false, false)).Succeeded);
        Assert.False((await store.Create(_recipient, "subject", "initial", [_sender], [], [], [], false, false)).Succeeded);
        var created = await store.Create(_sender, "notice", "initial", [_recipient, _hidden], [], [], [], true, true, true);
        Assert.True(created.Succeeded);
        var id = MessageId(created);
        var reply = await store.Reply(_recipient, id, "private response");
        Assert.True(reply.Succeeded);
        Assert.Single(Value(await store.Find(_hidden, id)).Messages);
        Assert.Equal(2, Value(await store.Find(_other, id, systemModerator: true)).Messages.Count);
        Assert.True((await store.Find(_other, id)).IsNone());
        Assert.False((await store.Reply(_other, id, "no", systemModerator: true)).Succeeded);
        Assert.True((await store.SetBlock(_recipient, _sender, false)).Succeeded);
        Assert.Empty(await store.Blocks(_recipient));
    }

    [Fact]
    public async Task ReportConversationIsRestrictedToReporterAndReportModerators()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var id = await store.CreateReport(_sender, "report", "reason");
        Assert.True((await store.Find(_other, id, systemModerator: true)).IsNone());
        Assert.False((await store.Find(_other, id, reportModerator: true)).IsNone());
        await store.AppendReportMessage(id, _other, "moderator response");
        Assert.Equal(2, Value(await store.Find(_sender, id)).Messages.Count);
        Assert.True((await store.Reply(_other, id, "further", reportModerator: true)).Succeeded);
        Assert.Equal(3, Value(await store.Find(_sender, id)).Messages.Count);
        Assert.True((await store.Find(_recipient, id)).IsNone());
        await store.DeleteReportConversation(id, CancellationToken.None);
        Assert.True((await store.Find(_sender, id)).IsNone());
    }

    [Fact]
    public async Task ReportMessagesRejectInvalidInputAndUnknownParticipants()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateReport(_sender, " ", "reason"));
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateReport(_sender, new string('x', 201), "reason"));
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateReport(_sender, "report", " "));
        await Assert.ThrowsAsync<ArgumentException>(() => store.CreateReport(Guid.NewGuid(), "report", "reason"));
        var report = await store.CreateReport(_sender, "report", "reason");
        await Assert.ThrowsAsync<ArgumentException>(() => store.AppendReportMessage(report, _sender, " "));
        await Assert.ThrowsAsync<ArgumentException>(() => store.AppendReportMessage(Guid.NewGuid(), _sender, "message"));
        await Assert.ThrowsAsync<ArgumentException>(() => store.AppendReportMessage(report, Guid.NewGuid(), "message"));
        Assert.Single(Value(await store.Find(_sender, report)).Messages);
    }

    [Fact]
    public async Task InvitationsValidateRecipientsAndKeepExistingParticipants()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var id = MessageId(await store.Create(_sender, "group", "history", [_recipient], [], [], [], true, false));
        Assert.Equal(Some("invalid-recipients"), (await store.Invite(_sender, id, [], [], [], [])).Error);
        Assert.Equal(Some("invalid-recipients"), (await store.Invite(_sender, id, [_other], [], [_other], [])).Error);
        Assert.Equal(Some("invalid-recipients"), (await store.Invite(_sender, id, [Guid.NewGuid()], [], [], [])).Error);
        Assert.Equal(Some("invalid-recipients"),
            (await store.Invite(_sender, id, [], [Guid.NewGuid()], [], [], systemModerator: true)).Error);
        var tooMany = Enumerable.Range(0, PrivateMessageStore.MaxRecipients).Select(_ => Guid.NewGuid()).ToArray();
        Assert.Equal(Some("invalid-recipients"), (await store.Invite(_sender, id, tooMany, [], [], [])).Error);
        Assert.True((await store.Invite(_sender, id, [_recipient], [], [], [])).Succeeded);
        Assert.True((await store.Find(_other, id)).IsNone());
        Assert.Equal("history", Assert.Single(Value(await store.Find(_recipient, id)).Messages).Content);
    }

    [Fact]
    public async Task BlockingAndReplyValidationRejectInvalidTargets()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        Assert.Equal(Some("invalid"), (await store.SetBlock(_sender, _sender, true)).Error);
        Assert.Equal(Some("not-found"), (await store.SetBlock(_sender, Guid.NewGuid(), true)).Error);
        var id = MessageId(await store.Create(_sender, "subject", "initial", [_recipient], [], [], [], false, false));
        Assert.Equal(Some("invalid"), (await store.Reply(_recipient, id, " ")).Error);
        Assert.Equal(Some("not-found"), (await store.Reply(_other, id, "message")).Error);
        Assert.Equal(Some("invalid-reply"), (await store.Reply(_recipient, id, "message", Some(Guid.NewGuid()))).Error);
        Assert.True((await store.FindEvidence(_sender, Guid.NewGuid())).IsNone());
        Assert.Single(Value(await store.Find(_recipient, id)).Messages);
    }

    [Fact]
    public async Task NewVisibleRepliesRestoreUnreadStateAndCrossThreadRepliesAreRejected()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var first = MessageId(await store.Create(_sender, "one", "one", [_recipient], [], [], [], false, false));
        var second = MessageId(await store.Create(_sender, "two", "two", [_recipient], [], [], [], false, false));
        var firstMessage = Assert.Single(Value(await store.Find(_recipient, first)).Messages);
        Assert.NotNull(firstMessage.CreatedAt);
        Assert.False((await store.Reply(_recipient, second, "bad", firstMessage.Id)).Succeeded);
        Assert.True((await store.SetMailbox(_recipient, first, "read")).Succeeded);
        Assert.Single((await store.List(_recipient, "read")).Items);
        Assert.True((await store.Reply(_sender, first, "new")).Succeeded);
        Assert.Empty((await store.List(_recipient, "read")).Items);
        Assert.Equal(2, (await store.List(_recipient, "inbox")).Total);
    }

    [Fact]
    public async Task ReportConversationOperationsParticipateInCallerTransaction()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            var id = await store.CreateReport(_sender, "report", "reason");
            await store.AppendReportMessage(id, _other, "response");
            Assert.False((await store.Find(_sender, id)).IsNone());
            await transaction.RollbackAsync();
        }

        context.ChangeTracker.Clear();
        Assert.Empty((await store.List(_sender, "sent")).Items);
        var ordinary = MessageId(await store.Create(_sender, "ordinary", "message", [_recipient], [], [], [], false, false));
        await store.DeleteReportConversation(ordinary, CancellationToken.None);
        Assert.False((await store.Find(_sender, ordinary)).IsNone());
    }

    [Fact]
    public async Task DeletingReportRemovesItsMessagesReadsMailboxesAndPendingEmail()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var report = await store.CreateReport(_sender, "report", "reason");
        await store.AppendReportMessage(report, _other, "moderator response");
        var message = Value(await store.Find(_sender, report)).Messages.Single(item => item.AuthorId == _other);
        Assert.True((await store.SetMailbox(_sender, report, "read")).Succeeded);
        Assert.True((await store.SetMailbox(_sender, report, "delete")).Succeeded);
        var emails = new PrivateMessageEmailStore(context);
        var delivery = Guid.NewGuid();
        emails.Stage(new PrivateMessageEmailDeliveryDto(new(delivery, 1), report, message.Id,
            _sender, "sender@example.test", "pending", 0));
        await context.SaveChangesAsync();
        Assert.Single(await emails.Pending(CancellationToken.None));
        Assert.NotEmpty(await context.PrivateMessageReads.ToListAsync());
        Assert.NotEmpty(await context.PrivateMailboxes.ToListAsync());

        await store.DeleteReportConversation(report, CancellationToken.None);

        Assert.True((await store.Find(_sender, report)).IsNone());
        Assert.Empty(await context.PrivateMessages.ToListAsync());
        Assert.Empty(await context.PrivateMessageReads.ToListAsync());
        Assert.Empty(await context.PrivateMailboxes.ToListAsync());
        Assert.Empty(await emails.Pending(CancellationToken.None));
    }

    [Fact]
    public async Task HiddenRoleRepliesAreNeverExposedToOtherRoleMembers()
    {
        await using var context = Context(true);
        await AddRole(context, _hidden, _role);
        await AddRole(context, _other, _role);
        var store = new PrivateMessageStore(context);
        var id = MessageId(await store.Create(_sender, "role", "message", [_recipient], [], [], [_role], true, false, true));
        var reply = await store.Reply(_hidden, id, "role secret");
        Assert.True(reply.Succeeded);
        Assert.Single(Value(await store.Find(_other, id)).Messages);
        Assert.True((await store.FindEvidence(_other, MessageId(reply))).IsNone());
        Assert.DoesNotContain(Value(await store.Find(_recipient, id)).Participants, x => x.Id == _role);
    }

    [Fact]
    public async Task ConcurrentInitialMailboxVersionsCannotBothPersist()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var conversation = MessageId(await store.Create(_sender, "subject", "initial", [_recipient], [], [], [], false, false));
        var firstId = Guid.NewGuid();
        var first = new PrivateMailbox(false, false);
        await context.PrivateMailboxes.AddAsync(first);
        context.Entry(first).StampVersionedKey(firstId, 1);
        context.Entry(first).Property<Guid>(PrivateMessagingProperties.ConversationId).CurrentValue = conversation;
        context.Entry(first).Property<Guid>(PrivateMessagingProperties.UserId).CurrentValue = _recipient;
        await context.SaveChangesAsync();
        var secondId = Guid.NewGuid();
        var conflicting = new PrivateMailbox(true, false);
        await context.PrivateMailboxes.AddAsync(conflicting);
        context.Entry(conflicting).StampVersionedKey(secondId, 1);
        context.Entry(conflicting).Property<Guid>(PrivateMessagingProperties.ConversationId).CurrentValue = conversation;
        context.Entry(conflicting).Property<Guid>(PrivateMessagingProperties.UserId).CurrentValue = _recipient;
        await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
    }

    [Fact]
    public async Task OwnerCanInvitePeersWhoCanAccessHistoryAndLeaveAndRejoin()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var id = MessageId(await store.Create(_sender, "group", "history", [_recipient], [], [], [], true, false));
        Assert.False((await store.Join(_other, id)).Succeeded);
        Assert.False((await store.Invite(_recipient, id, [_other], [], [], [])).Succeeded);
        Assert.True((await store.Invite(_sender, id, [], [], [_other], [])).Succeeded);
        Assert.Equal("history", Assert.Single(Value(await store.Find(_other, id)).Messages).Content);
        Assert.DoesNotContain(Value(await store.Find(_recipient, id)).Participants, x => x.Id == _other);
        Assert.False((await store.Invite(_sender, id, [_other], [], [], [])).Succeeded);
        Assert.True((await store.Leave(_sender, id)).Succeeded);
        Assert.True((await store.Find(_sender, id)).IsNone());
        var left = Assert.Single((await store.List(_sender, "left")).Items);
        Assert.Equal(id, left.Id);
        Assert.Null(left.UpdatedAt);
        Assert.False((await store.Invite(_sender, id, [_hidden], [], [], [])).Succeeded);
        Assert.True((await store.Join(_sender, id)).Succeeded);
        Assert.True((await store.Invite(_sender, id, [_hidden], [], [], [])).Succeeded);
        Assert.True((await store.Leave(_other, id)).Succeeded);
        Assert.True((await store.Find(_other, id)).IsNone());
        Assert.True((await store.Join(_other, id)).Succeeded);
        Assert.False((await store.Find(_other, id)).IsNone());
    }

    [Fact]
    public async Task LatestVersionOnlyIsUsedForConversationsRecipientsAndMessages()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var id = MessageId(await store.Create(_sender, "old subject", "old message", [_recipient], [], [], [], true, false));
        var first = Value(await store.Find(_recipient, id));
        var firstMessage = Assert.Single(first.Messages);
        var conversation = new PrivateConversation("new subject", true, false, false);
        await context.PrivateConversations.AddAsync(conversation);
        context.Entry(conversation).StampVersionedKey(id, 2);
        context.Entry(conversation).Property<Guid>(PrivateMessagingProperties.SenderId).CurrentValue = _sender;
        var message = new PrivateMessage("new message", true);
        await context.PrivateMessages.AddAsync(message);
        context.Entry(message).StampVersionedKey(firstMessage.Id, 2);
        context.Entry(message).Property<Guid>(PrivateMessagingProperties.ConversationId).CurrentValue = id;
        context.Entry(message).Property<Guid>(PrivateMessagingProperties.AuthorId).CurrentValue = _sender;
        var recipient = await context.PrivateConversationRecipients.SingleAsync(x =>
            EF.Property<Guid>(x, PrivateMessagingProperties.ConversationId) == id);
        var recipientId = context.Entry(recipient).VersionedId.Key;
        var updatedRecipient = new PrivateConversationRecipient(false, true);
        await context.PrivateConversationRecipients.AddAsync(updatedRecipient);
        context.Entry(updatedRecipient).StampVersionedKey(recipientId, 2);
        context.Entry(updatedRecipient).Property<Guid>(PrivateMessagingProperties.ConversationId).CurrentValue = id;
        context.Entry(updatedRecipient).Property<Guid>(PrivateMessagingProperties.RecipientId).CurrentValue = _recipient;
        await context.SaveChangesAsync();
        var latest = Value(await store.Find(_recipient, id));
        Assert.Equal("new subject", latest.Subject);
        Assert.Equal("new message", Assert.Single(latest.Messages).Content);
        Assert.DoesNotContain(latest.Participants, x => x.Id == _recipient);
        Assert.Single((await store.List(_recipient, "inbox")).Items);
    }

    [Fact]
    public async Task InvitingRolesIsLiveAndExplicitBlockedUsersCannotBeInvited()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var id = MessageId(await store.Create(_sender, "group", "history", [_recipient], [], [], [], true, false));
        Assert.True((await store.SetBlock(_other, _sender, true)).Succeeded);
        Assert.False((await store.Invite(_sender, id, [_other], [], [], [])).Succeeded);
        Assert.False((await store.Create(_sender, "group", "initial", [_other, _hidden], [], [], [], true, false)).Succeeded);
        Assert.True((await store.Invite(_sender, id, [], [_role], [], [], systemModerator: true)).Succeeded);
        await AddRole(context, _hidden, _role);
        Assert.Equal("history", Assert.Single(Value(await store.Find(_hidden, id)).Messages).Content);
        var notice = MessageId(await store.Create(_sender, "system", "notice", [_recipient], [], [], [], true, true, true));
        Assert.False((await store.Invite(_sender, notice, [_hidden], [], [], [])).Succeeded);
        Assert.False((await store.Leave(_recipient, notice)).Succeeded);
        Assert.False((await store.Join(_sender, notice)).Succeeded);
    }

    [Fact]
    public async Task RecipientLookupReturnsAtMostTenUsersAndRolesAndSearchFindsItemsOutsideTheInitialResults()
    {
        await using var context = Context(true);
        for (var index = 0; index < 15; index++)
        {
            context.Users.Add(new HumanUser($"Lookup {index:D2}", [new Email($"lookup{index}@example.test")], None));
            context.Roles.Add(new UserRole($"Lookup {index:D2}"));
        }
        await context.SaveChangesAsync();
        var store = new PrivateMessageStore(context);
        var found = await store.Recipients("Lookup");
        Assert.Equal(10, found.Users.Count);
        Assert.Equal(10, found.Roles.Count);
        Assert.All(found.Users, user => Assert.DoesNotContain("Lookup 14", user.DisplayName));
        var repeated = await store.Recipients("Lookup");
        Assert.Equal(found.Users.Select(user => user.Id), repeated.Users.Select(user => user.Id));
        Assert.Equal(found.Roles.Select(role => role.Id), repeated.Roles.Select(role => role.Id));
        Assert.Contains("Lookup 14", Assert.Single((await store.Recipients("Lookup 14")).Users).DisplayName);
        Assert.Equal("Lookup 14", Assert.Single((await store.Recipients("Lookup 14")).Roles).DisplayName);
        var reports = await store.Recipients("Lookup", reportTargets: true);
        Assert.Equal(10, reports.Users.Count);
        Assert.Empty(reports.Roles);
        var browse = await store.Recipients(null);
        Assert.Equal(10, browse.Users.Count);
        Assert.Equal(10, browse.Roles.Count);
    }

    [Fact]
    public async Task LegacyTwoPersonChatsSupportGroupMembershipAndNewChatsAreAlwaysGroups()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var id = MessageId(await store.Create(_sender, "chat", "history", [_recipient], [], [], [], false, false));
        Assert.True(Value(await store.Find(_sender, id)).IsGroup);
        var legacy = new PrivateConversation("chat", false, false, false);
        await context.PrivateConversations.AddAsync(legacy);
        context.Entry(legacy).StampVersionedKey(id, 2);
        context.Entry(legacy).Property<Guid>(PrivateMessagingProperties.SenderId).CurrentValue = _sender;
        await context.SaveChangesAsync();
        Assert.True(Value(await store.Find(_sender, id)).IsGroup);
        Assert.True((await store.Leave(_recipient, id)).Succeeded);
        Assert.True(Assert.Single((await store.List(_recipient, "left")).Items).IsGroup);
        Assert.True((await store.Join(_recipient, id)).Succeeded);
        Assert.True((await store.Invite(_sender, id, [_other], [], [], [])).Succeeded);
        Assert.Equal("history", Assert.Single(Value(await store.Find(_other, id)).Messages).Content);
    }

    [Fact]
    public async Task RoleRecipientsAndInvitationsRequireModerationPermission()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        Assert.Equal(Some("forbidden"), (await store.Create(_sender, "chat", "body", [_recipient], [_role], [], [], true, false)).Error);
        Assert.Equal(Some("forbidden"), (await store.Create(_sender, "chat", "body", [_recipient], [], [], [_role], true, false)).Error);
        var id = MessageId(await store.Create(_sender, "chat", "body", [_recipient], [], [], [], false, false));
        Assert.Equal(Some("forbidden"), (await store.Invite(_sender, id, [], [_role], [], [])).Error);
        Assert.Equal(Some("forbidden"), (await store.Invite(_sender, id, [], [], [], [_role])).Error);
    }

    [Fact]
    public async Task EmptyDisplayNamesUseStableUserLabels()
    {
        await using var context = Context(true);
        var user = new HumanUser("", [new Email("blank@example.test")], None);
        await context.Users.AddAsync(user);
        await context.SaveChangesAsync();
        var userId = context.Entry(user).Property<Guid>("Id").CurrentValue;
        var store = new PrivateMessageStore(context);
        var id = MessageId(await store.Create(_sender, "label", "message", [userId], [], [], [], false, false));
        var expected = userId.ToUserLabel("");
        Assert.Equal(expected, Value(await store.Find(_sender, id)).Participants.Single(x => x.Id == userId).DisplayName);
        Assert.Equal(expected, (await store.Recipients(null)).Users.Single(x => x.Id == userId).DisplayName);
        Assert.True((await store.SetBlock(_sender, userId, true)).Succeeded);
        Assert.Equal(expected, Assert.Single(await store.Blocks(_sender)).DisplayName);
    }

    [Fact]
    public async Task CanReadNotificationsDeduplicatesMessagesAndHonorsDeletedMailboxes()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        var deleted = MessageId(await store.Create(_sender, "deleted", "message", [_recipient], [], [], [], false, false));
        var visible = MessageId(await store.Create(_sender, "visible", "message", [_recipient], [], [], [], false, false));
        var deletedMessage = Assert.Single(Value(await store.Find(_recipient, deleted)).Messages);
        var visibleMessage = Assert.Single(Value(await store.Find(_recipient, visible)).Messages);
        await store.SetMailbox(_recipient, deleted, "delete");

        var readable = await store.CanReadNotifications(
            _recipient,
            [deletedMessage.Id, visibleMessage.Id, visibleMessage.Id, Guid.NewGuid()],
            systemModerator: false,
            reportModerator: false);

        Assert.Equal(new HashSet<Guid> { visibleMessage.Id }, readable);
        Assert.False(await store.CanReadNotification(_recipient, deletedMessage.Id, false, false));
        Assert.True(await store.CanReadNotification(_recipient, visibleMessage.Id, false, false));
        Assert.Empty(await store.CanReadNotifications(_recipient, [], false, false));
    }

    [Fact]
    public async Task ListPaginatesAndRejectsUnsupportedFoldersAndPageSizes()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);
        for (var index = 0; index < 3; index++)
        {
            await store.Create(_sender, $"subject {index}", "message", [_recipient], [], [], [], false, false);
        }

        var first = await store.List(_recipient, "inbox", page: 1, pageSize: 2);
        var second = await store.List(_recipient, "inbox", page: 2, pageSize: 2);

        Assert.Equal((3, 1, 2, 2), (first.Total, first.PageNumber, first.PageSize, first.PageCount));
        Assert.Equal((3, 2, 2, 2), (second.Total, second.PageNumber, second.PageSize, second.PageCount));
        Assert.Equal(2, first.Items.Count);
        Assert.Single(second.Items);
        Assert.DoesNotContain(first.Items.Select(item => item.Id), id => id == second.Items[0].Id);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.List(_recipient, "archive"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.List(_recipient, "inbox", page: 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => store.List(_recipient, "inbox", pageSize: 101));
    }

    [Fact]
    public async Task CreateRejectsInvalidFieldsAndEmptyOrOverlappingRecipientSets()
    {
        await using var context = Context(true);
        var store = new PrivateMessageStore(context);

        Assert.Equal(Some("invalid"), (await store.Create(_sender, " ", "body", [_recipient], [], [], [], false, false)).Error);
        Assert.Equal(Some("invalid"), (await store.Create(_sender, "subject", " ", [_recipient], [], [], [], false, false)).Error);
        Assert.Equal(Some("invalid"), (await store.Create(_sender, new string('s', 201), "body", [_recipient], [], [], [], false, false)).Error);
        Assert.Equal(Some("invalid"), (await store.Create(_sender, "subject", "body", [_recipient], [], [], [], false, true)).Error);
        Assert.Equal(Some("invalid"), (await store.Create(_sender, "subject", "body", [_recipient], [], [], [], false, true, true, true)).Error);
        Assert.Equal(Some("invalid-recipients"), (await store.Create(_sender, "subject", "body", [], [], [], [], false, false)).Error);
        Assert.Equal(Some("invalid-recipients"), (await store.Create(
            _sender, "subject", "body", [_recipient], [], [_recipient], [], false, false)).Error);
        Assert.Equal(Some("invalid-recipients"), (await store.Create(
            _sender, "subject", "body", [_recipient], [Guid.NewGuid()], [], [], true, false, true)).Error);
        Assert.Equal(Some("invalid-recipients"), (await store.Create(
            _sender, "subject", "body", [_recipient], [_role], [], [_role], true, false, true)).Error);
    }

    private CoreContextSqlite Context(bool audited = false) =>
        audited ? _factory.CreateAuditedContext(AuditActor.ForUser(_sender)) : _factory.CreateContext();

    private static Guid MessageId(PrivateMessageStore.Result result) =>
        result.Id.Match(() => throw new InvalidOperationException("Expected a message identifier."), id => id);

    private static Guid SeedUser(CoreContextSqlite context, string email)
    {
        var user = new HumanUser(email, [new Email(email)], None);
        context.Users.Add(user);
        context.SaveChangesAsync().GetAwaiter().GetResult();
        return context.Entry(user).Property<Guid>("Id").CurrentValue;
    }

    private static async Task AddRole(CoreContextSqlite context, Guid userId, Guid roleId)
    {
        await context.Set<Dictionary<string, object>>("UserRoles").AddAsync(new() { ["UserId"] = userId, ["RoleId"] = roleId });
        await context.SaveChangesAsync();
    }

    public void Dispose() => _factory.Dispose();
}
