using Behind.Common.Database;
using Behind.Common;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Tests.Helpers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Behind.Tests.CoreDatabase;

public sealed class PrivateMessagingMigrationTests
{
    [Fact]
    public async Task UpgradePreservesAnnouncementsAndSupportsVersionedPrivateState()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options;
        await using var context = new CoreContextSqlite(options);
        await context.GetService<IMigrator>().MigrateAsync("20261112115426_AddMessages");
        var sender = Guid.NewGuid();
        var recipient = Guid.NewGuid();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "Users" ("Id", "DisplayName") VALUES ({sender}, {"Sender"}), ({recipient}, {"Recipient"})""");
        var announcementId = Guid.NewGuid();
        context.Add(new Message("Notice", "Maintenance", "<p>Existing content</p>", MessageLevel.Info, null, null))
            .StampVersionedKey(announcementId, 1);
        await context.SaveChangesAsync();
        await context.Database.MigrateAsync();
        Assert.Equal("Maintenance", await context.Messages.OfKey(announcementId).Select(message => message.Title).SingleAsync());
        var confirmed = new Email("notifications@example.test", DateTimeOffset.UtcNow);
        context.Add(confirmed).Property<Guid>("UserId").CurrentValue = recipient;
        await context.SaveChangesAsync();

        var store = new PrivateMessageStore(context);
        var result = await store.Create(sender, "Private", "Content", [recipient], [], [], [], false, false);
        Assert.True(result.Succeeded);
        var notification = Assert.Single(await new PrivateMessageEmailStore(context).Pending(default));
        Assert.Equal(recipient, notification.UserId);
        Assert.Equal("notifications@example.test", notification.Email);
        var conversation = (await store.Find(recipient, result.Id.Match(
            () => throw new InvalidOperationException("Expected the created conversation identifier."),
            id => id)))
            .Match(() => throw new InvalidOperationException("Expected the conversation."), value => value);
        var messageId = Assert.Single(conversation.Messages).Id;
        var readId = Guid.NewGuid();
        foreach (var version in new long[] { 1, 2 })
        {
            var read = new PrivateMessageRead();
            var entry = context.Add(read);
            entry.StampVersionedKey(readId, version);
            entry.Property<Guid>(PrivateMessagingProperties.MessageId).CurrentValue = messageId;
            entry.Property<Guid>(PrivateMessagingProperties.UserId).CurrentValue = recipient;
        }
        await context.SaveChangesAsync();
        Assert.Equal(2, await context.PrivateMessageReads.OfKey(readId).CountAsync());
        Assert.Contains(context.Database.GetAppliedMigrations(), name => name.EndsWith("_AddPrivateMessagingAndReports", StringComparison.Ordinal));
        Assert.Contains(context.Database.GetAppliedMigrations(), name => name.EndsWith("_AddPrivateMessageEmails", StringComparison.Ordinal));
    }
}
