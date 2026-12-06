using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Behind.Core.WebApi;
using Behind.Tests.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Behind.Tests.Operator;

public sealed class OperatorSiteVisibilityTests
{
    [Fact]
    public async Task SqliteFiltersByExecutionIdentityAndUnlocalizedScope()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateContext();
        await using var versions = factory.CreateVersioningContext();
        await Verify(context, versions);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresFiltersByExecutionIdentityAndUnlocalizedScope()
    {
        using var settings = new ConfigurationManager();
        settings.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        await using var postgres = new PostgreSqlBuilder(settings["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image is required.")).Build();
        await postgres.StartAsync();
        await using var context = new CoreContextPostgres(new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options);
        await context.Database.MigrateAsync();
        await using var versions = new VersioningContextPostgres(new DbContextOptionsBuilder<VersioningContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options);
        await Verify(context, versions);
    }

    private static async Task Verify(AbstractCoreContext context, AbstractVersioningContext versions)
    {
        var adult = new HumanUser { Birthday = new DateOnly(1990, 1, 1) };
        var child = new HumanUser { Birthday = new DateOnly(2020, 1, 1) };
        context.Users.AddRange(adult, child);
        var adultId = context.Entry(adult).Property<Guid>("Id").CurrentValue;
        var childId = context.Entry(child).Property<Guid>("Id").CurrentValue;
        var publicId = AddSite(context, "Public");
        var restrictedId = AddSite(context, "Restricted");
        var localizedId = AddSite(context, "Localized");
        var restriction = new ContentRestriction(nameof(Site), restrictedId, 18);
        context.ContentRestrictions.Add(restriction);
        context.Entry(restriction).StampVersionedKey(Guid.NewGuid(), 1);
        var locale = new ContentLocale(nameof(Site), localizedId, "hu-HU");
        context.ContentLocales.Add(locale);
        context.Entry(locale).StampVersionedKey(Guid.NewGuid(), 1);
        await context.SaveChangesAsync();

        using var configuration = new ConfigurationManager();
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Backend:ContentRestrictions:Enabled"] = "true"
        });
        var reader = new ModuleSiteVersions(context, new SiteQueries(context, versions),
            new UserSettingQueries(context), configuration,
            new FixedTimeProvider(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero)));
        var originalHidden = new[] { Guid.NewGuid() };
        context.HiddenContentIds = originalHidden;
        context.IncludeAllContentLocales = true;

        Assert.NotEqual(None, await reader.FindUnlocalized(adultId, new(publicId, 1), default));
        Assert.NotEqual(None, await reader.FindUnlocalized(adultId, new(restrictedId, 1), default));
        Assert.Equal(None, await reader.FindUnlocalized(childId, new(restrictedId, 1), default));
        Assert.Equal(None, await reader.FindUnlocalized(Guid.NewGuid(), new(restrictedId, 1), default));
        Assert.Equal(None, await reader.FindUnlocalized(adultId, new(localizedId, 1), default));
        Assert.Equal(None, await reader.FindUnlocalized(adultId, new(publicId, 2), default));
        Assert.Same(originalHidden, context.HiddenContentIds);
        Assert.True(context.IncludeAllContentLocales);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reader.FindUnlocalized(adultId, new(publicId, 1), cancellation.Token));
    }

    private static Guid AddSite(AbstractCoreContext context, string title)
    {
        var id = Guid.NewGuid();
        var site = new Site(title, title.ToLowerInvariant(), "content", DateTimeOffset.UtcNow);
        context.Sites.Add(site);
        context.Entry(site).Property<Guid>(SiteConfiguration.SiteIdProperty).CurrentValue = id;
        context.Entry(site).Property<long>(SiteConfiguration.VersionProperty).CurrentValue = 1;
        return id;
    }
}
