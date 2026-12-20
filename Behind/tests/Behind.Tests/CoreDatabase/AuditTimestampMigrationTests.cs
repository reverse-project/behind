using Behind.Core.Database;
using Behind.Core.Database.Queries;
using Behind.Core.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Behind.Tests.CoreDatabase;

public sealed class AuditTimestampMigrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepairsSeededTimestampsOnFreshAndExistingDatabases(bool upgrade)
    {
        var existingId = Guid.NewGuid();
        var existingTimestamp = new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero).AddTicks(1234567);
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);

        if (upgrade)
        {
            await context.GetService<IMigrator>().MigrateAsync("20261205054550_AddNotificationsAndPush");
            await context.Database.ExecuteSqlRawAsync("""
                UPDATE "AuditLogEntries" SET "Timestamp" = '1969-12-31 23:59:59.123+00:00'
                WHERE "EntityName" = 'ContentAgeOption'
                """);
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO "AuditLogEntries" ("Id", "EntityName", "EntityKey", "Action", "Timestamp")
                VALUES ({existingId}, {"Existing"}, {"existing"}, {"Created"}, {existingTimestamp.UtcTicks})
                """);
        }

        await context.Database.MigrateAsync();
        var entries = await context.AuditLogEntries
            .Where(entry => entry.EntityName == nameof(ContentAgeOption))
            .ToListAsync();

        Assert.Equal(3, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.IsType<AuditLogEntry.Created>(entry.Action);
            Assert.Equal(TimeSpan.Zero, entry.Timestamp.Offset);
            if (upgrade)
            {
                Assert.Equal(new DateTimeOffset(1969, 12, 31, 23, 59, 59, 123, TimeSpan.Zero), entry.Timestamp);
            }
        });
        Assert.Equal(0, await context.Database.SqlQueryRaw<int>(
            """SELECT COUNT(*) AS "Value" FROM "AuditLogEntries" WHERE typeof("Timestamp") = 'text'""")
            .SingleAsync());

        if (upgrade)
        {
            Assert.Equal(existingTimestamp, await context.AuditLogEntries
                .Where(entry => entry.EntityName == "Existing")
                .Select(entry => entry.Timestamp)
                .SingleAsync());
            var request = IAuditLogEntryQueries.RequestAuditLog.Create(
                new DateOnly(1969, 12, 31), new DateOnly(1969, 12, 31),
                new EmptyFilter<AuditLogEntry>(), new Flipper(1, 20), "audit.Timestamp DESC");
            var result = await new AuditLogEntryQueries(context, []).GetAuditLog(request);
            Assert.Equal(3, result.Match(() => 0, page => page.Total));
        }

        await context.Database.MigrateAsync();
        Assert.Equal(3, await context.AuditLogEntries.CountAsync(entry => entry.EntityName == nameof(ContentAgeOption)));
    }

    [Fact]
    public async Task RejectsUnsupportedTextWithoutChangingExistingRows()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.GetService<IMigrator>().MigrateAsync("20261205054550_AddNotificationsAndPush");
        await context.Database.ExecuteSqlRawAsync("""
            UPDATE "AuditLogEntries" SET "Timestamp" = 'unsupported' WHERE "EntityKey" LIKE '%18:1'
            """);

        var exception = await Assert.ThrowsAsync<SqliteException>(() => context.Database.MigrateAsync());
        Assert.Contains("UnsupportedAuditTimestampFormat", exception.Message);
        Assert.Equal(3, await context.Database.SqlQueryRaw<int>(
            """SELECT COUNT(*) AS "Value" FROM "AuditLogEntries" WHERE typeof("Timestamp") = 'text'""")
            .SingleAsync());
        Assert.Contains("20261220140000_RepairAuditTimestampTicks", await context.Database.GetPendingMigrationsAsync());
    }
}
