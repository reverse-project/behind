using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Contact.Database.Postgres;
using Behind.Contact.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Postgres;
using Behind.Core.Domain;
using Behind.FanSub.Common;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Forum.Database.Postgres;
using Behind.Forum.WebApi;
using Behind.Quotes.Database.Postgres;
using Behind.Quotes.WebApi;
using Behind.Sport.Database.Postgres;
using Behind.Sport.WebApi;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Npgsql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubWorkGroupPersistenceTests
{
    private static readonly DateTimeOffset AuditAt =
        new DateTimeOffset(2026, 12, 21, 1, 2, 3, TimeSpan.Zero).AddTicks(1234567);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqliteMigrationsPreserveExistingUnitsAndReleases(bool upgrade)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<FanSubContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using var context = new FanSubContextSqlite(options);
        await ExerciseMigration(context, upgrade, "20261221214156_AddWorkTeamAssignments");
        await ExerciseGroupTotalUpgrade(context, "20261222073054_AddWorkStatusAndProgress");
        await ExerciseGroupCoverUpgrade(context, "20261222084326_AddWorkGroupUnitTotals");
        await ExerciseFillerUpgrade(context, "20261222134636_AddWorkGroupCovers");
        await ExerciseWorkUnitCoverUpgrade(context, "20261222190832_AddReleaseDeliveryItems");
    }

    [Fact]
    public async Task SqliteGroupsPreserveUnitVersionsAndOwnerVisibility()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt))).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        await ExerciseGroups(context);
        await ExerciseWorkMetadata(context);
        await ExerciseFiller(context);
    }

    [Fact]
    public async Task SqliteGroupLifecycleUsesObservedSnapshotsAndRequiresAnActiveOwner()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt))).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Lifecycle property", "");
        context.Add(property);
        context.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Lifecycle work", "", WorkKind.Manga);
        context.Add(work);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        await context.SaveChangesAsync();

        var commands = new WorkGroupCommands(context, Substitute.For<IModuleFiles>());
        var queries = new FanSubCatalogQueries(context);
        var page = new ListRequest(new Flipper(1, 10), None, None);
        var created = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(new WorkGroupDraft("Lifecycle volume", 1, workId))).Id;
        var active = Assert.Single((await queries.ListWorkGroups(
            workId, page, state: DeletionState.Active, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.False(active.IsDeleted);
        Assert.Equal(0, active.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(created.Key, active.Version, active.LifecycleToken));

        var deleted = Assert.Single((await queries.ListWorkGroups(
            workId, page, state: DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.True(deleted.IsDeleted);
        Assert.Equal(1, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.RestoreObserved(created.Key, deleted.Version, deleted.LifecycleToken));

        var restored = Assert.Single((await queries.ListWorkGroups(
            workId, page, state: DeletionState.Active, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restored.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(created.Key, restored.Version, restored.LifecycleToken));
        deleted = Assert.Single((await queries.ListWorkGroups(
            workId, page, state: DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.HardDeleteObserved(created.Key, deleted.Version, deleted.LifecycleToken));
        Assert.Empty((await queries.ListWorkGroups(
            workId, page, state: DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));

        var hidden = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(new WorkGroupDraft("Hidden owner volume", 2, workId))).Id;
        var hiddenActive = Assert.Single((await queries.ListWorkGroups(
            workId, page, state: DeletionState.Active, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(hidden.Key, hiddenActive.Version, hiddenActive.LifecycleToken));
        await context.MarkSoftDeletedAsync(context.Works.OfKey(workId));
        await context.SaveChangesAsync();
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await commands.RestoreObserved(hidden.Key, hiddenActive.Version, hiddenActive.LifecycleToken + 1));
    }

    [Fact]
    public async Task SqliteObservedDeleteRacingVersionedEditRejectsStaleDelete()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-lifecycle-race-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        Guid groupId;
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        await using (var seed = new WebContextSqlite(options, WebToolsModules.Catalog))
        {
            TestDbContextFactory.InitializeSchema(seed);
            var property = new IntellectualProperty("Race property", "");
            seed.Add(property);
            seed.Entry(property).StampVersionedKey(propertyId, 1);
            var work = new Work("Race work", "", WorkKind.Manga);
            seed.Add(work);
            seed.Entry(work).StampVersionedKey(workId, 1);
            seed.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
            await seed.SaveChangesAsync();
            var created = Assert.IsType<VersionedSaveResult.Saved>(
                await new WorkGroupCommands(seed, Substitute.For<IModuleFiles>())
                    .Create(new WorkGroupDraft("Original", 1, workId))).Id;
            groupId = created.Key;
        }

        await using var editing = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var editTransaction =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new WorkGroupCommands(editing, Substitute.For<IModuleFiles>())
                .Update(groupId, 1, new WorkGroupDraft("Edited during delete", 2, workId)));

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => new WorkGroupCommands(deleting, Substitute.For<IModuleFiles>())
                .DeleteObserved(groupId, 1, 0));
        var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
        Assert.NotNull(sqliteException);
        Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
        await editTransaction.CommitAsync();

        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        var queries = new FanSubCatalogQueries(verify);
        var visible = (await queries.FindWorkGroup(groupId)).ToNullable();
        Assert.NotNull(visible);
        Assert.Equal(2, visible.Version);
        Assert.Equal("Edited during delete", visible.Name);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await new WorkGroupCommands(verify, Substitute.For<IModuleFiles>())
                .DeleteObserved(groupId, 1, 0));
    }

    [Fact]
    public async Task SqliteConcurrentGroupCreationAndAssignmentCannotRaceOwnerChanges()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-group-race-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var seed = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(seed);
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Race property", "");
        seed.Add(property);
        seed.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Race work", "", WorkKind.Manga);
        seed.Add(work);
        seed.Entry(work).StampVersionedKey(workId, 1);
        seed.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Race unit", 1);
        seed.Add(unit);
        seed.Entry(unit).StampVersionedKey(unitId, 1);
        seed.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        await seed.SaveChangesAsync();

        Guid groupId;
        {
            await using var creating = new WebContextSqlite(options, WebToolsModules.Catalog);
            await using var changing = new WebContextSqlite(options, WebToolsModules.Catalog);
            await using var transaction = await creating.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            groupId = Assert.IsType<VersionedSaveResult.Saved>(await new WorkGroupCommands(creating, Substitute.For<IModuleFiles>())
                .Create(new WorkGroupDraft("Volume", 1, workId))).Id.Key;
            var exception = await Assert.ThrowsAsync<SqliteException>(() => new WorkCommands(changing, Substitute.For<IModuleFiles>())
                .Update(workId, 1, new WorkDraft("Race work", "", WorkKind.AnimeSeries, propertyId)));
            Assert.Contains(exception.SqliteErrorCode, new[] { 5, 6 });
            await transaction.CommitAsync();
        }
        {
            await using var assigning = new WebContextSqlite(options, WebToolsModules.Catalog);
            await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
            await using var transaction = await assigning.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.IsType<VersionedSaveResult.Saved>(await new WorkUnitCommands(assigning, Substitute.For<IModuleFiles>()).SetGroup(unitId, 1, Some(groupId)));
            var exception = await Assert.ThrowsAnyAsync<Exception>(() => new WorkGroupCommands(deleting, Substitute.For<IModuleFiles>()).Delete(groupId));
            var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
            Assert.NotNull(sqliteException);
            Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
            await transaction.CommitAsync();
        }
        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        var groups = new WorkGroupCommands(verify, Substitute.For<IModuleFiles>());
        Assert.True(await groups.Delete(groupId));
        Assert.Equal(HardDeleteResult.Rejected, await groups.HardDelete(groupId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task PostgresMigrationsAndGroups(bool upgrade)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "fansub-work-groups").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        await using (var contact = new ContactContextPostgres(new DbContextOptionsBuilder<ContactContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(ContactModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await contact.Database.MigrateAsync();
        }
        await using (var forum = new ForumContextPostgres(new DbContextOptionsBuilder<ForumContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(ForumModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await forum.Database.MigrateAsync();
        }
        await using (var quotes = new QuotesContextPostgres(new DbContextOptionsBuilder<QuotesContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(QuotesModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await quotes.Database.MigrateAsync();
        }
        await using (var sport = new SportContextPostgres(new DbContextOptionsBuilder<SportContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(), provider =>
                provider.MigrationsHistoryTable(SportModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await sport.Database.MigrateAsync();
        }
        var migrationOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable)).Options;
        await using (var migration = new FanSubContextPostgres(migrationOptions))
        {
            await ExerciseMigration(migration, upgrade, "20261221214158_AddWorkTeamAssignments");
            await ExerciseGroupTotalUpgrade(migration, "20261222073059_AddWorkStatusAndProgress");
            await ExerciseGroupCoverUpgrade(migration, "20261222084332_AddWorkGroupUnitTotals");
            await ExerciseFillerUpgrade(migration, "20261222134641_AddWorkGroupCovers");
            await ExerciseWorkUnitCoverUpgrade(migration, "20261222190835_AddReleaseDeliveryItems");
        }
        var options = new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt))).Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        await ExerciseGroups(context);
        await ExerciseWorkMetadata(context);
        await ExerciseFiller(context);
        await ExercisePostgresRaces(options);
    }

    private static async Task ExerciseMigration(DbContext context, bool upgrade, string previousMigration)
    {
        if (upgrade)
        {
            await context.GetService<IMigrator>().MigrateAsync(previousMigration);
        }
        else
        {
            await context.Database.MigrateAsync();
        }
        var unitId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var propertyId = Guid.NewGuid();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorks" ("Key", "Version", "Name", "Description", "Kind", "IntellectualPropertyId") VALUES ({workId}, {1L}, {"Legacy work"}, {""}, {"Manga"}, {propertyId})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorks" ("Key", "Version", "Name", "Description", "Kind", "IntellectualPropertyId") VALUES ({workId}, {2L}, {"Updated legacy work"}, {""}, {"Manga"}, {propertyId})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkUnits" ("Key", "Version", "Name", "Position", "WorkId") VALUES ({unitId}, {1L}, {"Legacy unit"}, {1}, {workId})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubReleases" ("Key", "Version", "Locale", "Status", "Description", "WorkUnitId") VALUES ({releaseId}, {1L}, {"en-US"}, {"Published"}, {""}, {unitId})""");
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        var unit = await context.Set<WorkUnit>().AsNoTracking()
            .Select(row => new { Id = EF.Property<Guid>(row, "Key"), GroupId = EF.Property<Guid?>(row, "WorkGroupId") })
            .SingleAsync();
        Assert.Equal(unitId, unit.Id);
        Assert.Null(unit.GroupId);
        Assert.True(await context.Set<Release>().AnyAsync(row =>
            EF.Property<Guid>(row, "Key") == releaseId && EF.Property<Guid>(row, "WorkUnitId") == unitId));
        var works = await context.Set<Work>().IgnoreQueryFilters().AsNoTracking()
            .Where(work => EF.Property<Guid>(work, "Key") == workId).ToArrayAsync();
        Assert.Equal(2, works.Length);
        Assert.All(works, work =>
        {
            Assert.Equal(WorkStatus.Active, work.Status);
            Assert.Empty(work.TranslationProgress);
        });
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    private static async Task ExerciseGroupTotalUpgrade(DbContext context, string previousMigration)
    {
        await context.GetService<IMigrator>().MigrateAsync(previousMigration);
        var id = Guid.NewGuid();
        var workId = Guid.NewGuid();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkGroups" ("Key", "Version", "Name", "Position", "WorkId") VALUES ({id}, {1L}, {"Volume"}, {1}, {workId})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkGroups" ("Key", "Version", "Name", "Position", "WorkId") VALUES ({id}, {2L}, {"Updated volume"}, {1}, {workId})""");
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        var groups = await context.Set<WorkGroup>().IgnoreQueryFilters().AsNoTracking()
            .Where(group => EF.Property<Guid>(group, "Key") == id)
            .OrderBy(group => EF.Property<long>(group, "Version"))
            .Select(group => new { group.Name, Total = EF.Property<int?>(group, "TotalUnits") })
            .ToArrayAsync();
        Assert.Equal(["Volume", "Updated volume"], groups.Select(group => group.Name));
        Assert.All(groups, group => Assert.Null(group.Total));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
    }

    private static async Task ExerciseFillerUpgrade(DbContext context, string previousMigration)
    {
        await context.GetService<IMigrator>().MigrateAsync(previousMigration);
        var id = Guid.NewGuid();
        var workId = Guid.NewGuid();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkUnits" ("Key", "Version", "Name", "Position", "WorkId") VALUES ({id}, {1L}, {"Legacy episode"}, {1}, {workId})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkUnits" ("Key", "Version", "Name", "Position", "WorkId") VALUES ({id}, {2L}, {"Edited episode"}, {1}, {workId})""");
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        var versions = await context.Set<WorkUnit>().IgnoreQueryFilters().AsNoTracking()
            .Where(unit => EF.Property<Guid>(unit, "Key") == id)
            .OrderBy(unit => EF.Property<long>(unit, "Version"))
            .Select(unit => new { unit.Name, unit.IsFiller }).ToArrayAsync();
        Assert.Equal(["Legacy episode", "Edited episode"], versions.Select(unit => unit.Name));
        Assert.All(versions, unit => Assert.False(unit.IsFiller));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    private static async Task ExerciseWorkUnitCoverUpgrade(DbContext context, string previousMigration)
    {
        await context.GetService<IMigrator>().MigrateAsync(previousMigration);
        var id = Guid.NewGuid();
        var workId = Guid.NewGuid();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkUnits" ("Key", "Version", "Name", "Position", "WorkId", "IsFiller") VALUES ({id}, {1L}, {"Legacy chapter"}, {1}, {workId}, {false})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkUnits" ("Key", "Version", "Name", "Position", "WorkId", "IsFiller") VALUES ({id}, {2L}, {"Edited chapter"}, {1}, {workId}, {false})""");
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        var versions = await context.Set<WorkUnit>().IgnoreQueryFilters().AsNoTracking()
            .Where(unit => EF.Property<Guid>(unit, "Key") == id)
            .OrderBy(unit => EF.Property<long>(unit, "Version"))
            .Select(unit => new
            {
                unit.Name,
                CoverImageId = EF.Property<Guid?>(unit, "CoverImageId")
            }).ToArrayAsync();
        Assert.Equal(["Legacy chapter", "Edited chapter"], versions.Select(unit => unit.Name));
        Assert.All(versions, unit => Assert.Null(unit.CoverImageId));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    private static async Task ExerciseFiller(IFanSubContext module)
    {
        var db = module.Context;
        var core = Assert.IsAssignableFrom<AbstractCoreContext>(db);
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Filler property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var seriesId = Guid.NewGuid();
        var series = new Work("Filler series", "", WorkKind.AnimeSeries);
        db.Add(series);
        db.Entry(series).StampVersionedKey(seriesId, 1);
        db.Entry(series).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var mangaId = Guid.NewGuid();
        var manga = new Work("Filler manga", "", WorkKind.Manga);
        db.Add(manga);
        db.Entry(manga).StampVersionedKey(mangaId, 1);
        db.Entry(manga).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var ungroupedSeriesId = Guid.NewGuid();
        var ungroupedSeries = new Work("Ungrouped series", "", WorkKind.AnimeSeries);
        db.Add(ungroupedSeries);
        db.Entry(ungroupedSeries).StampVersionedKey(ungroupedSeriesId, 1);
        db.Entry(ungroupedSeries).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var filmId = Guid.NewGuid();
        var film = new Work("Film", "", WorkKind.AnimeFilm);
        db.Add(film);
        db.Entry(film).StampVersionedKey(filmId, 1);
        db.Entry(film).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        await db.SaveChangesAsync();

        var units = new WorkUnitCommands(module, Substitute.For<IModuleFiles>());
        var groups = new WorkGroupCommands(module, Substitute.For<IModuleFiles>());
        var works = new WorkCommands(module, Substitute.For<IModuleFiles>());
        var queries = new FanSubCatalogQueries(module);
        Assert.IsType<VersionedSaveResult.Rejected>(
            await units.Create(new("Invalid chapter", 1, mangaId, IsFiller: Some(true))));
        var first = Assert.IsType<VersionedSaveResult.Saved>(
            await units.Create(new("Episode one", 1, seriesId, IsFiller: Some(true)))).Id.Key;
        var second = Assert.IsType<VersionedSaveResult.Saved>(
            await units.Create(new("Episode two", 2, seriesId))).Id.Key;
        var third = Assert.IsType<VersionedSaveResult.Saved>(
            await units.Create(new("Episode three", 3, seriesId, IsFiller: Some(true)))).Id.Key;
        var filmUnit = Assert.IsType<VersionedSaveResult.Saved>(
            await units.Create(new("Film", 1, filmId))).Id.Key;
        var season = Assert.IsType<VersionedSaveResult.Saved>(await groups.Create(new("Season", 1, seriesId))).Id.Key;
        Assert.IsType<VersionedSaveResult.Saved>(await units.SetGroup(first, 1, Some(season)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.Update(first, 2, new("Episode one", 1, seriesId)));
        Assert.True((await queries.FindWorkUnit(first)).ToNullable()!.IsFiller);
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await units.Update(first, 2, new("Stale", 1, seriesId, IsFiller: Some(false))));
        Assert.IsType<VersionedSaveResult.Saved>(
            await units.Update(first, 3, new("Episode one", 1, seriesId, IsFiller: Some(false))));
        Assert.False((await queries.FindWorkUnit(first)).ToNullable()!.IsFiller);
        Assert.IsType<VersionedSaveResult.Saved>(
            await units.Update(first, 4, new("Episode one", 1, seriesId, IsFiller: Some(true))));
        Assert.Equal(season, (await queries.FindWorkUnit(first)).ToNullable()!.GroupId);
        Assert.IsType<VersionedSaveResult.Rejected>(
            await units.Update(third, 1, new("Move", 3, mangaId)));

        var page = new ListRequest(new Flipper(1, 1), None, None);
        var filler = await queries.ListWorkUnits(seriesId, page, isFiller: Some(true));
        Assert.Equal(2, filler.Total);
        Assert.Equal(first, Assert.Single(filler.Results.GetOrElse([])).Id);
        var next = await queries.ListWorkUnits(seriesId,
            new ListRequest(new Flipper(2, 1), None, None), isFiller: Some(true));
        Assert.Equal(third, Assert.Single(next.Results.GetOrElse([])).Id);
        Assert.Equal(second, Assert.Single((await queries.ListWorkUnits(seriesId, page,
            isFiller: Some(false))).Results.GetOrElse([])).Id);
        Assert.Equal(first, Assert.Single((await queries.ListWorkUnits(seriesId,
            new ListRequest(new Flipper(1, 1), Some(" ONE "), None),
            groupId: Some(season), isFiller: Some(true))).Results.GetOrElse([])).Id);
        Assert.Equal(third, Assert.Single((await queries.ListWorkUnits(seriesId, page,
            ungrouped: true, isFiller: Some(true))).Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListWorkUnits(mangaId, page, isFiller: Some(false))).Total);
        Assert.Equal(0, (await queries.ListWorkUnits(filmId, page, groupId: Some(season))).Total);
        Assert.Equal(filmUnit, Assert.Single((await queries.ListWorkUnits(filmId,
            new ListRequest(new Flipper(1, 1), Some("  "), None), ungrouped: true,
            includeLifecycleTokens: true)).Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListWorkUnits(Guid.NewGuid(), page,
            includeLifecycleTokens: true)).Total);
        var fillerSeason = Assert.IsType<VersionedSaveResult.Saved>(await groups.Create(new("Filler season", 2, seriesId))).Id.Key;
        var emptySeason = Assert.IsType<VersionedSaveResult.Saved>(await groups.Create(new("Empty season", 3, seriesId))).Id.Key;
        Assert.IsType<VersionedSaveResult.Saved>(await units.SetGroup(second, 1, Some(season)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.SetGroup(third, 1, Some(fillerSeason)));
        var allSeasons = await queries.ListWorkGroups(seriesId, new ListRequest(new Flipper(1, 10), None, None));
        var mixed = Assert.Single(allSeasons.Results.GetOrElse([]), group => group.Id == season);
        Assert.True(mixed.HasFiller);
        Assert.True(mixed.HasNonFiller);
        var onlyFiller = Assert.Single(allSeasons.Results.GetOrElse([]), group => group.Id == fillerSeason);
        Assert.True(onlyFiller.HasFiller);
        Assert.False(onlyFiller.HasNonFiller);
        var empty = Assert.Single(allSeasons.Results.GetOrElse([]), group => group.Id == emptySeason);
        Assert.False(empty.HasFiller);
        Assert.False(empty.HasNonFiller);
        var fillerSeasons = await queries.ListWorkGroups(seriesId, page, isFiller: Some(true));
        Assert.Equal(2, fillerSeasons.Total);
        Assert.Equal(season, Assert.Single(fillerSeasons.Results.GetOrElse([])).Id);
        Assert.Equal(fillerSeason, Assert.Single((await queries.ListWorkGroups(seriesId,
            new ListRequest(new Flipper(2, 1), None, None), isFiller: Some(true))).Results.GetOrElse([])).Id);
        Assert.Equal(season, Assert.Single((await queries.ListWorkGroups(seriesId, page,
            isFiller: Some(false))).Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListWorkGroups(seriesId,
            new ListRequest(new Flipper(1, 10), Some("empty"), None), isFiller: Some(true))).Total);
        Assert.Equal(0, (await queries.ListWorkGroups(mangaId, page, isFiller: Some(false))).Total);
        var publicUnits = Assert.Single((await queries.FindPublicIntellectualPropertyCatalog(propertyId))
            .ToNullable()!.Works, work => work.Id == seriesId).Units;
        Assert.True(Assert.Single(publicUnits, unit => unit.Id == first).IsFiller);
        Assert.False(Assert.Single(publicUnits, unit => unit.Id == second).IsFiller);
        core.HiddenContentIds = [third];
        Assert.Equal(1, (await queries.ListWorkUnits(seriesId, page, isFiller: Some(true))).Total);
        Assert.Equal(1, (await queries.ListWorkGroups(seriesId, page, isFiller: Some(true))).Total);
        core.HiddenContentIds = [first];
        var hiddenFiller = Assert.Single((await queries.ListWorkGroups(seriesId,
            new ListRequest(new Flipper(1, 10), None, None))).Results.GetOrElse([]), group => group.Id == season);
        Assert.False(hiddenFiller.HasFiller);
        Assert.True(hiddenFiller.HasNonFiller);
        core.HiddenContentIds = [third];
        Assert.DoesNotContain(Assert.Single((await queries.FindPublicIntellectualPropertyCatalog(propertyId))
            .ToNullable()!.Works, work => work.Id == seriesId).Units, unit => unit.Id == third);
        core.HiddenContentIds = [];

        var hidden = Assert.IsType<VersionedSaveResult.Saved>(
            await units.Create(new("Hidden episode", 1, ungroupedSeriesId, IsFiller: Some(true)))).Id.Key;
        var changedKind = new WorkDraft("Ungrouped series", "", WorkKind.AnimeFilm, propertyId);
        Assert.IsType<VersionedSaveResult.Rejected>(await works.Update(ungroupedSeriesId, 1, changedKind));
        core.HiddenContentIds = [hidden];
        Assert.IsType<VersionedSaveResult.Rejected>(await works.Update(ungroupedSeriesId, 1, changedKind));
        core.HiddenContentIds = [];
        Assert.True(await units.Delete(hidden));
        Assert.IsType<VersionedSaveResult.Rejected>(await works.Update(ungroupedSeriesId, 1, changedKind));
        Assert.True(await units.Restore(hidden));
        Assert.IsType<VersionedSaveResult.Saved>(
            await units.Update(hidden, 1, new("Hidden episode", 1, ungroupedSeriesId, IsFiller: Some(false))));
        Assert.IsType<VersionedSaveResult.Saved>(await works.Update(ungroupedSeriesId, 1, changedKind));
    }

    private static async Task ExerciseGroupCoverUpgrade(DbContext context, string previousMigration)
    {
        await context.GetService<IMigrator>().MigrateAsync(previousMigration);
        var id = Guid.NewGuid();
        var workId = Guid.NewGuid();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkGroups" ("Key", "Version", "Name", "Position", "WorkId", "TotalUnits") VALUES ({id}, {1L}, {"Volume"}, {1}, {workId}, {12})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkGroups" ("Key", "Version", "Name", "Position", "WorkId", "TotalUnits") VALUES ({id}, {2L}, {"Updated"}, {1}, {workId}, {13})""");
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        var groups = await context.Set<WorkGroup>().IgnoreQueryFilters().AsNoTracking()
            .Where(group => EF.Property<Guid>(group, "Key") == id)
            .OrderBy(group => EF.Property<long>(group, "Version"))
            .Select(group => new
            {
                group.Name,
                Total = EF.Property<int?>(group, "TotalUnits"),
                Cover = EF.Property<Guid?>(group, "CoverImageId")
            }).ToArrayAsync();
        Assert.Equal(["Volume", "Updated"], groups.Select(group => group.Name));
        Assert.Equal([12, 13], groups.Select(group => group.Total));
        Assert.All(groups, group => Assert.Null(group.Cover));
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
    }

    private static async Task ExerciseWorkMetadata(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Metadata property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        await db.SaveChangesAsync();

        var commands = new WorkCommands(module, Substitute.For<IModuleFiles>());
        var progress = new WorkTranslationProgress("ja", Some(2), Some(300), Some(2), Some(20));
        var unknown = new WorkTranslationProgress("es", Some(1), None, None, Some(10));
        var draft = new WorkDraft("Metadata work", "", WorkKind.Manga, propertyId,
            Status: WorkStatus.Planned, TranslationProgress: [progress, unknown]);
        var created = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(draft));
        var queries = new FanSubCatalogQueries(module);
        var found = (await queries.FindWork(created.Id.Key)).ToNullable()!;
        Assert.Equal(WorkStatus.Planned, found.Status);
        Assert.Equal(new[] { progress, unknown }, found.TranslationProgress);
        var publicCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        var publicWork = Assert.Single(publicCatalog.Works);
        Assert.Equal(WorkStatus.Planned, publicWork.Status);
        Assert.Empty(publicWork.TranslationProgress);

        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Update(created.Id.Key, 1,
            draft with { TranslationProgress = [progress with { CompletedUnits = Some(301) }] }));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Update(created.Id.Key, 1,
            draft with { TranslationProgress = [progress, progress with { Locale = "JA" }] }));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Update(created.Id.Key, 1,
            draft with { TranslationProgress = [progress with { CompletedGroups = Some(-1) }] }));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Update(created.Id.Key, 1,
            draft with { Status = WorkStatus.Closed }));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.Update(created.Id.Key, 1, draft));
        var historical = await db.Set<Work>().IgnoreQueryFilters().AsNoTracking()
            .Where(work => EF.Property<Guid>(work, "Key") == created.Id.Key)
            .OrderBy(work => EF.Property<long>(work, "Version")).ToArrayAsync();
        Assert.Equal([WorkStatus.Planned, WorkStatus.Closed], historical.Select(work => work.Status));
        Assert.All(historical, work => Assert.Equal(new[] { progress, unknown }, work.TranslationProgress));

        var novel = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
            new WorkDraft("Light novel", "", WorkKind.LightNovel, propertyId))).Id;
        var groupFiles = Substitute.For<IModuleFiles>();
        var groupCommands = new WorkGroupCommands(module, groupFiles);
        var volume = Assert.IsType<VersionedSaveResult.Saved>(await groupCommands
            .Create(new WorkGroupDraft("Volume 1", 1, novel.Key, 12))).Id;
        var coverId = Guid.NewGuid();
        var coverDraft = new WorkGroupDraft("Volume 1", 1, novel.Key, 12, Some(coverId));
        Assert.IsType<VersionedSaveResult.Rejected>(await groupCommands.Update(volume.Key, 1, coverDraft));
        groupFiles.GetScoped(FanSubFileTypes.WorkGroupCovers, volume.Key, coverId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(coverId, 1, "cover.png", "image/png", 1)));
        Assert.IsType<VersionedSaveResult.Saved>(await groupCommands.Update(volume.Key, 1, coverDraft));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await groupCommands.Update(volume.Key, 1, coverDraft));
        var unitFiles = Substitute.For<IModuleFiles>();
        var unitCommands = new WorkUnitCommands(module, unitFiles);
        var chapter = Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.Create(
            new WorkUnitDraft("Chapter 1", 1, novel.Key))).Id;
        var unitCoverId = Guid.NewGuid();
        unitFiles.GetScoped(FanSubFileTypes.WorkUnitCovers, chapter.Key, unitCoverId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(unitCoverId, 1, "chapter.png", "image/png", 1)));
        Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.Update(chapter.Key, 1,
            new WorkUnitDraft("Chapter 1", 1, novel.Key, CoverImageId: Some(Some(unitCoverId)))));
        Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.SetGroup(chapter.Key, 2, Some(volume.Key)));
        Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.Update(chapter.Key, 3,
            new WorkUnitDraft("Chapter 1", 1, novel.Key)));
        var publishedIds = new List<Guid>();
        foreach (var (locale, status) in new[]
                 {
                     ("ja", ReleaseStatus.Published),
                     ("JA", ReleaseStatus.Published),
                     ("en", ReleaseStatus.Draft)
                 })
        {
            var release = new Release(locale, status, "");
            db.Add(release);
            var releaseId = Guid.NewGuid();
            db.Entry(release).StampVersionedKey(releaseId, 1);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = chapter.Key;
            if (status == ReleaseStatus.Published)
            {
                publishedIds.Add(releaseId);
            }
        }
        await db.SaveChangesAsync();
        Assert.Equal(volume.Key, (await queries.FindWorkUnit(chapter.Key)).ToNullable()!.GroupId);
        Assert.Equal(unitCoverId, (await queries.FindWorkUnit(chapter.Key)).ToNullable()!.CoverImageId);
        var novelGroups = await queries.ListWorkGroups(novel.Key, new ListRequest(new Flipper(1, 10), None, None));
        Assert.Equal(volume.Key, Assert.Single(novelGroups.Results.GetOrElse([])).Id);
        Assert.Equal(coverId, Assert.Single(novelGroups.Results.GetOrElse([])).CoverImageId);
        var novelCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        var publicNovel = Assert.Single(novelCatalog.Works, item => item.Kind == WorkKind.LightNovel);
        Assert.Equal(volume.Key, Assert.Single(publicNovel.Groups).Id);
        Assert.Equal(12, Assert.Single(publicNovel.Groups).TotalUnits);
        Assert.Equal(coverId, Assert.Single(publicNovel.Groups).CoverImageId);
        Assert.Equal(volume.Key, Assert.Single(publicNovel.Units).GroupId);
        Assert.Equal(unitCoverId, Assert.Single(publicNovel.Units).CoverImageId);
        var derived = Assert.Single(publicNovel.TranslationProgress);
        Assert.Equal("ja", derived.Locale, ignoreCase: true);
        Assert.Equal(Some(1), derived.CompletedUnits);
        Assert.Equal(Some(12), derived.TotalUnits);
        Assert.True(derived.CompletedGroups.IsNone());
        Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.Update(chapter.Key, 4,
            new WorkUnitDraft("Chapter 1", 1, novel.Key, CoverImageId: Some<Option<Guid>>(None))));
        Assert.Null((await queries.FindWorkUnit(chapter.Key)).ToNullable()!.CoverImageId);
        var disposableUnit = Guid.NewGuid();
        var disposableCoverId = Guid.NewGuid();
        unitFiles.GetScoped(FanSubFileTypes.WorkUnitCovers, disposableUnit, disposableCoverId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(disposableCoverId, 1, "cover.png", "image/png", 1)));
        Assert.True(await unitCommands.Ensure(disposableUnit,
            new WorkUnitDraft("Disposable chapter", 20, novel.Key, CoverImageId: Some(Some(disposableCoverId)))));
        Assert.True(await unitCommands.Delete(disposableUnit));
        unitFiles.DeleteScoped(FanSubFileTypes.WorkUnitCovers, disposableUnit, Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        Assert.Equal(HardDeleteResult.Deleted, await unitCommands.HardDelete(disposableUnit));
        await unitFiles.Received(1).DeleteScoped(FanSubFileTypes.WorkUnitCovers, disposableUnit,
            Arg.Any<CancellationToken>());
        var secondVolume = Assert.IsType<VersionedSaveResult.Saved>(await new WorkGroupCommands(module, Substitute.For<IModuleFiles>())
            .Create(new WorkGroupDraft("Volume 2", 2, novel.Key))).Id;
        novelCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        Assert.True(Assert.Single(Assert.Single(novelCatalog.Works, item => item.Kind == WorkKind.LightNovel)
            .TranslationProgress).TotalUnits.IsNone());
        Assert.IsType<VersionedSaveResult.Saved>(await new WorkGroupCommands(module, Substitute.For<IModuleFiles>())
            .Update(secondVolume.Key, 1, new WorkGroupDraft("Volume 2", 2, novel.Key, 8)));
        novelCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        Assert.Equal(Some(20), Assert.Single(Assert.Single(novelCatalog.Works, item => item.Kind == WorkKind.LightNovel)
            .TranslationProgress).TotalUnits);
        Assert.IsType<VersionedSaveResult.Saved>(await groupCommands.Update(secondVolume.Key, 2,
            new WorkGroupDraft("Volume 2", 2, novel.Key, int.MaxValue)));
        novelCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        Assert.True(Assert.Single(Assert.Single(novelCatalog.Works, item => item.Kind == WorkKind.LightNovel)
            .TranslationProgress).TotalUnits.IsNone());
        Assert.IsType<VersionedSaveResult.Saved>(await groupCommands.Update(secondVolume.Key, 3,
            new WorkGroupDraft("Volume 2", 2, novel.Key, 8)));
        var ungrouped = Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.Create(
            new WorkUnitDraft("Ungrouped chapter", 2, novel.Key))).Id;
        novelCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        Assert.True(Assert.Single(Assert.Single(novelCatalog.Works, item => item.Kind == WorkKind.LightNovel)
            .TranslationProgress).TotalUnits.IsNone());
        Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.SetGroup(ungrouped.Key, 1, Some(secondVolume.Key)));
        var releaseCommands = new ReleaseCommands(module, Substitute.For<IModuleFiles>(), Substitute.For<IModuleNotifications>());
        Assert.True(await releaseCommands.Delete(publishedIds[0]));
        novelCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        Assert.Equal(Some(1), Assert.Single(Assert.Single(novelCatalog.Works, item => item.Kind == WorkKind.LightNovel)
            .TranslationProgress).CompletedUnits);
        Assert.True(await releaseCommands.Delete(publishedIds[1]));
        novelCatalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        Assert.Empty(Assert.Single(novelCatalog.Works, item => item.Kind == WorkKind.LightNovel).TranslationProgress);
        var visualNovel = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
            new WorkDraft("Visual novel", "", WorkKind.VisualNovel, propertyId))).Id;
        var visualVolume = Assert.IsType<VersionedSaveResult.Saved>(await new WorkGroupCommands(module, Substitute.For<IModuleFiles>())
            .Create(new WorkGroupDraft("Volume", 1, visualNovel.Key, 5))).Id;
        var visualChapter = Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.Create(
            new WorkUnitDraft("Chapter", 1, visualNovel.Key))).Id;
        Assert.IsType<VersionedSaveResult.Saved>(await unitCommands.SetGroup(visualChapter.Key, 1, Some(visualVolume.Key)));
        Assert.Equal(visualVolume.Key, (await queries.FindWorkUnit(visualChapter.Key)).ToNullable()!.GroupId);

        var disposable = Assert.IsType<VersionedSaveResult.Saved>(await groupCommands.Create(
            new WorkGroupDraft("Disposable", 9, novel.Key))).Id;
        Assert.True(await groupCommands.Delete(disposable.Key));
        groupFiles.DeleteScoped(FanSubFileTypes.WorkGroupCovers, disposable.Key, Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new InvalidOperationException("cleanup failed")), Task.CompletedTask);
        await using (var transaction = await DatabaseTransactions.BeginSerializable(module))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => groupCommands.HardDelete(disposable.Key));
            db.ChangeTracker.Clear();
            Assert.True(await module.WorkGroups.IgnoreQueryFilters().OfKey(disposable.Key).AnyAsync());
            Assert.Equal(HardDeleteResult.Deleted, await groupCommands.HardDelete(disposable.Key));
        }
        db.ChangeTracker.Clear();
        Assert.True(await module.WorkGroups.IgnoreQueryFilters().OfKey(disposable.Key).AnyAsync());
        await groupFiles.Received(2).DeleteScoped(FanSubFileTypes.WorkGroupCovers, disposable.Key,
            Arg.Any<CancellationToken>());
    }

    private static async Task ExerciseGroups(IFanSubContext module)
    {
        var db = module.Context;
        var core = Assert.IsAssignableFrom<AbstractCoreContext>(db);
        var descriptor = FanSubModule.Descriptor.Database.ToNullable()!;
        Assert.Contains(typeof(WorkGroup), descriptor.SoftDeletedEntities);
        Assert.Contains(typeof(WorkGroup), descriptor.ContentRestrictedEntities);
        Assert.Contains("WorkId", descriptor.ContentRestrictionParentProperties);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, descriptor.ContentLocaleEditPolicies[nameof(WorkGroup)]);
        var rawGroup = core.FindRawTable("FanSubWorkGroups").ToNullable()!;
        Assert.False(core.IsReadOnly(rawGroup));
        Assert.Equal(["CoverImageId", "Key", "Name", "Position", "TotalUnits", "Version", "WorkId"],
            rawGroup.Columns.Select(column => column.Name).Order().ToArray());
        Assert.Equal(["Key", "Version"], rawGroup.KeyColumns.Select(column => column.Name).Order().ToArray());
        Assert.All(rawGroup.Columns, column => Assert.False(column.IsSensitive));
        var groupColumn = Assert.Single(core.FindRawTable("FanSubWorkUnits").ToNullable()!.Columns,
            column => column.Name == "WorkGroupId");
        Assert.Equal(RawValueKind.Guid, groupColumn.Kind);
        Assert.True(groupColumn.IsNullable);
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Manga", "", WorkKind.Manga);
        db.Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var filmId = Guid.NewGuid();
        var film = new Work("Film", "", WorkKind.AnimeFilm);
        db.Add(film);
        db.Entry(film).StampVersionedKey(filmId, 1);
        db.Entry(film).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var seriesId = Guid.NewGuid();
        var series = new Work("Series", "", WorkKind.AnimeSeries);
        db.Add(series);
        db.Entry(series).StampVersionedKey(seriesId, 1);
        db.Entry(series).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Chapter", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var releaseId = Guid.NewGuid();
        var release = new Release("en-US", ReleaseStatus.Published, "");
        db.Add(release);
        db.Entry(release).StampVersionedKey(releaseId, 1);
        db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        await db.SaveChangesAsync();

        var rawCommands = new RawDatabaseCommands(core, new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System);
        var rawGroupId = Guid.NewGuid();
        var rawUnitId = Guid.NewGuid();
        var rawGroupKey = new Dictionary<string, JsonElement>
        {
            ["Key"] = JsonSerializer.SerializeToElement(rawGroupId),
            ["Version"] = JsonSerializer.SerializeToElement(1L)
        };
        var rawUnitKey = new Dictionary<string, JsonElement>
        {
            ["Key"] = JsonSerializer.SerializeToElement(rawUnitId),
            ["Version"] = JsonSerializer.SerializeToElement(1L)
        };
        Assert.IsType<RawWriteResult.Saved>(await rawCommands.Insert("FanSubWorkGroups",
            new Dictionary<string, JsonElement>(rawGroupKey)
            {
                ["Name"] = JsonSerializer.SerializeToElement("Raw group"),
                ["Position"] = JsonSerializer.SerializeToElement(99),
                ["WorkId"] = JsonSerializer.SerializeToElement(workId)
            }));
        Assert.IsType<RawWriteResult.Saved>(await rawCommands.Update("FanSubWorkGroups", rawGroupKey,
            new Dictionary<string, JsonElement> { ["TotalUnits"] = JsonSerializer.SerializeToElement(12) }));
        Assert.IsType<RawWriteResult.Saved>(await rawCommands.Insert("FanSubWorkUnits",
            new Dictionary<string, JsonElement>(rawUnitKey)
            {
                ["Name"] = JsonSerializer.SerializeToElement("Raw unit"),
                ["Position"] = JsonSerializer.SerializeToElement(99),
                ["WorkId"] = JsonSerializer.SerializeToElement(workId),
                ["WorkGroupId"] = JsonSerializer.SerializeToElement(rawGroupId)
            }));
        Assert.IsType<RawWriteResult.Saved>(await rawCommands.Update("FanSubWorkUnits", rawUnitKey,
            new Dictionary<string, JsonElement> { ["WorkGroupId"] = JsonSerializer.SerializeToElement<Guid?>(null) }));
        Assert.IsType<RawWriteResult.Deleted>(await rawCommands.Delete("FanSubWorkUnits", rawUnitKey));
        Assert.IsType<RawWriteResult.Deleted>(await rawCommands.Delete("FanSubWorkGroups", rawGroupKey));

        var groups = new WorkGroupCommands(module, Substitute.For<IModuleFiles>());
        core.ContentLocaleSpecified = true;
        core.SelectedContentLocale = Some("hu-HU");
        var first = Assert.IsType<VersionedSaveResult.Saved>(await groups.Create(new("Volume 1", 1, workId))).Id;
        core.ContentLocaleSpecified = false;
        core.SelectedContentLocale = None;
        Assert.Equal(Some("hu-HU"), await ((IContentLocaleStore)core).FindContentLocale(nameof(WorkGroup), first.Key, default));
        Assert.Contains(AuditAt, await db.Set<AuditLogEntry>()
            .Where(entry => entry.EntityName == nameof(WorkGroup))
            .Select(entry => entry.Timestamp).ToListAsync());
        var second = Assert.IsType<VersionedSaveResult.Saved>(await groups.Create(new("Volume 2", 2, workId))).Id;
        var season = Assert.IsType<VersionedSaveResult.Saved>(await groups.Create(new("Season 1", 1, seriesId))).Id;
        Assert.IsType<VersionedSaveResult.Rejected>(await groups.Create(new("Duplicate", 1, workId)));
        Assert.IsType<VersionedSaveResult.Rejected>(await groups.Create(new("Invalid", 1, filmId)));
        Assert.IsType<VersionedSaveResult.Rejected>(await groups.Update(first.Key, 1, new("Move", 1, filmId)));
        Assert.IsType<VersionedSaveResult.Rejected>(await groups.Update(first.Key, 1, new("Move", 1, seriesId)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await groups.Update(first.Key, 2, new("Stale", 1, workId)));
        var works = new WorkCommands(module, Substitute.For<IModuleFiles>());
        Assert.IsType<VersionedSaveResult.Rejected>(await works.Update(workId, 1,
            new WorkDraft("Manga", "", WorkKind.AnimeSeries, propertyId)));

        var units = new WorkUnitCommands(module, Substitute.For<IModuleFiles>());
        Assert.IsType<VersionedSaveResult.Rejected>(await units.SetGroup(unitId, 1, Some(Guid.NewGuid())));
        Assert.IsType<VersionedSaveResult.Rejected>(await units.SetGroup(unitId, 1, Some(season.Key)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.SetGroup(unitId, 1, Some(first.Key)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await units.SetGroup(unitId, 1, Some(second.Key)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.Update(unitId, 2, new("Edited", 1, workId)));
        Assert.IsType<VersionedSaveResult.Saved>(await groups.Update(first.Key, 1, new("Renamed", 1, workId)));
        var coverId = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync(
            $"""UPDATE "FanSubWorkGroups" SET "CoverImageId" = {coverId} WHERE "Key" = {first.Key} AND "Version" = {2L}""");
        var queries = new FanSubCatalogQueries(module);
        var listing = (await queries.FindWorkUnit(unitId)).ToNullable()!;
        Assert.Equal(3, listing.Version);
        Assert.Equal(first.Key, listing.GroupId);
        Assert.Equal("Renamed", listing.GroupName);
        Assert.Equal(2, (await queries.FindWorkGroup(first.Key)).ToNullable()!.Version);
        var page = new ListRequest(new Flipper(1, 10), None, None);
        var groupPage = await queries.ListWorkGroups(workId, page);
        Assert.Equal([first.Key, second.Key], groupPage.Results.GetOrElse([]).Select(row => row.Id));
        Assert.All(groupPage.Results.GetOrElse([]), row => Assert.Equal(WorkKind.Manga, row.WorkKind));
        Assert.Equal(first.Key, Assert.Single((await queries.ListWorkUnits(workId, page)).Results.GetOrElse([])).GroupId);
        Assert.Equal(unitId, Assert.Single((await queries.ListWorkUnits(workId, page,
            groupId: Some(first.Key))).Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListWorkUnits(workId, page, groupId: Some(season.Key))).Total);
        Assert.Equal(0, (await queries.ListWorkUnits(workId, page, ungrouped: true)).Total);
        var catalog = (await queries.FindPublicIntellectualPropertyCatalog(propertyId)).ToNullable()!;
        var manga = Assert.Single(catalog.Works, item => item.Name == "Manga");
        Assert.Equal([first.Key, second.Key], manga.Groups.Select(group => group.Id));
        Assert.Equal(coverId, manga.Groups[0].CoverImageId);
        Assert.Equal(unitId, Assert.Single(manga.Units).Id);
        Assert.Equal(first.Key, Assert.Single(manga.Units).GroupId);
        Assert.Equal(releaseId, Assert.Single(Assert.Single(manga.Units).Releases).Id);
        var blockedByWork = await db.InheritContentRestrictions([workId]);
        Assert.Contains(first.Key, blockedByWork);
        Assert.Contains(unitId, blockedByWork);
        var blockedByGroup = await db.InheritContentRestrictions([first.Key]);
        Assert.DoesNotContain(unitId, blockedByGroup);
        Assert.DoesNotContain(releaseId, blockedByGroup);
        core.HiddenContentIds = blockedByGroup;
        Assert.True((await queries.FindWorkGroup(first.Key)).IsNone());
        Assert.Equal(0, (await queries.ListWorkUnits(workId, page, groupId: Some(first.Key))).Total);
        Assert.Equal(unitId, Assert.Single((await queries.ListWorkUnits(workId, page,
            ungrouped: true)).Results.GetOrElse([])).Id);
        Assert.DoesNotContain(Assert.Single((await queries.FindPublicIntellectualPropertyCatalog(propertyId))
            .ToNullable()!.Works, item => item.Name == "Manga").Groups, group => group.Id == first.Key);
        Assert.Null((await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        core.HiddenContentIds = [];
        var locale = await db.ResolveContentLocales(
            [new ContentLocaleItem(nameof(WorkGroup), first.Key, "hu-HU")], "en-US");
        Assert.Contains($"{nameof(WorkGroup)}:{first.Key:D}", locale.HiddenKeys);
        Assert.DoesNotContain($"{nameof(WorkUnit)}:{unitId:D}", locale.HiddenKeys);
        var ownerLocale = await db.ResolveContentLocales(
            [new ContentLocaleItem(nameof(Work), workId, "hu-HU")], "en-US");
        Assert.Contains($"{nameof(WorkGroup)}:{first.Key:D}", ownerLocale.HiddenKeys);
        Assert.Contains($"{nameof(WorkUnit)}:{unitId:D}", ownerLocale.HiddenKeys);
        core.IncludeAllContentLocales = false;
        core.HiddenLocaleContentKeys = locale.HiddenKeys;
        Assert.True((await queries.FindWorkGroup(first.Key)).IsNone());
        Assert.DoesNotContain(Assert.Single((await queries.FindPublicIntellectualPropertyCatalog(propertyId))
            .ToNullable()!.Works, item => item.Name == "Manga").Groups, group => group.Id == first.Key);
        Assert.Null((await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        core.HiddenLocaleContentKeys = [];
        core.IncludeAllContentLocales = true;
        core.HiddenContentIds = [first.Key];
        Assert.Null((await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        Assert.IsType<VersionedSaveResult.Rejected>(await units.SetGroup(unitId, 3, Some(first.Key)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.Update(unitId, 3, new("Edited while restricted", 1, workId)));
        core.HiddenContentIds = [];
        Assert.Equal(first.Key, (await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        core.IncludeAllContentLocales = false;
        core.HiddenLocaleContentKeys = [$"{nameof(WorkGroup)}:{first.Key:D}"];
        Assert.Null((await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        Assert.IsType<VersionedSaveResult.Rejected>(await units.SetGroup(unitId, 4, Some(first.Key)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.Update(unitId, 4, new("Edited while localized", 1, workId)));
        core.HiddenLocaleContentKeys = [];
        core.IncludeAllContentLocales = true;
        Assert.Equal(first.Key, (await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        Assert.True(await groups.Delete(first.Key));
        Assert.True(await db.Set<WorkGroup>().IgnoreQueryFilters().OfKey(first.Key).AnyAsync());
        Assert.True((await queries.FindWorkGroup(first.Key)).IsNone());
        Assert.Null((await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        Assert.Equal(0, (await queries.ListWorkUnits(workId, page, groupId: Some(first.Key))).Total);
        Assert.Equal(unitId, Assert.Single((await queries.ListWorkUnits(workId, page,
            ungrouped: true)).Results.GetOrElse([])).Id);
        Assert.Null((await queries.FindWorkUnit(unitId)).ToNullable()!.GroupName);
        Assert.Null(Assert.Single((await queries.FindPublicIntellectualPropertyCatalog(propertyId))
            .ToNullable()!.Works, item => item.Name == "Manga").Units.Single().GroupId);
        Assert.IsType<VersionedSaveResult.Rejected>(await works.Update(workId, 1,
            new WorkDraft("Manga", "", WorkKind.AnimeSeries, propertyId)));
        Assert.IsType<VersionedSaveResult.Rejected>(await units.SetGroup(unitId, 5, Some(first.Key)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.Update(unitId, 5, new("Edited while hidden", 1, workId)));
        Assert.Equal(first.Key, await module.WorkUnits.IgnoreQueryFilters().OfKey(unitId)
            .Where(unit => EF.Property<long>(unit, "Version") == 6)
            .Select(unit => EF.Property<Guid?>(unit, "WorkGroupId")).SingleAsync());
        Assert.True(await groups.Restore(first.Key));
        Assert.Equal(first.Key, (await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        Assert.True(await groups.Delete(first.Key));
        Assert.IsType<VersionedSaveResult.Rejected>(await units.Update(unitId, 6, new("Move", 1, seriesId)));
        Assert.IsType<VersionedSaveResult.Saved>(await units.SetGroup(unitId, 6, None));
        Assert.Null((await queries.FindWorkUnit(unitId)).ToNullable()!.GroupId);
        Assert.DoesNotContain(unitId, await db.InheritContentRestrictions([first.Key]));
        var ensuredGroup = Guid.NewGuid();
        IVersionedCommands<WorkGroupDraft> groupCommands = groups;
        Assert.True(await groupCommands.Ensure(ensuredGroup, new WorkGroupDraft("Ensured", 3, workId)));
        var ensuredUnit = Guid.NewGuid();
        IVersionedCommands<WorkUnitDraft> unitCommands = units;
        Assert.True(await unitCommands.Ensure(ensuredUnit,
            new WorkUnitDraft("Ensured chapter", 2, workId, Some<Option<Guid>>(Some(ensuredGroup)))));
        Assert.Equal(ensuredGroup, (await queries.FindWorkUnit(ensuredUnit)).ToNullable()!.GroupId);
        Assert.DoesNotContain(ensuredUnit, await db.InheritContentRestrictions([ensuredGroup]));
        Assert.IsType<VersionedSaveResult.Saved>(await units.SetGroup(ensuredUnit, 1, Some(second.Key)));
        var firstUnitPage = await queries.ListWorkUnits(workId, new ListRequest(new Flipper(1, 1), None, None));
        Assert.NotEqual(ensuredUnit, Assert.Single(firstUnitPage.Results.GetOrElse([])).Id);
        var filteredUnits = await queries.ListWorkUnits(workId,
            new ListRequest(new Flipper(1, 1), Some(" ENSURED "), None));
        Assert.Equal(1, filteredUnits.Total);
        Assert.Equal(ensuredUnit, Assert.Single(filteredUnits.Results.GetOrElse([])).Id);
        var filteredGroupUnits = await queries.ListWorkUnits(workId,
            new ListRequest(new Flipper(1, 1), Some(" ENSURED "), None), groupId: Some(second.Key));
        Assert.Equal(1, filteredGroupUnits.Total);
        Assert.Equal(ensuredUnit, Assert.Single(filteredGroupUnits.Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListWorkUnits(workId,
            new ListRequest(new Flipper(1, 1), Some(" ENSURED "), None), ungrouped: true)).Total);
        var filteredGroups = await queries.ListWorkGroups(workId,
            new ListRequest(new Flipper(1, 1), Some(" ENSURED "), None));
        Assert.Equal(1, filteredGroups.Total);
        Assert.Equal(ensuredGroup, Assert.Single(filteredGroups.Results.GetOrElse([])).Id);
        Assert.DoesNotContain(ensuredUnit, await db.InheritContentRestrictions([ensuredGroup]));
        var oldGroupLocale = await db.ResolveContentLocales(
            [new ContentLocaleItem(nameof(WorkGroup), ensuredGroup, "hu-HU")], "en-US");
        Assert.DoesNotContain($"{nameof(WorkUnit)}:{ensuredUnit:D}", oldGroupLocale.HiddenKeys);
        VersionedCommands<WorkGroup, WorkGroupDraft> baseGroups = groups;
        VersionedCommands<WorkUnit, WorkUnitDraft> baseUnits = units;
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            baseGroups.Ensure(Guid.NewGuid(), new WorkGroupDraft("Unsafe", 4, workId)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            baseUnits.Ensure(Guid.NewGuid(), new WorkUnitDraft("Unsafe", 3, workId)));
        Assert.True(await db.Set<Release>().AnyAsync(row => EF.Property<Guid>(row, "Key") == releaseId
            && EF.Property<Guid>(row, "WorkUnitId") == unitId));
        await db.MarkSoftDeletedAsync(module.IntellectualProperties.OfKey(propertyId));
        await db.SaveChangesAsync();
        Assert.True((await queries.FindWorkGroup(first.Key)).IsNone());
        Assert.True((await queries.FindWorkUnit(unitId)).IsNone());
        Assert.Equal(0, (await queries.ListWorkGroups(workId, page)).Total);
    }

    private static async Task ExercisePostgresRaces(DbContextOptions<WebContextPostgres> options)
    {
        await using var seed = new WebContextPostgres(options, WebToolsModules.Catalog);
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Race property", "");
        seed.Add(property);
        seed.Entry(property).StampVersionedKey(propertyId, 1);
        var kindWorkId = Guid.NewGuid();
        var kindWork = new Work("Kind race", "", WorkKind.Manga);
        seed.Add(kindWork);
        seed.Entry(kindWork).StampVersionedKey(kindWorkId, 1);
        seed.Entry(kindWork).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var groupWorkId = Guid.NewGuid();
        var groupWork = new Work("Group race", "", WorkKind.Manga);
        seed.Add(groupWork);
        seed.Entry(groupWork).StampVersionedKey(groupWorkId, 1);
        seed.Entry(groupWork).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var groupId = Guid.NewGuid();
        var group = new WorkGroup("Race group", 1);
        seed.Add(group);
        seed.Entry(group).StampVersionedKey(groupId, 1);
        seed.Entry(group).Property<Guid>("WorkId").CurrentValue = groupWorkId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Race unit", 1);
        seed.Add(unit);
        seed.Entry(unit).StampVersionedKey(unitId, 1);
        seed.Entry(unit).Property<Guid>("WorkId").CurrentValue = groupWorkId;
        var softGroupId = Guid.NewGuid();
        var softGroup = new WorkGroup("Soft-delete race", 2);
        seed.Add(softGroup);
        seed.Entry(softGroup).StampVersionedKey(softGroupId, 1);
        seed.Entry(softGroup).Property<Guid>("WorkId").CurrentValue = groupWorkId;
        var softUnitId = Guid.NewGuid();
        var softUnit = new WorkUnit("Soft-delete unit", 2);
        seed.Add(softUnit);
        seed.Entry(softUnit).StampVersionedKey(softUnitId, 1);
        seed.Entry(softUnit).Property<Guid>("WorkId").CurrentValue = groupWorkId;
        var lifecycleRaceGroupId = Guid.NewGuid();
        var lifecycleRaceGroup = new WorkGroup("Lifecycle edit race", 4);
        seed.Add(lifecycleRaceGroup);
        seed.Entry(lifecycleRaceGroup).StampVersionedKey(lifecycleRaceGroupId, 1);
        seed.Entry(lifecycleRaceGroup).Property<Guid>("WorkId").CurrentValue = groupWorkId;
        await seed.SaveChangesAsync();

        {
            await using var weakContext = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var weak = await weakContext.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            var weakGroups = new WorkGroupCommands(weakContext, Substitute.For<IModuleFiles>());
            var weakWorks = new WorkCommands(weakContext, Substitute.For<IModuleFiles>());
            var weakUnits = new WorkUnitCommands(weakContext, Substitute.For<IModuleFiles>());
            await Assert.ThrowsAsync<InvalidOperationException>(() => weakGroups.Create(new("Bad", 2, groupWorkId)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => weakGroups.Ensure(Guid.NewGuid(), new("Bad", 2, groupWorkId)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => weakGroups.Delete(groupId));
            await Assert.ThrowsAsync<InvalidOperationException>(() => weakGroups.HardDelete(groupId));
            await Assert.ThrowsAsync<InvalidOperationException>(() => weakWorks.Update(kindWorkId, 1,
                new WorkDraft("Kind race", "", WorkKind.AnimeSeries, propertyId)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => weakUnits.SetGroup(unitId, 1, Some(groupId)));
            await Assert.ThrowsAsync<InvalidOperationException>(() => weakUnits.Update(unitId, 1,
                new WorkUnitDraft("Race unit", 1, groupWorkId)));
            await weak.RollbackAsync();
        }

        {
            await using var creator = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var changer = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var creating = await creator.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var created = Assert.IsType<VersionedSaveResult.Saved>(
                await new WorkGroupCommands(creator, Substitute.For<IModuleFiles>()).Create(new("Volume", 1, kindWorkId))).Id;
            await using var changing = await changer.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.IsType<VersionedSaveResult.Saved>(await new WorkCommands(changer, Substitute.For<IModuleFiles>())
                .Update(kindWorkId, 1, new WorkDraft("Kind race", "", WorkKind.AnimeSeries, propertyId)));
            await changing.CommitAsync();
            var exception = await Assert.ThrowsAsync<PostgresException>(() => creating.CommitAsync());
            Assert.Equal(PostgresErrorCodes.SerializationFailure, exception.SqlState);
            await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
            Assert.False(await verify.Set<WorkGroup>().IgnoreQueryFilters().OfKey(created.Key).AnyAsync());
        }

        {
            await using var assigning = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var removing = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var assignment = await assigning.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.IsType<VersionedSaveResult.Saved>(await new WorkUnitCommands(assigning, Substitute.For<IModuleFiles>()).SetGroup(unitId, 1, Some(groupId)));
            await using var deletion = await removing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var groups = new WorkGroupCommands(removing, Substitute.For<IModuleFiles>());
            Assert.True(await groups.Delete(groupId));
            Assert.Equal(HardDeleteResult.Deleted, await groups.HardDelete(groupId));
            await deletion.CommitAsync();
            var exception = await Assert.ThrowsAsync<PostgresException>(() => assignment.CommitAsync());
            Assert.Equal(PostgresErrorCodes.SerializationFailure, exception.SqlState);
            await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
            Assert.False(await verify.Set<WorkGroup>().IgnoreQueryFilters().OfKey(groupId).AnyAsync());
            Assert.Equal(1, await verify.Set<WorkUnit>().IgnoreQueryFilters().OfKey(unitId)
                .MaxAsync(row => EF.Property<long>(row, "Version")));
        }
        {
            await using var assigning = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var assignment = await assigning.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.IsType<VersionedSaveResult.Saved>(await new WorkUnitCommands(assigning, Substitute.For<IModuleFiles>()).SetGroup(softUnitId, 1, Some(softGroupId)));
            await using var deletion = await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.True(await new WorkGroupCommands(deleting, Substitute.For<IModuleFiles>()).Delete(softGroupId));
            await deletion.CommitAsync();
            var assignmentCommitted = true;
            try
            {
                await assignment.CommitAsync();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.SerializationFailure)
            {
                assignmentCommitted = false;
            }
            await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
            var visible = (await new FanSubCatalogQueries(verify).FindWorkUnit(softUnitId)).ToNullable()!;
            Assert.Null(visible.GroupId);
            Assert.Equal(assignmentCommitted ? 2 : 1, visible.Version);
            Assert.IsType<VersionedSaveResult.Saved>(await new WorkUnitCommands(verify, Substitute.For<IModuleFiles>()).Update(
                softUnitId, visible.Version, new WorkUnitDraft("Edited after deletion", 2, groupWorkId)));
        }
        {
            await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var editing = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var deletion = await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.Equal(VersionedLifecycleResult.Applied,
                await new WorkGroupCommands(deleting, Substitute.For<IModuleFiles>())
                    .DeleteObserved(lifecycleRaceGroupId, 1, 0));
            await using var edit = await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            Assert.IsType<VersionedSaveResult.Saved>(
                await new WorkGroupCommands(editing, Substitute.For<IModuleFiles>())
                    .Update(lifecycleRaceGroupId, 1, new WorkGroupDraft("Edited during delete", 5, groupWorkId)));
            await edit.CommitAsync();

            var deletionCommitted = true;
            try
            {
                await deletion.CommitAsync();
            }
            catch (PostgresException exception) when (exception.SqlState == PostgresErrorCodes.SerializationFailure)
            {
                deletionCommitted = false;
            }

            Assert.False(deletionCommitted);
            await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
            var visible = (await new FanSubCatalogQueries(verify).FindWorkGroup(lifecycleRaceGroupId)).ToNullable();
            Assert.NotNull(visible);
            Assert.Equal(2, visible.Version);
            Assert.Equal("Edited during delete", visible.Name);
        }
    }
}
