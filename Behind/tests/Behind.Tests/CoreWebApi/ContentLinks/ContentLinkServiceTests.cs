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

namespace Behind.Tests.CoreWebApi.ContentLinks;

public sealed class ContentLinkServiceTests
{
    [Fact]
    public async Task ProviderCatalogRejectsInvalidModuleAndResourceRegistrations()
    {
        var provider = new TestContentLinkProvider();
        await using var services = new ServiceCollection().AddSingleton(provider).BuildServiceProvider();
        provider.ModuleKey = "other";
        Assert.Contains("module key", Assert.Throws<InvalidOperationException>(
            () => CreateCatalog(provider, services)).Message);
        provider.ModuleKey = "target";
        foreach (var kinds in new[] { new[] { "" }, new[] { new string('x', 129) }, new[] { "article", "article" } })
        {
            provider.ResourceKinds = kinds;
            Assert.Contains("invalid or duplicate", Assert.Throws<InvalidOperationException>(
                () => CreateCatalog(provider, services)).Message);
        }
        provider.ResourceKinds = ["article"];
        var catalog = CreateCatalog(provider, services);
        Assert.True(catalog.TryGet("target", "article", out var found));
        Assert.Same(provider, found);
        Assert.False(catalog.TryGet("target", "unknown", out _));
    }

    [Fact]
    public async Task SearchRejectsMalformedProviderResultsAndUnsafeUrls()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        var (links, provider, services) = CreateService(context);
        await using var root = services;
        var target = new ContentLinkTarget("target", "article", Guid.NewGuid());
        var good = new ContentLinkTargetInfo(target, "Article", "/articles/1");
        provider.SearchResults =
        [
            good,
            good,
            new(target with { Version = 0 }, "Article", "/articles/1"),
            new(target with { ModuleKey = "other" }, "Article", "/articles/1"),
            new(target with { ResourceKind = "other" }, "Article", "/articles/1"),
            new(target with { ResourceId = Guid.Empty }, "Article", "/articles/1"),
            new(target, "", "/articles/1"),
            new(target, new string('x', 201), "/articles/1"),
            new(target, "Article", ""),
            new(target, "Article", new string('x', 2049)),
            new(target, "Article", "/article\n1"),
            new(target, "Article", "/article\\1"),
            new(target, "Article", "//example.org"),
            new(target, "Article", "https://example.org"),
            new(target with { ResourceId = Guid.NewGuid() }, "Other", "#/articles/2")
        ];

        var results = await links.Search("target", "article", " article ", 50);

        Assert.Equal(2, results.Count);
        Assert.Equal(good, results[0]);
        Assert.Equal("#/articles/2", results[1].Url);
    }

    [Fact]
    public async Task InvalidLinkKeysAndVersionsAreRejected()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        var (links, _, services) = CreateService(context);
        await using var root = services;
        var owner = new ContentLinkOwner("core", "news", Guid.NewGuid());
        var target = new ContentLinkTarget("target", "article", Guid.NewGuid());
        ContentLinkOwner[] badOwners =
        [
            owner with { ModuleKey = "" },
            owner with { ModuleKey = new string('x', 129) },
            owner with { ResourceKind = "" },
            owner with { ResourceKind = new string('x', 129) },
            owner with { ResourceId = Guid.Empty }
        ];
        foreach (var bad in badOwners)
        {
            Assert.False(await links.Add(bad, target));
            Assert.False(await links.Remove(bad, target));
        }
        ContentLinkTarget[] badTargets =
        [
            target with { ModuleKey = "" },
            target with { ModuleKey = new string('x', 129) },
            target with { ResourceKind = "" },
            target with { ResourceKind = new string('x', 129) },
            target with { ResourceId = Guid.Empty },
            target with { Version = 0 },
            target with { Version = -1 }
        ];
        foreach (var bad in badTargets)
        {
            Assert.False(await links.Add(owner, bad));
            Assert.False(await links.Remove(owner, bad));
        }
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task InvalidSearchAndMutationInputs_AreRejected(bool validOwner, bool validTarget, bool validQuery)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var (links, provider, services) = CreateService(context);
        await using var root = services;
        var owner = validOwner
            ? new ContentLinkOwner("core", "news", Guid.NewGuid())
            : new ContentLinkOwner("", "", Guid.Empty);
        var target = validTarget
            ? new ContentLinkTarget("target", "article", Guid.NewGuid())
            : new ContentLinkTarget("", "", Guid.Empty);
        provider.AvailableIds.Add(target.ResourceId);
        if (!validOwner || !validTarget)
        {
            Assert.False(await links.Add(owner, target));
        }
        else
        {
            Assert.True(await links.Add(owner, target));
        }
        if (!validOwner || !validTarget)
        {
            Assert.False(await links.Remove(owner, target));
            Assert.False(await links.Replace(owner, [target]));
        }
        else
        {
            Assert.True(await links.Remove(owner, target));
            Assert.True(await links.Replace(owner, [target]));
        }
        Assert.Empty(await links.Search("missing", "missing", validQuery ? "query" : " "));
        Assert.Empty(await links.Resolve(owner.ModuleKey, owner.ResourceKind, []));
        provider.AvailableIds.Add(target.ResourceId);
        Assert.False(await links.Replace(owner, [target, target]));
    }

    [Fact]
    public async Task EmptyAndOverLimitContentLinkOperations_AreRejectedWithoutWrites()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        var (links, provider, services) = CreateService(context);
        await using var root = services;

        Assert.Empty(await links.Resolve("core", "news", []));
        Assert.Empty(await links.Search("missing", "missing", "query"));
        Assert.Empty(await links.Search("target", "article", " "));
        Assert.Empty(await links.Search("target", "article", new string('x', ContentLinkService.MaxSearchLength + 1)));

        var owner = new ContentLinkOwner("core", "news", Guid.NewGuid());
        var targets = Enumerable.Range(0, ContentLinkService.MaxLinksPerOwner + 1)
            .Select(_ => new ContentLinkTarget("target", "article", Guid.NewGuid()))
            .ToArray();
        foreach (var target in targets)
        {
            provider.AvailableIds.Add(target.ResourceId);
        }
        Assert.False(await links.Replace(owner, targets));
        Assert.Equal(0, await context.ContentLinks.CountAsync());
    }

    [Fact]
    public async Task Resolve_BatchesOwnersAndTargetsBeyondRequestLimits()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();

        await VerifyBatchingAndReplacement(context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresResolveAndReplace_BatchAndPreserveInaccessibleTargets()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = PostgresTestContainer.Builder(image)
            .WithLabel("behind.test", "content-link-batching")
            .Build();
        await postgres.StartAsync();
        await using var context = new CoreContextPostgres(
            new DbContextOptionsBuilder<CoreContextPostgres>()
                .UseNpgsql(postgres.GetConnectionString())
                .Options);
        await context.Database.EnsureCreatedAsync();

        await VerifyBatchingAndReplacement(context);
    }

    [Fact]
    public async Task Replace_PreservesExistingTargetsFromDisabledProviders()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();

        var owner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        var hidden = new ContentLinkTarget("target", "article", Guid.NewGuid());
        var (links, _, serviceProvider) = CreateService(context, targetEnabled: false);
        await using var services = serviceProvider;
        context.ContentLinks.Add(Link(owner, hidden));
        await context.SaveChangesAsync();

        Assert.True(await links.Replace(owner, []));
        Assert.Single(await context.ContentLinks
            .Where(link => link.OwnerResourceId == owner.ResourceId)
            .ToListAsync());
    }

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
        await using var postgres = PostgresTestContainer.Builder(image)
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

    private static async Task VerifyBatchingAndReplacement(AbstractCoreContext context)
    {
        var owner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        var (links, provider, serviceProvider) = CreateService(context);
        await using var services = serviceProvider;
        var ownerIds = Enumerable.Range(0, ContentLinkService.MaxOwnerIdsPerRequest + 1)
            .Select(_ => Guid.NewGuid())
            .ToArray();

        foreach (var ownerId in ownerIds)
        {
            var target = new ContentLinkTarget("target", "article", Guid.NewGuid());
            provider.AvailableIds.Add(target.ResourceId);
            context.ContentLinks.Add(Link(owner with { ResourceId = ownerId }, target));
        }
        await context.SaveChangesAsync();

        var emptyOwner = Guid.NewGuid();
        var resolved = await links.Resolve(
            owner.ModuleKey,
            owner.ResourceKind,
            ownerIds.Concat([emptyOwner, ownerIds[0], Guid.Empty]).ToArray());

        Assert.Equal(ownerIds.Length + 1, resolved.Count);
        Assert.All(ownerIds, ownerId => Assert.Single(resolved[ownerId]));
        Assert.Empty(resolved[emptyOwner]);

        var hidden = new ContentLinkTarget("target", "article", Guid.NewGuid());
        var visible = new ContentLinkTarget("target", "article", Guid.NewGuid());
        var added = new ContentLinkTarget("target", "article", Guid.NewGuid());
        provider.AvailableIds.UnionWith([visible.ResourceId, added.ResourceId]);
        context.ContentLinks.AddRange(Link(owner, hidden), Link(owner, visible));
        await context.SaveChangesAsync();

        Assert.True(await links.Replace(owner, [added]));
        var stored = await context.ContentLinks.AsNoTracking()
            .Where(link => link.OwnerResourceId == owner.ResourceId)
            .Select(link => link.TargetResourceId)
            .ToListAsync();
        Assert.Equal(2, stored.Count);
        Assert.Contains(hidden.ResourceId, stored);
        Assert.Contains(added.ResourceId, stored);
        Assert.True(await links.Replace(owner, [added]));
        var afterRepeat = await context.ContentLinks.AsNoTracking()
            .Where(link => link.OwnerResourceId == owner.ResourceId)
            .Select(link => link.TargetResourceId)
            .ToListAsync();
        Assert.Equal(stored.Order(), afterRepeat.Order());

        var newsOwner = new ContentLinkOwner("core", "news", Guid.NewGuid());
        context.ContentLinks.Add(Link(newsOwner, hidden));
        await context.SaveChangesAsync();
        Assert.False(await links.Replace(newsOwner, [added]));
        Assert.False(await links.Add(newsOwner, added));
        Assert.Equal(hidden.ResourceId, await context.ContentLinks.AsNoTracking()
            .Where(link => link.OwnerResourceId == newsOwner.ResourceId)
            .Select(link => link.TargetResourceId)
            .SingleAsync());
        Assert.True(await links.Replace(newsOwner, []));
        Assert.Equal(hidden.ResourceId, await context.ContentLinks.AsNoTracking()
            .Where(link => link.OwnerResourceId == newsOwner.ResourceId)
            .Select(link => link.TargetResourceId)
            .SingleAsync());
        provider.AvailableIds.Add(hidden.ResourceId);
        Assert.True(await links.Replace(newsOwner, [added]));
        Assert.Equal(added.ResourceId, await context.ContentLinks.AsNoTracking()
            .Where(link => link.OwnerResourceId == newsOwner.ResourceId)
            .Select(link => link.TargetResourceId)
            .SingleAsync());

        var fullOwner = new ContentLinkOwner("core", "news-category", Guid.NewGuid());
        context.ContentLinks.AddRange(Enumerable.Range(0, ContentLinkService.MaxLinksPerOwner)
            .Select(_ => Link(fullOwner, new ContentLinkTarget("target", "article", Guid.NewGuid()))));
        await context.SaveChangesAsync();
        Assert.False(await links.Replace(fullOwner, [added]));
        Assert.Equal(ContentLinkService.MaxLinksPerOwner, await context.ContentLinks.CountAsync(link =>
            link.OwnerResourceId == fullOwner.ResourceId));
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
        public string ModuleKey { get; set; } = "target";

        public IReadOnlyCollection<string> ResourceKinds { get; set; } = ["article"];

        public HashSet<Guid> AvailableIds { get; } = [];

        public IReadOnlyList<ContentLinkTargetInfo>? SearchResults { get; set; }

        public Task<IReadOnlyList<ContentLinkTargetInfo>> Resolve(
            IReadOnlyCollection<ContentLinkTarget> targets,
            CancellationToken cancellationToken)
        {
            Assert.True(targets.Count <= ContentLinkService.MaxLinksPerOwner);
            return Task.FromResult<IReadOnlyList<ContentLinkTargetInfo>>(targets
                .Where(target => AvailableIds.Contains(target.ResourceId))
                .Select(target => new ContentLinkTargetInfo(
                    target,
                    $"Article {target.ResourceId}",
                    $"/articles/{target.ResourceId}"))
                .ToArray());
        }

        public Task<IReadOnlyList<ContentLinkTargetInfo>> Search(
            string resourceKind,
            string query,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ContentLinkTargetInfo>>(SearchResults ?? AvailableIds
                .Take(limit)
                .Select(id => new ContentLinkTargetInfo(
                    new ContentLinkTarget(ModuleKey, resourceKind, id),
                    $"Article {id}",
                    $"/articles/{id}"))
                .ToArray());
    }
}
