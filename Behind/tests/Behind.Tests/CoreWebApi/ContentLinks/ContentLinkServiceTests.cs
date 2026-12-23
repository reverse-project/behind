using Behind.Common.Modules;
using Behind.Common.WebApi.ContentLinks;
using Behind.Core.Database;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Behind.Core.WebApi.ContentLinks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Testcontainers.PostgreSql;

namespace Behind.Tests.CoreWebApi.ContentLinks;

public sealed class ContentLinkServiceTests
{
    [Fact]
    public async Task Replace_ValidatesTargetsAndResolveRechecksAvailability()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();

        var targetId = Guid.NewGuid();
        var target = new ContentLinkTarget("target", "article", targetId);
        var owner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        var services = new ServiceCollection();
        services.AddModule(new ModuleDescriptor("target", "Target")
        {
            ServiceContributions = [new TestContentLinkProvider()]
        });
        await using var root = services.BuildServiceProvider();
        await using var scope = root.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredService<TestContentLinkProvider>();
        provider.AvailableIds.Add(targetId);
        var catalog = CreateCatalog(provider, scope.ServiceProvider);
        var links = new ContentLinkService(context, catalog);

        Assert.True(await links.Replace(owner, [target]));
        var resolved = await links.Resolve(owner.ModuleKey, owner.ResourceKind, [owner.ResourceId]);
        Assert.Equal(target, Assert.Single(resolved[owner.ResourceId]).Target);

        provider.AvailableIds.Clear();
        Assert.False(await links.Replace(owner, [target]));
        var unavailable = await links.Resolve(owner.ModuleKey, owner.ResourceKind, [owner.ResourceId]);
        Assert.Empty(unavailable[owner.ResourceId]);

        provider.AvailableIds.Add(targetId);
        Assert.Equal(target, Assert.Single((await links.Resolve(
            owner.ModuleKey,
            owner.ResourceKind,
            [owner.ResourceId]))[owner.ResourceId]).Target);
    }

    [Fact]
    public async Task DisabledTargetModule_HidesStoredLinksAndSearchResults()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();

        var targetId = Guid.NewGuid();
        var target = new ContentLinkTarget("target", "article", targetId);
        var owner = new ContentLinkOwner("core", "news", Guid.NewGuid());
        var (links, provider, services) = CreateService(context, targetEnabled: false);
        await using var serviceProvider = services;
        provider.AvailableIds.Add(targetId);
        context.ContentLinks.Add(Link(owner, target));
        await context.SaveChangesAsync();

        Assert.Empty(await links.Search(target.ModuleKey, target.ResourceKind, "article"));
        Assert.Empty((await links.Resolve(
            owner.ModuleKey,
            owner.ResourceKind,
            [owner.ResourceId]))[owner.ResourceId]);
        Assert.False(await links.Add(owner, target));
        Assert.Single(await context.ContentLinks.ToListAsync());
    }

    [Fact]
    public async Task NewsCategoryProviderResolvesAndSearchesOnlyActiveCategoriesWithoutVersions()
    {
        var activeId = Guid.NewGuid();
        var hiddenId = Guid.NewGuid();
        var categories = Substitute.For<INewsCategoryQueries>();
        categories.ListActive(Arg.Any<CancellationToken>()).Returns(
            Task.FromResult<IReadOnlyList<INewsCategoryQueries.NewsCategoryListing>>(
            [
                new(new VersionedKey<Guid>(activeId, 2), "Announcements", default)
            ]));
        var downloads = Substitute.For<IDownloadQueries>();
        downloads.ResolvePublic(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<IDownloadQueries.DownloadInfo>>([]));
        var news = Substitute.For<INewsQueries>();
        news.ResolvePublic(
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<DateTimeOffset>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<INewsQueries.NewsListing>>([]));
        var provider = new CoreContentLinkProvider(downloads, news, categories, TimeProvider.System);

        var resolved = await provider.Resolve(
        [
            new ContentLinkTarget("core", CoreContentLinkProvider.NewsCategoryKind, activeId),
            new ContentLinkTarget("core", CoreContentLinkProvider.NewsCategoryKind, activeId, 2),
            new ContentLinkTarget("core", CoreContentLinkProvider.NewsCategoryKind, hiddenId)
        ],
        CancellationToken.None);
        var info = Assert.Single(resolved);
        Assert.Equal("Announcements", info.Title);
        Assert.Equal($"#/news?category={activeId}", info.Url);

        var searched = await provider.Search(
            CoreContentLinkProvider.NewsCategoryKind,
            "announce",
            10,
            CancellationToken.None);
        Assert.Equal(new[] { activeId }, searched.Select(item => item.Target.ResourceId));
        Assert.All(searched, item => Assert.Equal(CoreContentLinkProvider.NewsCategoryKind, item.Target.ResourceKind));
        await categories.Received(2).ListActive(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SqliteAddRemovePreserveHiddenLinksAndEnforceValidationAndLimit()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var (links, provider, serviceProvider) = CreateService(context);
        await using var services = serviceProvider;
        var owner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        var hidden = new ContentLinkTarget("target", "article", Guid.NewGuid());
        var visible = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.UnionWith([hidden.ResourceId, visible.ResourceId]);

        Assert.True(await links.Add(owner, hidden));
        context.ContentLinks.Add(Link(owner, hidden with { Version = 2 }));
        await context.SaveChangesAsync();
        provider.AvailableIds.Remove(hidden.ResourceId);
        Assert.True(await links.Add(owner, visible));
        Assert.True(await links.Add(owner, visible));
        Assert.Equal(3, await context.ContentLinks.CountAsync());
        Assert.Equal(visible, Assert.Single((await links.Resolve(
            owner.ModuleKey,
            owner.ResourceKind,
            [owner.ResourceId]))[owner.ResourceId]).Target);

        Assert.True(await links.Remove(owner, hidden));
        Assert.True(await links.Remove(owner, hidden));
        Assert.False(await links.Add(owner, hidden));
        Assert.Equal(2, await context.ContentLinks.CountAsync());
        Assert.True(await context.ContentLinks.AnyAsync(link =>
            link.TargetResourceId == hidden.ResourceId && link.TargetVersion == 2));
        Assert.True(await links.Remove(owner, visible));
        Assert.True(await links.Add(owner, visible));
        Assert.Equal(2, await context.ContentLinks.CountAsync());

        var fullOwner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        var existing = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.Add(existing.ResourceId);
        context.ContentLinks.AddRange(Enumerable.Range(0, ContentLinkService.MaxLinksPerOwner - 1)
            .Select(index => Link(fullOwner, new ContentLinkTarget("other", "hidden", GuidFrom(index)))));
        context.ContentLinks.Add(Link(fullOwner, existing));
        await context.SaveChangesAsync();
        Assert.True(await links.Add(fullOwner, existing));
        var overLimit = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.Add(overLimit.ResourceId);
        Assert.False(await links.Add(fullOwner, overLimit));
        Assert.Equal(ContentLinkService.MaxLinksPerOwner, await context.ContentLinks.CountAsync(link =>
            link.OwnerResourceId == fullOwner.ResourceId));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresAddRemovePreserveHiddenLinksAndConcurrentAddsRespectLimit()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "content-link-mutations")
            .Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
        await using var context = new CoreContextPostgres(options);
        await context.Database.EnsureCreatedAsync();
        var (links, provider, serviceProvider) = CreateService(context);
        await using var services = serviceProvider;

        var owner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        var hidden = new ContentLinkTarget("target", "article", Guid.NewGuid());
        var visible = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.UnionWith([hidden.ResourceId, visible.ResourceId]);
        Assert.True(await links.Add(owner, hidden));
        context.ContentLinks.Add(Link(owner, hidden with { Version = 2 }));
        await context.SaveChangesAsync();
        provider.AvailableIds.Remove(hidden.ResourceId);
        Assert.True(await links.Add(owner, visible));
        Assert.True(await links.Add(owner, visible));
        Assert.Equal(3, await context.ContentLinks.CountAsync());
        Assert.Equal(visible, Assert.Single((await links.Resolve(
            owner.ModuleKey,
            owner.ResourceKind,
            [owner.ResourceId]))[owner.ResourceId]).Target);
        Assert.True(await links.Remove(owner, hidden));
        Assert.True(await links.Remove(owner, hidden));
        Assert.False(await links.Add(owner, hidden));
        Assert.Equal(2, await context.ContentLinks.CountAsync());
        Assert.True(await context.ContentLinks.AnyAsync(link =>
            link.TargetResourceId == hidden.ResourceId && link.TargetVersion == 2));
        Assert.True(await links.Remove(owner, visible));
        Assert.True(await links.Add(owner, visible));
        Assert.Equal(2, await context.ContentLinks.CountAsync());

        var fullOwner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        var existing = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.Add(existing.ResourceId);
        context.ContentLinks.AddRange(Enumerable.Range(0, ContentLinkService.MaxLinksPerOwner - 1)
            .Select(index => Link(fullOwner, new ContentLinkTarget("other", "hidden", GuidFrom(index)))));
        context.ContentLinks.Add(Link(fullOwner, existing));
        await context.SaveChangesAsync();
        Assert.True(await links.Add(fullOwner, existing));
        var overLimit = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.Add(overLimit.ResourceId);
        Assert.False(await links.Add(fullOwner, overLimit));

        var concurrentOwner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        await using (var seed = new CoreContextPostgres(options))
        {
            seed.ContentLinks.AddRange(Enumerable.Range(0, ContentLinkService.MaxLinksPerOwner - 1)
                .Select(index => Link(
                    concurrentOwner,
                    new ContentLinkTarget("other", "hidden", GuidFrom(index + 100)))));
            await seed.SaveChangesAsync();
        }

        var firstTarget = new ContentLinkTarget("target", "article", Guid.NewGuid());
        var secondTarget = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.UnionWith([firstTarget.ResourceId, secondTarget.ResourceId]);
        await using var firstContext = new CoreContextPostgres(options);
        await using var secondContext = new CoreContextPostgres(options);
        var firstLinks = new ContentLinkService(firstContext, CreateCatalog(provider, serviceProvider));
        var secondLinks = new ContentLinkService(secondContext, CreateCatalog(provider, serviceProvider));
        var outcomes = await Task.WhenAll(
            Capture(() => firstLinks.Add(concurrentOwner, firstTarget)),
            Capture(() => secondLinks.Add(concurrentOwner, secondTarget)));

        Assert.Equal(1, outcomes.Count(outcome => outcome.Result is true));
        Assert.All(outcomes.Where(outcome => outcome.Error is not null), outcome =>
            Assert.True(outcome.Error is DbUpdateException or System.Data.Common.DbException));
        await using var verify = new CoreContextPostgres(options);
        Assert.Equal(ContentLinkService.MaxLinksPerOwner, await verify.ContentLinks.CountAsync(link =>
            link.OwnerResourceId == concurrentOwner.ResourceId));
    }

    private static (ContentLinkService Links, TestContentLinkProvider Provider, ServiceProvider Services) CreateService(
        AbstractCoreContext context,
        bool targetEnabled = true)
    {
        var provider = new TestContentLinkProvider();
        var services = new ServiceCollection().AddSingleton(provider).BuildServiceProvider();
        return (new ContentLinkService(context, CreateCatalog(provider, services, targetEnabled)), provider, services);
    }

    private static ContentLinkProviderCatalog CreateCatalog(
        TestContentLinkProvider provider,
        IServiceProvider services,
        bool targetEnabled = true)
    {
        var configuration = new ConfigurationManager();
        if (!targetEnabled)
        {
            configuration[$"{ModuleAvailability.ConfigurationPath}:target"] = "false";
        }

        return
        new(new ModuleCatalog(
        [
            new ModuleDescriptor("target", "Target")
            {
                ServiceContributions = [provider]
            }
        ]), new ModuleAvailability(configuration), services);
    }

    private static ContentLink Link(ContentLinkOwner owner, ContentLinkTarget target) =>
        new(
            owner.ModuleKey,
            owner.ResourceKind,
            owner.ResourceId,
            target.ModuleKey,
            target.ResourceKind,
            target.ResourceId,
            target.Version ?? 0);

    private static Guid GuidFrom(int value)
    {
        var bytes = new byte[16];
        BitConverter.GetBytes(value).CopyTo(bytes, 0);
        return new Guid(bytes);
    }

    private static async Task<(bool? Result, Exception? Error)> Capture(Func<Task<bool>> operation)
    {
        try
        {
            return (await operation(), null);
        }
        catch (Exception exception)
        {
            return (null, exception);
        }
    }

    private sealed class TestContentLinkProvider : IContentLinkProvider
    {
        public string ModuleKey => "target";

        public IReadOnlyCollection<string> ResourceKinds => ["article"];

        public HashSet<Guid> AvailableIds { get; } = [];

        public Task<IReadOnlyList<ContentLinkTargetInfo>> Resolve(
            IReadOnlyCollection<ContentLinkTarget> targets,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentLinkTargetInfo>>(targets
                .Where(target => AvailableIds.Contains(target.ResourceId))
                .Select(target => new ContentLinkTargetInfo(
                    target,
                    $"Article {target.ResourceId}",
                    $"/articles/{target.ResourceId}"))
                .ToArray());

        public Task<IReadOnlyList<ContentLinkTargetInfo>> Search(
            string resourceKind,
            string query,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentLinkTargetInfo>>(AvailableIds
                .Take(limit)
                .Select(id => new ContentLinkTargetInfo(
                    new ContentLinkTarget(ModuleKey, resourceKind, id),
                    $"Article {id}",
                    $"/articles/{id}"))
                .ToArray());
    }
}
