using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Tests.Helpers;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubReleaseWidgetPersistenceTests
{
    [Fact]
    public async Task SqliteLatestCatalogReleasesUsePublicVisibilityAndCreationAudit()
    {
        var time = new AdjustableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous),
                time))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);

        await ExerciseLatestCatalogReleases(context, time);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresLatestCatalogReleasesUsePublicVisibilityAndCreationAudit()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "fansub-release-widget")
            .Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }

        var moduleOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(
                postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using (var module = new FanSubContextPostgres(moduleOptions))
        {
            await module.Database.MigrateAsync();
        }

        var time = new AdjustableTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous),
                time))
            .Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);

        await ExerciseLatestCatalogReleases(context, time);
    }

    private static async Task ExerciseLatestCatalogReleases(
        IFanSubContext module,
        AdjustableTimeProvider time)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var property = new IntellectualProperty("Catalog property", string.Empty);
        var work = new Work("Catalog work", string.Empty, WorkKind.Manga);
        var unit = new WorkUnit("Chapter", 1);
        db.Set<IntellectualProperty>().Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        db.Set<Work>().Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        db.Set<WorkUnit>().Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        await db.SaveChangesAsync();

        var olderTime = new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero);
        var currentTime = new DateTimeOffset(2026, 1, 3, 0, 0, 0, TimeSpan.Zero);
        var draftTime = new DateTimeOffset(2026, 1, 4, 0, 0, 0, TimeSpan.Zero);
        var hiddenTime = new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);
        var deletedTime = new DateTimeOffset(2026, 1, 6, 0, 0, 0, TimeSpan.Zero);
        var olderId = Guid.NewGuid();
        var currentId = Guid.NewGuid();
        var draftId = Guid.NewGuid();
        var hiddenId = Guid.NewGuid();
        var deletedId = Guid.NewGuid();
        var publishedWithNewerDraftId = Guid.NewGuid();
        await AddRelease(module, time, unitId, olderId, "hu-HU", ReleaseStatus.Published, olderTime);
        await AddRelease(module, time, unitId, currentId, "en-US", ReleaseStatus.Published, currentTime);
        await AddRelease(module, time, unitId, draftId, "hu-HU", ReleaseStatus.Draft, draftTime);
        await AddRelease(module, time, unitId, hiddenId, "ja-JP", ReleaseStatus.Published, hiddenTime);
        await AddRelease(module, time, unitId, deletedId, "fr-FR", ReleaseStatus.Published, deletedTime);
        await AddRelease(module, time, unitId, publishedWithNewerDraftId, "it-IT", ReleaseStatus.Published, deletedTime);
        await AddRelease(module, time, unitId, publishedWithNewerDraftId, "it-IT", ReleaseStatus.Draft, deletedTime.AddDays(1), 2);
        await db.MarkSoftDeletedAsync(module.Releases.OfKey(deletedId));
        await db.SaveChangesAsync();

        var queries = new FanSubCatalogQueries(module);
        var ordering = new ModuleCreationOrder((AbstractCoreContext)db);
        var orderedReleases = await queries.ListLatestPublicReleases(ordering, 10);
        Assert.Equal(
            [publishedWithNewerDraftId, hiddenId, currentId, olderId],
            orderedReleases.Select(release => release.Id));
        Assert.Equal(Some(deletedTime), orderedReleases[0].CreatedAt);
        Assert.Equal(Some(hiddenTime), orderedReleases[1].CreatedAt);
        Assert.Equal(publishedWithNewerDraftId, Assert.Single(await queries.ListLatestPublicReleases(ordering, 1)).Id);

        var restrictions = Assert.IsAssignableFrom<IContentRestrictionContext>(db);
        restrictions.HiddenContentIds = [hiddenId];
        Assert.Equal(
            [publishedWithNewerDraftId, currentId, olderId],
            (await queries.ListLatestPublicReleases(ordering, 10)).Select(release => release.Id));

        var locales = Assert.IsAssignableFrom<IContentLocaleContext>(db);
        locales.IncludeAllContentLocales = false;
        locales.HiddenLocaleContentKeys = [$"{nameof(Release)}:{currentId:D}"];
        Assert.Equal(
            [publishedWithNewerDraftId, olderId],
            (await queries.ListLatestPublicReleases(ordering, 10)).Select(release => release.Id));

        restrictions.HiddenContentIds = [workId];
        locales.HiddenLocaleContentKeys = [];
        Assert.Empty(await queries.ListLatestPublicReleases(ordering, 10));
    }

    private static async Task AddRelease(
        IFanSubContext module,
        AdjustableTimeProvider time,
        Guid unitId,
        Guid releaseId,
        string locale,
        ReleaseStatus status,
        DateTimeOffset createdAt,
        long version = 1)
    {
        time.Set(createdAt);
        var release = new Release(locale, status, string.Empty);
        module.Releases.Add(release);
        module.Context.Entry(release).StampVersionedKey(releaseId, version);
        module.Context.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        await module.Context.SaveChangesAsync();
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;

        public void Set(DateTimeOffset value)
        {
            current = value;
        }

        public override DateTimeOffset GetUtcNow() => current;
    }
}
