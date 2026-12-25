using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Common.Storage;
using Behind.Core.Database.Auditing;
using Behind.Core.Database;
using Behind.Core.Database.Postgres;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NSubstitute;

namespace Behind.Tests.FanSub;

public sealed class FanSubCatalogLinkPersistenceTests
{
    private static readonly DateTimeOffset AuditAt =
        new DateTimeOffset(2026, 12, 21, 1, 2, 3, TimeSpan.Zero).AddTicks(1234567);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqliteMigrationsPreserveCatalogData(bool upgrade)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<FanSubContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using var context = new FanSubContextSqlite(options);
        if (upgrade)
        {
            await context.GetService<IMigrator>().MigrateAsync("20261221065942_AddFanSubWikiPages");
            await SeedCatalog(context);
        }
        else
        {
            await context.Database.MigrateAsync();
            await SeedCatalog(context);
        }

        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        Assert.Equal("Existing property", await context.Set<IntellectualProperty>().Select(row => row.Name).SingleAsync());
        Assert.Equal("Existing work", await context.Set<Work>().Select(row => row.Name).SingleAsync());
        Assert.Equal("Existing unit", await context.Set<WorkUnit>().Select(row => row.Name).SingleAsync());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Empty(await context.Set<CatalogLink>().ToListAsync());
    }

    [Fact]
    public async Task SqliteCatalogLinksValidateVersionScopeVisibilityAndLifecycle()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt)))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        await ExerciseCatalogLinks(context);
        await ExerciseOwnerHardDeletes(context);
    }

    [Fact]
    public async Task SqliteOwnerDeleteCannotRaceLinkCreation()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-owner-race-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt)))
            .Options;
        await using var seed = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(seed);
        var ownerId = Guid.NewGuid();
        var property = new IntellectualProperty("Race property", "");
        seed.Add(property);
        seed.Entry(property).StampVersionedKey(ownerId, 1);
        await seed.SaveChangesAsync();
        IVersionedCommands<IntellectualPropertyDraft> observedLifecycle =
            new IntellectualPropertyCommands(seed, Substitute.For<IModuleFiles>());
        Assert.Equal(
            new VersionedLifecycleSnapshot(1, false, 0),
            await observedLifecycle.ObserveLifecycle(ownerId));
        Assert.Equal(VersionedLifecycleResult.Applied, await observedLifecycle.DeleteObserved(ownerId, 1, 0));
        Assert.Equal(
            new VersionedLifecycleSnapshot(1, true, 1),
            await observedLifecycle.ObserveLifecycle(ownerId));
        Assert.Equal(VersionedLifecycleResult.Applied, await observedLifecycle.RestoreObserved(ownerId, 1, 1));
        Assert.Equal(VersionedLifecycleResult.Conflict, await observedLifecycle.DeleteObserved(ownerId, 1, 0));
        await using var creator = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var remover = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var creating = await creator.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(await new FanSubCatalogLinkCommands(creator).Create(
            CatalogLinkOwnerScope.IntellectualProperty, ownerId,
            new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Race", "https://example.org/")));
        IVersionedCommands<IntellectualPropertyDraft> owners =
            new IntellectualPropertyCommands(remover, Substitute.For<IModuleFiles>());
        var exception = await Assert.ThrowsAsync<SqliteException>(() => owners.Delete(ownerId));
        Assert.Contains(exception.SqliteErrorCode, new[] { 5, 6 });
        await creating.CommitAsync();
        Assert.Equal(VersionedLifecycleResult.Applied, await owners.DeleteObserved(ownerId, 1, 2));
        Assert.Equal(VersionedLifecycleResult.Rejected, await owners.HardDeleteObserved(ownerId, 1, 3));
    }

    [Fact]
    public async Task SqliteCatalogLinkObservedDeleteRacingVersionedEditRejectsStaleDelete()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-link-lifecycle-race-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt)))
            .Options;
        var ownerId = Guid.NewGuid();
        Guid linkId;
        await using (var seed = new WebContextSqlite(options, WebToolsModules.Catalog))
        {
            TestDbContextFactory.InitializeSchema(seed);
            var owner = new IntellectualProperty("Lifecycle race owner", "");
            seed.Add(owner);
            seed.Entry(owner).StampVersionedKey(ownerId, 1);
            await seed.SaveChangesAsync();
            var created = Assert.IsType<VersionedSaveResult.Saved>(
                await new FanSubCatalogLinkCommands(seed).Create(
                    CatalogLinkOwnerScope.IntellectualProperty,
                    ownerId,
                    new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Original", "https://example.org/"))).Id;
            linkId = created.Key;
        }

        await using var editing = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var editTransaction =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new FanSubCatalogLinkCommands(editing).Update(
                linkId,
                1,
                CatalogLinkOwnerScope.IntellectualProperty,
                ownerId,
                new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Edited during delete", "https://example.org/")));

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => new FanSubCatalogLinkCommands(deleting).DeleteObserved(linkId, 1, 0));
        var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
        Assert.NotNull(sqliteException);
        Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
        await editTransaction.CommitAsync();

        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        var queries = new FanSubCatalogLinkQueries(verify);
        var visible = Required(await queries.Find(linkId));
        Assert.Equal(2, visible.Version);
        Assert.Equal("Edited during delete", visible.Label);
        Assert.Equal(
            CatalogLinkLifecycleResult.VersionConflict,
            await new FanSubCatalogLinkCommands(verify).DeleteObserved(linkId, 1, 0));
    }

    [Fact]
    public async Task CatalogManagementListsIncludeLifecycleTokensForDeletedPropertiesAndWorks()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt)))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);

        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Lifecycle property", "");
        context.Add(property);
        context.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Lifecycle work", "", WorkKind.AnimeSeries);
        context.Add(work);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        await context.SaveChangesAsync();

        IVersionedCommands<IntellectualPropertyDraft> propertyCommands =
            new IntellectualPropertyCommands(context, Substitute.For<IModuleFiles>());
        IVersionedCommands<WorkDraft> workCommands =
            new WorkCommands(context, Substitute.For<IModuleFiles>());
        Assert.Equal(VersionedLifecycleResult.Applied, await workCommands.DeleteObserved(workId, 1, 0));
        Assert.Equal(VersionedLifecycleResult.Applied, await workCommands.RestoreObserved(workId, 1, 1));
        Assert.Equal(VersionedLifecycleResult.Conflict, await workCommands.DeleteObserved(workId, 1, 1));
        Assert.Equal(VersionedLifecycleResult.Applied, await workCommands.DeleteObserved(workId, 1, 2));

        var queries = new FanSubCatalogQueries(context);
        var deletedWork = Assert.Single((await queries.ListWorks(
            new ListRequest(new Flipper(1, 10), None, None),
            state: DeletionState.Deleted,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.True(deletedWork.IsDeleted);
        Assert.Equal(3, deletedWork.LifecycleToken);

        Assert.Equal(VersionedLifecycleResult.Applied, await propertyCommands.DeleteObserved(propertyId, 1, 0));
        Assert.Equal(VersionedLifecycleResult.Applied, await propertyCommands.RestoreObserved(propertyId, 1, 1));
        Assert.Equal(VersionedLifecycleResult.Applied, await propertyCommands.DeleteObserved(propertyId, 1, 2));
        var deletedProperty = Assert.Single((await queries.ListIntellectualProperties(
            new ListRequest(new Flipper(1, 10), None, None),
            DeletionState.Deleted,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.True(deletedProperty.IsDeleted);
        Assert.Equal(3, deletedProperty.LifecycleToken);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task PostgresMigrationsAndCatalogLinksPreserveData(bool upgrade)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = PostgresTestContainer.Builder(image)
            .WithLabel("behind.test", "fansub-catalog-links")
            .Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        var migrationOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using (var migration = new FanSubContextPostgres(migrationOptions))
        {
            if (upgrade)
            {
                await migration.GetService<IMigrator>().MigrateAsync("20261221065946_AddFanSubWikiPages");
                await SeedCatalog(migration);
            }
            else
            {
                await migration.Database.MigrateAsync();
                await SeedCatalog(migration);
            }
            await migration.Database.MigrateAsync();
            await migration.Database.MigrateAsync();
            Assert.Equal("Existing property", await migration.Set<IntellectualProperty>().Select(row => row.Name).SingleAsync());
            Assert.Equal("Existing work", await migration.Set<Work>().Select(row => row.Name).SingleAsync());
            Assert.Equal("Existing unit", await migration.Set<WorkUnit>().Select(row => row.Name).SingleAsync());
            Assert.Empty(await migration.Database.GetPendingMigrationsAsync());
            Assert.False(migration.Database.HasPendingModelChanges());
        }

        var audit = new AuditSaveChangesInterceptor(
            () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt));
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(audit)
            .Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        await ExerciseCatalogLinks(context);
        await ExerciseOwnerHardDeletes(context);
        await ExercisePostgresOwnerDeleteRace(options);
        await ExercisePostgresCatalogLinkLifecycleRace(options);
    }

    private static async Task ExercisePostgresCatalogLinkLifecycleRace(
        DbContextOptions<WebContextPostgres> options)
    {
        var ownerId = Guid.NewGuid();
        Guid linkId;
        await using (var seed = new WebContextPostgres(options, WebToolsModules.Catalog))
        {
            var owner = new IntellectualProperty("Lifecycle race owner", "");
            seed.Add(owner);
            seed.Entry(owner).StampVersionedKey(ownerId, 1);
            await seed.SaveChangesAsync();
            var created = Assert.IsType<VersionedSaveResult.Saved>(
                await new FanSubCatalogLinkCommands(seed).Create(
                    CatalogLinkOwnerScope.IntellectualProperty,
                    ownerId,
                    new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Original", "https://example.org/"))).Id;
            linkId = created.Key;
        }

        await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var editing = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var deletion =
            await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.Equal(
            CatalogLinkLifecycleResult.Applied,
            await new FanSubCatalogLinkCommands(deleting).DeleteObserved(linkId, 1, 0));
        await using var edit =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new FanSubCatalogLinkCommands(editing).Update(
                linkId,
                1,
                CatalogLinkOwnerScope.IntellectualProperty,
                ownerId,
                new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Edited during delete", "https://example.org/")));
        await edit.CommitAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => deletion.CommitAsync());
        Assert.Equal(PostgresErrorCodes.SerializationFailure, exception.SqlState);

        await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
        var queries = new FanSubCatalogLinkQueries(verify);
        var visible = Required(await queries.Find(linkId));
        Assert.Equal(2, visible.Version);
        Assert.Equal("Edited during delete", visible.Label);
        Assert.Equal(
            CatalogLinkLifecycleResult.VersionConflict,
            await new FanSubCatalogLinkCommands(verify).DeleteObserved(linkId, 1, 0));
    }

    private static async Task ExercisePostgresOwnerDeleteRace(DbContextOptions<WebContextPostgres> options)
    {
        await using var seed = new WebContextPostgres(options, WebToolsModules.Catalog);
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Race property", "");
        seed.Add(property);
        seed.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Race work", "", WorkKind.AnimeSeries);
        seed.Add(work);
        seed.Entry(work).StampVersionedKey(workId, 1);
        seed.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Race unit", 1);
        seed.Add(unit);
        seed.Entry(unit).StampVersionedKey(unitId, 1);
        seed.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var groupId = Guid.NewGuid();
        var group = new WorkGroup("Race group", 1);
        seed.Add(group);
        seed.Entry(group).StampVersionedKey(groupId, 1);
        seed.Entry(group).Property<Guid>("WorkId").CurrentValue = workId;
        await seed.SaveChangesAsync();

        await Race(CatalogLinkOwnerScope.WorkGroup, groupId);
        await Race(CatalogLinkOwnerScope.WorkUnit, unitId);
        await Race(CatalogLinkOwnerScope.Work, workId);
        await Race(CatalogLinkOwnerScope.IntellectualProperty, propertyId);
        return;

        async Task Race(CatalogLinkOwnerScope scope, Guid ownerId)
        {
            await using var creator = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using var remover = new WebContextPostgres(options, WebToolsModules.Catalog);
            await using (var weak = await remover.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted))
            {
                switch (scope)
                {
                    case CatalogLinkOwnerScope.IntellectualProperty:
                        await RejectWeak(new IntellectualPropertyCommands(remover, Substitute.For<IModuleFiles>()));
                        break;
                    case CatalogLinkOwnerScope.Work:
                        await RejectWeak(new WorkCommands(remover, Substitute.For<IModuleFiles>()));
                        break;
                    case CatalogLinkOwnerScope.WorkUnit:
                        VersionedCommands<WorkUnit, WorkUnitDraft> viaBase =
                            new WorkUnitCommands(remover, Substitute.For<IModuleFiles>());
                        await Assert.ThrowsAsync<InvalidOperationException>(() => viaBase.HardDelete(ownerId));
                        break;
                    case CatalogLinkOwnerScope.WorkGroup:
                        await RejectWeak(new WorkGroupCommands(remover, Substitute.For<IModuleFiles>()));
                        break;
                }
                await weak.RollbackAsync();
            }
            await using var creating = await creator.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var link = Assert.IsType<VersionedSaveResult.Saved>(await new FanSubCatalogLinkCommands(creator).Create(
                scope, ownerId, new CatalogLinkDraft(CatalogLinkKind.Purchase, "Race", "https://example.org/"))).Id;
            await using var deleting = await remover.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
            var result = scope switch
            {
                CatalogLinkOwnerScope.IntellectualProperty => await DeleteOwner(
                    new IntellectualPropertyCommands(remover, Substitute.For<IModuleFiles>())),
                CatalogLinkOwnerScope.Work => await DeleteOwner(
                    new WorkCommands(remover, Substitute.For<IModuleFiles>())),
                CatalogLinkOwnerScope.WorkGroup => await DeleteOwner(new WorkGroupCommands(remover, Substitute.For<IModuleFiles>())),
                _ => await DeleteOwner(new WorkUnitCommands(remover, Substitute.For<IModuleFiles>()))
            };
            Assert.Equal(HardDeleteResult.Deleted, result);
            await deleting.CommitAsync();
            var exception = await Assert.ThrowsAsync<PostgresException>(() => creating.CommitAsync());
            Assert.Equal(PostgresErrorCodes.SerializationFailure, exception.SqlState);

            await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
            Assert.False(await verify.Set<CatalogLink>().IgnoreQueryFilters().OfKey(link.Key).AnyAsync());

            async Task<HardDeleteResult> DeleteOwner<TDraft>(IVersionedCommands<TDraft> commands)
            {
                Assert.True(await commands.Delete(ownerId));
                return await commands.HardDelete(ownerId);
            }

            async Task RejectWeak<TDraft>(IVersionedCommands<TDraft> commands) =>
                await Assert.ThrowsAsync<InvalidOperationException>(() => commands.HardDelete(ownerId));
        }
    }

    private static async Task SeedCatalog(DbContext context)
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubIntellectualProperties" ("Key", "Version", "Name", "Description") VALUES ({propertyId}, {1L}, {"Existing property"}, {""})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorks" ("Key", "Version", "Name", "Description", "Kind", "IntellectualPropertyId") VALUES ({workId}, {1L}, {"Existing work"}, {""}, {"AnimeSeries"}, {propertyId})""");
        await context.Database.ExecuteSqlAsync(
            $"""INSERT INTO "FanSubWorkUnits" ("Key", "Version", "Name", "Position", "WorkId") VALUES ({unitId}, {1L}, {"Existing unit"}, {1}, {workId})""");
    }

    private static async Task ExerciseOwnerHardDeletes(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Independent property", "");
        db.Set<IntellectualProperty>().Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var parentId = Guid.NewGuid();
        var parent = new IntellectualProperty("Parent property", "");
        db.Set<IntellectualProperty>().Add(parent);
        db.Entry(parent).StampVersionedKey(parentId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Independent work", "", WorkKind.AnimeSeries);
        db.Set<Work>().Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = parentId;
        var parentWorkId = Guid.NewGuid();
        var parentWork = new Work("Parent work", "", WorkKind.AnimeSeries);
        db.Set<Work>().Add(parentWork);
        db.Entry(parentWork).StampVersionedKey(parentWorkId, 1);
        db.Entry(parentWork).Property<Guid>("IntellectualPropertyId").CurrentValue = parentId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Independent unit", 1);
        db.Set<WorkUnit>().Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = parentWorkId;
        var groupId = Guid.NewGuid();
        var group = new WorkGroup("Independent group", 1);
        db.Set<WorkGroup>().Add(group);
        db.Entry(group).StampVersionedKey(groupId, 1);
        db.Entry(group).Property<Guid>("WorkId").CurrentValue = parentWorkId;
        await db.SaveChangesAsync();

        var propertyFiles = Substitute.For<IModuleFiles>();
        propertyFiles.DeleteScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        await Check(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
            new IntellectualPropertyCommands(module, propertyFiles),
            propertyFiles,
            FanSubFileTypes.IntellectualPropertyHeaderImages,
            FanSubFileTypes.IntellectualPropertyCovers);
        var workFiles = Substitute.For<IModuleFiles>();
        workFiles.DeleteScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        await Check(
            CatalogLinkOwnerScope.Work,
            workId,
            new WorkCommands(module, workFiles),
            workFiles,
            FanSubFileTypes.WorkCovers);
        await Check(CatalogLinkOwnerScope.WorkUnit, unitId, new WorkUnitCommands(module, Substitute.For<IModuleFiles>()));
        await Check(CatalogLinkOwnerScope.WorkGroup, groupId, new WorkGroupCommands(module, Substitute.For<IModuleFiles>()));
        return;

        async Task Check<TDraft>(
            CatalogLinkOwnerScope scope,
            Guid ownerId,
            IVersionedCommands<TDraft> owners,
            IModuleFiles? files = null,
            params string[] fileTypes)
        {
            var links = new FanSubCatalogLinkCommands(module);
            var draft = new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Reference", "https://example.org/");
            var active = Assert.IsType<VersionedSaveResult.Saved>(await links.Create(scope, ownerId, draft)).Id;
            Assert.IsType<VersionedSaveResult.Saved>(
                await links.Update(active.Key, 1, scope, ownerId, draft with { Label = "Updated" }));
            var deleted = Assert.IsType<VersionedSaveResult.Saved>(await links.Create(scope, ownerId, draft)).Id;
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await links.Delete(deleted.Key, 1));

            Assert.True(await owners.Delete(ownerId));
            await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                Assert.Equal(HardDeleteResult.Rejected, await owners.HardDelete(ownerId));
                Assert.Same(transaction, db.Database.CurrentTransaction);
                await transaction.CommitAsync();
            }
            Assert.True(await owners.Restore(ownerId));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await links.Delete(active.Key, 2));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await links.HardDelete(active.Key, 2));

            var later = new CatalogLink(CatalogLinkKind.ExternalReference, "Later", "https://example.org/");
            db.Set<CatalogLink>().Add(later);
            db.Entry(later).StampVersionedKey(deleted.Key, 2);
            db.Entry(later).Property<int>("OwnerScope").CurrentValue = (int)CatalogLinkOwnerScope.IntellectualProperty;
            db.Entry(later).Property<Guid>("OwnerId").CurrentValue = parentId;
            await db.SaveChangesAsync();
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await links.Delete(deleted.Key, 2));
            Assert.True(await owners.Delete(ownerId));
            Assert.Equal(HardDeleteResult.Rejected, await owners.HardDelete(ownerId));
            Assert.True(await owners.Restore(ownerId));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await links.HardDelete(deleted.Key, 2));
            Assert.True(await owners.Delete(ownerId));
            Assert.Equal(HardDeleteResult.Deleted, await owners.HardDelete(ownerId));
            if (files is not null)
            {
                foreach (var fileType in fileTypes)
                {
                    await files.Received(1).DeleteScoped(fileType, ownerId, Arg.Any<CancellationToken>());
                }
            }
        }
    }

    private static async Task ExerciseCatalogLinks(IFanSubContext module)
    {
        var context = module.Context;
        var core = Assert.IsAssignableFrom<AbstractCoreContext>(context);
        var rawTable = core.FindRawTable("FanSubCatalogLinks")
            .Match(() => throw new InvalidOperationException("Raw catalog-link table missing."), value => value);
        Assert.False(core.IsReadOnly(rawTable));
        Assert.Equal(
            ["Key", "Kind", "Label", "OwnerId", "OwnerScope", "Url", "Version"],
            rawTable.Columns.Select(column => column.Name).OrderBy(name => name).ToArray());
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Link property", "");
        context.Set<IntellectualProperty>().Add(property);
        context.Entry(property).StampVersionedKey(propertyId, 1);

        var secondPropertyId = Guid.NewGuid();
        var secondProperty = new IntellectualProperty("Other property", "");
        context.Set<IntellectualProperty>().Add(secondProperty);
        context.Entry(secondProperty).StampVersionedKey(secondPropertyId, 1);

        var workId = Guid.NewGuid();
        var work = new Work("Link work", "", WorkKind.AnimeSeries);
        context.Set<Work>().Add(work);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;

        var workUnitId = Guid.NewGuid();
        var unit = new WorkUnit("Link unit", 1);
        context.Set<WorkUnit>().Add(unit);
        context.Entry(unit).StampVersionedKey(workUnitId, 1);
        context.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var groupId = Guid.NewGuid();
        var group = new WorkGroup("Link group", 1);
        context.Set<WorkGroup>().Add(group);
        context.Entry(group).StampVersionedKey(groupId, 1);
        context.Entry(group).Property<Guid>("WorkId").CurrentValue = workId;
        var filmId = Guid.NewGuid();
        var film = new Work("Film", "", WorkKind.AnimeFilm);
        context.Set<Work>().Add(film);
        context.Entry(film).StampVersionedKey(filmId, 1);
        context.Entry(film).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var filmGroupId = Guid.NewGuid();
        var filmGroup = new WorkGroup("Unexpected group", 1);
        context.Set<WorkGroup>().Add(filmGroup);
        context.Entry(filmGroup).StampVersionedKey(filmGroupId, 1);
        context.Entry(filmGroup).Property<Guid>("WorkId").CurrentValue = filmId;
        await context.SaveChangesAsync();

        Assert.Equal(0, (int)CatalogLinkOwnerScope.IntellectualProperty);
        Assert.Equal(1, (int)CatalogLinkOwnerScope.Work);
        Assert.Equal(2, (int)CatalogLinkOwnerScope.WorkUnit);
        Assert.Equal(0, (int)CatalogLinkKind.ExternalReference);
        Assert.Equal(1, (int)CatalogLinkKind.Purchase);

        var commands = new FanSubCatalogLinkCommands(module);
        var queries = new FanSubCatalogLinkQueries(module);
        var draft = new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Official site", "https://example.org/catalog");
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, Guid.NewGuid(), draft));
        Assert.False(await module.IsVisibleCatalogLinkOwner(CatalogLinkOwnerScope.WorkGroup, filmGroupId));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.WorkGroup, filmGroupId, draft));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
                draft with { Url = "javascript:alert(1)" }));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
                draft with { Url = "https://user:pass@example.org/item" }));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
                draft with { Url = "https://example.org/a b" }));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
                draft with { Kind = (CatalogLinkKind)55 }));
        foreach (var invalid in new[]
                 {
                     draft with { Label = null! },
                     draft with { Url = null! },
                     draft with { Label = " " },
                     draft with { Label = new string('x', CatalogLink.MaxLabelLength + 1) },
                     draft with { Url = "https://example.org/" + new string('x', CatalogLink.MaxUrlLength) }
                 })
        {
            Assert.IsType<VersionedSaveResult.Rejected>(
                await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId, invalid));
        }
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create((CatalogLinkOwnerScope)99, propertyId, draft));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, Guid.Empty, draft));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId, null!));
        Assert.IsType<VersionedSaveResult.NotFound>(
            await commands.Update(Guid.NewGuid(), 1, CatalogLinkOwnerScope.IntellectualProperty, propertyId, draft));

        var created = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId, draft)).Id;
        var workLink = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(CatalogLinkOwnerScope.Work, workId,
                new CatalogLinkDraft(CatalogLinkKind.Purchase, "Buy", "http://example.org/buy"))).Id;
        var unitLink = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(CatalogLinkOwnerScope.WorkUnit, workUnitId,
                new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Episode guide", "https://example.org/guide"))).Id;
        var groupLink = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(CatalogLinkOwnerScope.WorkGroup, groupId,
                new CatalogLinkDraft(CatalogLinkKind.Purchase, "Buy volume", "https://example.org/volume"))).Id;
        Assert.Equal(CatalogLinkOwnerScope.Work, Required(await queries.Find(workLink.Key)).OwnerScope);
        Assert.Equal(CatalogLinkOwnerScope.WorkUnit, Required(await queries.Find(unitLink.Key)).OwnerScope);
        Assert.Equal(CatalogLinkOwnerScope.WorkGroup, Required(await queries.Find(groupLink.Key)).OwnerScope);

        var updated = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Update(created.Key, 1, CatalogLinkOwnerScope.IntellectualProperty, propertyId,
                draft with { Label = "Updated official site" }));
        Assert.Equal(2, updated.Id.Version);
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await commands.Update(created.Key, 1, CatalogLinkOwnerScope.IntellectualProperty, propertyId, draft));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Update(created.Key, 2, CatalogLinkOwnerScope.IntellectualProperty, secondPropertyId, draft));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Update(created.Key, 2, CatalogLinkOwnerScope.Work, propertyId, draft));
        Assert.Equal(CatalogLinkLifecycleResult.NotFound, await commands.Delete(Guid.NewGuid(), 1));
        Assert.Equal(CatalogLinkLifecycleResult.NotFound, await commands.Restore(created.Key, 2));
        Assert.Equal(CatalogLinkLifecycleResult.NotFound, await commands.HardDelete(created.Key, 2));

        var result = await queries.List(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
            new ListRequest(new Flipper(1, 10), None, None));
        var listing = Assert.Single(result.Results.GetOrElse([]));
        Assert.Equal(created.Key, listing.Id);
        Assert.Equal("Updated official site", listing.Label);
        Assert.Equal(propertyId, listing.OwnerId);
        Assert.Equal(2, listing.Version);

        if (module.Context.Database.IsNpgsql())
        {
            await using var weak = await module.Context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => queries.Find(created.Key));
            await Assert.ThrowsAsync<InvalidOperationException>(() => queries.List(
                CatalogLinkOwnerScope.IntellectualProperty,
                propertyId,
                new ListRequest(new Flipper(1, 10), None, None)));
            await weak.RollbackAsync();
        }

        await ExerciseFilteredLinks(module, propertyId, secondPropertyId);

        var localeStore = Assert.IsAssignableFrom<IContentLocaleStore>(context);
        localeStore.ContentLocaleSpecified = true;
        localeStore.SelectedContentLocale = Some("en-US");
        var localeLink = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
                draft with { Label = "Locale scoped link" })).Id;
        Assert.True((await localeStore.FindContentLocale(nameof(CatalogLink), localeLink.Key, default)).IsNone());
        localeStore.ContentLocaleSpecified = false;
        localeStore.SelectedContentLocale = None;

        var restrictionContext = Assert.IsAssignableFrom<IContentRestrictionContext>(context);
        restrictionContext.HiddenContentIds = context.Database.IsSqlite()
            ? await context.InheritContentRestrictions([propertyId])
            : [propertyId];
        Assert.True((await queries.Find(created.Key)).IsNone());
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(CatalogLinkOwnerScope.IntellectualProperty, propertyId, draft));
        Assert.Empty((await queries.List(CatalogLinkOwnerScope.WorkUnit, workUnitId,
            new ListRequest(new Flipper(1, 10), None, None))).Results.GetOrElse([]));
        Assert.True((await queries.Find(groupLink.Key)).IsNone());
        restrictionContext.HiddenContentIds = [];
        restrictionContext.HiddenContentIds = [groupId];
        Assert.True((await queries.Find(groupLink.Key)).IsNone());
        restrictionContext.HiddenContentIds = [];

        var localeContext = Assert.IsAssignableFrom<IContentLocaleContext>(context);
        localeContext.HiddenLocaleContentKeys = [$"{nameof(IntellectualProperty)}:{propertyId:D}"];
        Assert.True((await queries.Find(created.Key)).IsNone());
        Assert.Empty((await queries.List(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
            new ListRequest(new Flipper(1, 10), None, None))).Results.GetOrElse([]));
        Assert.True((await queries.Find(groupLink.Key)).IsNone());
        localeContext.HiddenLocaleContentKeys = [];
        localeContext.HiddenLocaleContentKeys = [$"{nameof(WorkGroup)}:{groupId:D}"];
        Assert.True((await queries.Find(groupLink.Key)).IsNone());
        localeContext.HiddenLocaleContentKeys = [];

        Assert.Contains(await new FanSubAuditLabelSource(module).LabelsAsync([created.Key]),
            label => label.Id == created.Key && label.Label == "Updated official site (ExternalReference)");
        var auditEntry = await context.Set<AuditLogEntry>()
            .Where(item => item.EntityName == nameof(CatalogLink))
            .FirstAsync();
        Assert.Equal(AuditAt.UtcTicks, auditEntry.Timestamp.UtcTicks);
        Assert.Equal(TimeSpan.Zero, auditEntry.Timestamp.Offset);

        await ExerciseLifecycleOwnerVisibility(module, propertyId, workId, workUnitId);

        Assert.Equal(0, listing.LifecycleToken);
        Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.DeleteObserved(created.Key, 2, listing.LifecycleToken));
        Assert.True((await queries.Find(created.Key)).IsNone());
        var deleted = await queries.List(CatalogLinkOwnerScope.IntellectualProperty, propertyId,
            new ListRequest(new Flipper(1, 10), None, None), DeletionState.Deleted);
        var deletedLink = Assert.Single(deleted.Results.GetOrElse([]));
        Assert.True(deletedLink.IsDeleted);
        Assert.Equal(1, deletedLink.LifecycleToken);
        Assert.Equal(CatalogLinkLifecycleResult.VersionConflict, await commands.Restore(created.Key, 1));
        Assert.Equal(CatalogLinkLifecycleResult.VersionConflict,
            await commands.RestoreObserved(created.Key, 2, listing.LifecycleToken));
        Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.RestoreObserved(created.Key, 2, 1));
        var restoredLink = Required(await queries.Find(created.Key));
        Assert.Equal(2, restoredLink.LifecycleToken);
        Assert.Equal(CatalogLinkLifecycleResult.VersionConflict,
            await commands.DeleteObserved(created.Key, 2, listing.LifecycleToken));
        Assert.Equal(CatalogLinkLifecycleResult.Applied,
            await commands.DeleteObserved(created.Key, 2, restoredLink.LifecycleToken));
        var latestDeletedLink = Assert.Single((await queries.List(
            CatalogLinkOwnerScope.IntellectualProperty, propertyId,
            new ListRequest(new Flipper(1, 10), None, None), DeletionState.Deleted)).Results.GetOrElse([]));
        Assert.Equal(3, latestDeletedLink.LifecycleToken);
        Assert.Equal(CatalogLinkLifecycleResult.VersionConflict,
            await commands.HardDeleteObserved(created.Key, 2, 1));
        Assert.Equal(CatalogLinkLifecycleResult.Applied,
            await commands.HardDeleteObserved(created.Key, 2, latestDeletedLink.LifecycleToken));
        Assert.True((await queries.Find(created.Key)).IsNone());
        Assert.Equal(1, await context.MarkSoftDeletedAsync(module.IntellectualProperties.OfKey(propertyId)));
        await context.SaveChangesAsync();
        Assert.True((await queries.Find(workLink.Key)).IsNone());
        Assert.Empty((await queries.List(CatalogLinkOwnerScope.WorkUnit, workUnitId,
            new ListRequest(new Flipper(1, 10), None, None))).Results.GetOrElse([]));
    }

    private static async Task ExerciseFilteredLinks(IFanSubContext module, Guid ownerId, Guid otherOwnerId)
    {
        var commands = new FanSubCatalogLinkCommands(module);
        var queries = new FanSubCatalogLinkQueries(module);
        async Task<Guid> Add(Guid owner, CatalogLinkKind kind, string label, string url) =>
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(
                CatalogLinkOwnerScope.IntellectualProperty, owner, new CatalogLinkDraft(kind, label, url))).Id.Key;

        var first = await Add(ownerId, CatalogLinkKind.Purchase, "Alpha MATCH", "https://example.org/a");
        var second = await Add(ownerId, CatalogLinkKind.Purchase, "Zulu", "https://example.org/match");
        var differentKind = await Add(ownerId, CatalogLinkKind.ExternalReference, "Match reference", "https://example.org/b");
        var other = await Add(otherOwnerId, CatalogLinkKind.Purchase, "Match other owner", "https://example.org/c");
        var oldMatch = await Add(ownerId, CatalogLinkKind.Purchase, "Match old version", "https://example.org/old");
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Update(
            oldMatch, 1, CatalogLinkOwnerScope.IntellectualProperty, ownerId,
            new CatalogLinkDraft(CatalogLinkKind.Purchase, "Changed", "https://example.org/changed")));
        var request = new ListRequest(new Flipper(2, 1), FunctionalExtensions.Some(" MATCH "), FunctionalExtensions.None);
        var page = await queries.List(CatalogLinkOwnerScope.IntellectualProperty, ownerId, request,
            kind: CatalogLinkKind.Purchase);
        Assert.Equal(2, page.Total);
        Assert.Equal(second, Assert.Single(page.Results.GetOrElse([])).Id);
        Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.Delete(first, 1));
        var deleted = await queries.List(CatalogLinkOwnerScope.IntellectualProperty, ownerId,
            new ListRequest(new Flipper(1, 10), FunctionalExtensions.Some("match"), FunctionalExtensions.None),
            DeletionState.Deleted, kind: CatalogLinkKind.Purchase);
        Assert.Equal(first, Assert.Single(deleted.Results.GetOrElse([])).Id);
        Assert.Empty((await queries.List(CatalogLinkOwnerScope.IntellectualProperty, ownerId,
            new ListRequest(new Flipper(1, 10), FunctionalExtensions.Some("match"), FunctionalExtensions.None),
            DeletionState.Deleted, kind: CatalogLinkKind.ExternalReference)).Results.GetOrElse([]));

        var restrictions = Assert.IsAssignableFrom<IContentRestrictionContext>(module.Context);
        restrictions.HiddenContentIds = [ownerId];
        Assert.Empty((await queries.List(CatalogLinkOwnerScope.IntellectualProperty, ownerId, request,
            kind: CatalogLinkKind.Purchase)).Results.GetOrElse([]));
        restrictions.HiddenContentIds = [];
        Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.HardDelete(first, 1));
        Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.Delete(oldMatch, 2));
        Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.HardDelete(oldMatch, 2));
        foreach (var id in new[] { second, differentKind, other })
        {
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.Delete(id, 1));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.HardDelete(id, 1));
        }
    }

    private static async Task ExerciseLifecycleOwnerVisibility(
        IFanSubContext module, Guid propertyId, Guid workId, Guid workUnitId)
    {
        var context = module.Context;
        var commands = new FanSubCatalogLinkCommands(module);
        var owners = new[]
        {
            (CatalogLinkOwnerScope.IntellectualProperty, propertyId),
            (CatalogLinkOwnerScope.Work, workId),
            (CatalogLinkOwnerScope.WorkUnit, workUnitId)
        };
        var links = new List<(Guid Active, Guid Deleted)>();
        var draft = new CatalogLinkDraft(CatalogLinkKind.ExternalReference, "Lifecycle", "https://example.org/");
        foreach (var (ownerScope, ownerId) in owners)
        {
            var active = Assert.IsType<VersionedSaveResult.Saved>(
                await commands.Create(ownerScope, ownerId, draft)).Id.Key;
            var deleted = Assert.IsType<VersionedSaveResult.Saved>(
                await commands.Create(ownerScope, ownerId, draft)).Id.Key;
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.Delete(deleted, 1));
            links.Add((active, deleted));
        }

        async Task AssertBlocked()
        {
            foreach (var (active, deleted) in links)
            {
                Assert.Equal(CatalogLinkLifecycleResult.NotFound, await commands.Delete(active, 1));
                Assert.Equal(CatalogLinkLifecycleResult.NotFound, await commands.Restore(deleted, 1));
                Assert.Equal(CatalogLinkLifecycleResult.NotFound, await commands.HardDelete(deleted, 1));
                Assert.Equal(CatalogLinkLifecycleResult.NotFound, await commands.Delete(active, 2));
            }
        }

        var restrictions = Assert.IsAssignableFrom<IContentRestrictionContext>(context);
        restrictions.HiddenContentIds = [propertyId];
        await AssertBlocked();
        restrictions.HiddenContentIds = [];

        var locales = Assert.IsAssignableFrom<IContentLocaleContext>(context);
        locales.HiddenLocaleContentKeys = [$"{nameof(IntellectualProperty)}:{propertyId:D}"];
        await AssertBlocked();
        locales.HiddenLocaleContentKeys = [];

        Assert.Equal(1, await context.MarkSoftDeletedAsync(module.IntellectualProperties.OfKey(propertyId)));
        await context.SaveChangesAsync();
        await AssertBlocked();
        Assert.Equal(1, await context.MarkRestoredAsync(module.IntellectualProperties.OfKey(propertyId)));
        await context.SaveChangesAsync();

        foreach (var (active, deleted) in links)
        {
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.Delete(active, 1));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.HardDelete(active, 1));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.Restore(deleted, 1));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.Delete(deleted, 1));
            Assert.Equal(CatalogLinkLifecycleResult.Applied, await commands.HardDelete(deleted, 1));
        }
    }

    private static CatalogLinkListing Required(Option<CatalogLinkListing> listing) =>
        listing.Match(() => throw new InvalidOperationException("Catalog link not found."), value => value);
}
