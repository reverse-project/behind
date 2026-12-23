using Behind.Core.Database.Postgres;
using Behind.Core.Database.Queries;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Behind.Tests.CoreDatabase;

public sealed class ContentLinkMigrationTests
{
    [Fact]
    public async Task Sqlite_MigratesContentLinksAndNewsThanksAndMatchesTheModel()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);

        await context.Database.MigrateAsync();

        var ownerId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        context.ContentLinks.Add(new ContentLink(
            "core", "news-category", ownerId, "fansub", "ip", targetId));
        await context.SaveChangesAsync();

        var link = await context.ContentLinks.SingleAsync();
        Assert.Equal(ownerId, link.OwnerResourceId);
        Assert.Equal(targetId, link.TargetResourceId);
        Assert.Equal(0, link.TargetVersion);

        var newsId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var thanks = new NewsThankQueries(context);
        await thanks.Add(newsId, releaseId, 3, userId);
        await thanks.Add(newsId, releaseId, 3, userId);
        await thanks.Add(newsId, releaseId, 3, Guid.NewGuid());

        Assert.Equal(2, await thanks.Count(newsId, releaseId, 3));
        Assert.True(await thanks.HasThanked(newsId, releaseId, 3, userId));
        Assert.Equal(2, (await thanks.ListUsers(newsId, releaseId, 3, 1, 50)).Count);
        Assert.Single(await thanks.ListUsers(newsId, releaseId, 3, 2, 1));
        Assert.Empty(await context.EntityLifecycleStates.ToListAsync());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Postgres_MigrationCreatesTheLinkTableAndMatchesTheModel()
    {
        using var context = new CoreContextPostgresFactory().CreateDbContext([]);
        var sql = context.GetService<IMigrator>().GenerateScript(
            "20261205054553_AddNotificationsAndPush",
            "20261224120001_AddEntityLifecycleStates");

        Assert.Contains("CREATE TABLE \"ContentLinks\"", sql);
        Assert.Contains("IX_ContentLinks_Target", sql);
        Assert.Contains("CREATE TABLE \"NewsThanks\"", sql);
        Assert.Contains("IX_NewsThanks_Release", sql);
        Assert.Contains("CREATE TABLE \"EntityLifecycleStates\"", sql);
        Assert.False(context.Database.HasPendingModelChanges());
    }
}
