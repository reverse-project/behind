using Behind.Core.Database.Queries;

namespace Behind.Tests.CoreDatabase.Queries;

public sealed class WidgetNewsQueriesTests : IDisposable
{
    private readonly NewsTestBed _bed = new();

    [Fact]
    public async Task Latest_UsesAuditCreationOrderAndRetainsPublicVisibilityFilters()
    {
        var now = NewsTestBed.Now.AddDays(10);
        await _bed.CreateNewsAsync("Old featured", highlighted: true, at: NewsTestBed.Now);
        await _bed.CreateNewsAsync("New", at: NewsTestBed.Now.AddDays(1));
        await _bed.CreateNewsAsync("Draft", at: NewsTestBed.Now.AddDays(2), publish: false);
        await _bed.CreateNewsAsync("Future", at: NewsTestBed.Now.AddDays(3), startAt: now.AddDays(1));
        await _bed.CreateNewsAsync("Expired", at: NewsTestBed.Now.AddDays(4),
            startAt: NewsTestBed.Now, endAt: now.AddDays(-1));
        var deleted = await _bed.CreateNewsAsync("Deleted", at: NewsTestBed.Now.AddDays(5));
        await _bed.WithNewsCommandsAsync(commands => commands.Delete(deleted));
        await using var context = _bed.Read();

        var latest = await new NewsQueries(context).Latest(50, now);

        Assert.Equal(["New", "Old featured"], latest.Select(item => item.Title));
        Assert.Equal("New", Assert.Single(await new NewsQueries(context).Latest(1, now)).Title);
    }

    [Fact]
    public async Task PublicSearchAndResolutionOnlyReturnVisibleMatchingNews()
    {
        var now = NewsTestBed.Now.AddDays(10);
        var first = await _bed.CreateNewsAsync("Guide one", startAt: NewsTestBed.Now);
        var second = await _bed.CreateNewsAsync("Guide two", startAt: NewsTestBed.Now.AddDays(1));
        var draft = await _bed.CreateNewsAsync("Guide draft", publish: false);
        var future = await _bed.CreateNewsAsync("Guide future", startAt: now.AddDays(1));
        var deleted = await _bed.CreateNewsAsync("Guide deleted", startAt: NewsTestBed.Now);
        await _bed.WithNewsCommandsAsync(commands => commands.Delete(deleted));
        await using var context = _bed.Read();
        var queries = new NewsQueries(context);

        Assert.Empty(await queries.ResolvePublic([], now));
        var resolved = await queries.ResolvePublic([first, second, draft, future, deleted, Guid.NewGuid()], now);
        Assert.Equal(new[] { first, second }.Order(), resolved.Select(item => item.Id.Key).Order());
        Assert.Empty(await queries.SearchPublic("  ", 10, now));
        Assert.Empty(await queries.SearchPublic("guide", 0, now));
        Assert.Equal(["Guide two"], (await queries.SearchPublic(" GUIDE ", 1, now)).Select(item => item.Title));
        Assert.Equal(2, (await queries.SearchPublic("guide", 10, now)).Count);
    }

    public void Dispose() => _bed.Dispose();
}
