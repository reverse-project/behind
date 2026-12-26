using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NSubstitute;

namespace Behind.Tests.FanSub;

public sealed class FanSubReleaseDeliveryPersistenceTests
{
    [Fact]
    public async Task RestoreObservedEndpointPassesTheLifecycleObservationToCommands()
    {
        var releaseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var request = new RestoreReleaseDeliveryObservedRequest(3, 4, 5);
        var commands = Substitute.For<IFanSubReleaseDeliveryCommands>();
        commands.RestoreObserved(releaseId, 3, itemId, 4, 5, Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(itemId, 4)));
        var http = new DefaultHttpContext();

        var response = await FanSubReleaseDeliveryEndpoints.RestoreObserved(
            releaseId, itemId, request, http, commands);

        Assert.Equal(204, Assert.IsAssignableFrom<IStatusCodeHttpResult>(response).StatusCode);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        await commands.Received(1).RestoreObserved(
            releaseId, 3, itemId, 4, 5, http.RequestAborted);
    }

    [Fact]
    public async Task SqliteObservedDeliveryRestoreRequiresLatestLifecycleToken()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-release-delivery-restore-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;

        var ids = await Seed(options);
        await using var module = new WebContextSqlite(options, WebToolsModules.Catalog);
        var commands = new ReleaseDeliveryCommands(
            module,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var editor = Guid.NewGuid();
        foreach (var name in new[] { "", ".", "..", "dir/file.srt", "dir\\file.srt", "bad\nname.srt",
                     new string('x', ReleaseDeliveryItem.MaxNameLength + 1) })
        {
            Assert.IsType<VersionedSaveResult.Rejected>(await commands.AddFile(
                ids.ReleaseId, 1, editor, editor, name, [1], 10));
        }
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.AddFile(
            ids.ReleaseId, 1, editor, editor, "empty.srt", [], 10));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.AddFile(
            ids.ReleaseId, 1, editor, editor, "upload.srt", [1], 0));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.AddLink(
            ids.ReleaseId, 1, editor, editor, "link", new string('x', ReleaseDeliveryItem.MaxAddressLength + 1)));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.AddLink(
            ids.ReleaseId, 1, Guid.Empty, editor, "link", "https://example.org"));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.AddLink(
            ids.ReleaseId, 1, editor, Guid.Empty, "link", "https://example.org"));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.AddLink(
            ids.ReleaseId, 1, editor, editor, "link", "https://example.org"));
        var itemKey = $"{ids.ItemId}:1";
        var initialToken = await module.LifecycleTokenAsync(
            nameof(ReleaseDeliveryItem), itemKey, CancellationToken.None);

        Assert.IsType<VersionedSaveResult.Rejected>(await commands.DeleteObserved(
            Guid.Empty, 1, ids.ItemId, 1, initialToken));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.DeleteObserved(
            Guid.NewGuid(), 1, ids.ItemId, 1, initialToken));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.DeleteObserved(
            ids.ReleaseId, 2, ids.ItemId, 1, initialToken));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.DeleteObserved(
            ids.ReleaseId, 1, Guid.NewGuid(), 1, initialToken));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.DeleteObserved(
            ids.ReleaseId, 1, ids.ItemId, 2, initialToken));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.RestoreObserved(
            ids.ReleaseId, 1, ids.ItemId, 1, initialToken));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteObserved(
            ids.ReleaseId, 1, ids.ItemId, 1, initialToken));
        var deletedToken = await module.LifecycleTokenAsync(
            nameof(ReleaseDeliveryItem), itemKey, CancellationToken.None);
        Assert.NotEqual(initialToken, deletedToken);

        Assert.Equal(HardDeleteResult.NotFound,
            await commands.HardDeleteItemObserved(Guid.Empty, ids.ItemId, 1, deletedToken));
        Assert.Equal(HardDeleteResult.NotFound,
            await commands.HardDeleteItemObserved(ids.ReleaseId, Guid.NewGuid(), 1, deletedToken));
        Assert.Equal(HardDeleteResult.Rejected,
            await commands.HardDeleteItemObserved(ids.ReleaseId, ids.ItemId, 2, deletedToken));
        Assert.Equal(HardDeleteResult.Rejected,
            await commands.HardDeleteItemObserved(ids.ReleaseId, ids.ItemId, 1, initialToken));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.RestoreObserved(
            ids.ReleaseId, 0, ids.ItemId, 1, deletedToken));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.RestoreObserved(
            Guid.NewGuid(), 1, ids.ItemId, 1, deletedToken));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.RestoreObserved(
            ids.ReleaseId, 2, ids.ItemId, 1, deletedToken));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.RestoreObserved(
            ids.ReleaseId, 1, ids.ItemId, 2, deletedToken));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.RestoreObserved(
            ids.ReleaseId, 1, ids.ItemId, 1, initialToken));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.RestoreObserved(
            ids.ReleaseId, 1, ids.ItemId, 1, deletedToken));
        Assert.True(await ((IFanSubContext)module).ReleaseDeliveryItems.AsNoTracking().AnyAsync(row =>
            EF.Property<Guid>(row, VersionedColumns.Key) == ids.ItemId));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.DeleteObserved(
            ids.ReleaseId, 1, ids.ItemId, 1, deletedToken));
    }

    [Fact]
    public async Task SqliteObservedDeliveryDeleteRacingReleaseEditRejectsStaleDelete()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-release-delivery-race-{Guid.NewGuid():N}",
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
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;

        var ids = await Seed(options);
        await using var editing = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var editTransaction =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(await new ReleaseCommands(editing, Substitute.For<IModuleFiles>(), Substitute.For<IModuleNotifications>())
            .Update(ids.ReleaseId, 1, new ReleaseDraft(ids.UnitId, "en-US", "Edited during delete")));

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => new ReleaseDeliveryCommands(
                    deleting,
                    Substitute.For<IModuleFiles>(),
                    Substitute.For<IFanSubTeamMemberAccountLinkQueries>())
                .DeleteObserved(ids.ReleaseId, 1, ids.ItemId, 1, 0));
        var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
        Assert.NotNull(sqliteException);
        Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
        await editTransaction.CommitAsync();

        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        await VerifyEditedReleaseAndStaleDelete(verify, ids);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresObservedDeliveryDeleteRacingReleaseEditRejectsStaleDelete()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = PostgresTestContainer.Builder(image)
            .WithLabel("behind.test", "fansub-delivery-race")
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
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using (var module = new FanSubContextPostgres(moduleOptions))
        {
            await module.Database.MigrateAsync();
        }
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;

        var ids = await Seed(options);
        await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var editing = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var deletion =
            await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(await new ReleaseDeliveryCommands(
                deleting,
                Substitute.For<IModuleFiles>(),
                Substitute.For<IFanSubTeamMemberAccountLinkQueries>())
            .DeleteObserved(ids.ReleaseId, 1, ids.ItemId, 1, 0));
        await using var edit =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(await new ReleaseCommands(editing, Substitute.For<IModuleFiles>(), Substitute.For<IModuleNotifications>())
            .Update(ids.ReleaseId, 1, new ReleaseDraft(ids.UnitId, "en-US", "Edited during delete")));
        await edit.CommitAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => deletion.CommitAsync());
        Assert.Equal(PostgresErrorCodes.SerializationFailure, exception.SqlState);

        await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
        await VerifyEditedReleaseAndStaleDelete(verify, ids);
    }

    private static async Task<(Guid ReleaseId, Guid UnitId, Guid ItemId)> Seed(
        DbContextOptions<WebContextSqlite> options)
    {
        await using var seed = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(seed);
        return await SeedPagesAndDelivery(seed);
    }

    private static async Task<(Guid ReleaseId, Guid UnitId, Guid ItemId)> Seed(
        DbContextOptions<WebContextPostgres> options)
    {
        await using var seed = new WebContextPostgres(options, WebToolsModules.Catalog);
        return await SeedPagesAndDelivery(seed);
    }

    private static async Task<(Guid ReleaseId, Guid UnitId, Guid ItemId)> SeedPagesAndDelivery(
        IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Delivery race property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Delivery race work", "", WorkKind.AnimeSeries);
        db.Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Delivery race unit", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var releaseId = Guid.NewGuid();
        var release = new Release("en-US", ReleaseStatus.Draft, "");
        db.Add(release);
        db.Entry(release).StampVersionedKey(releaseId, 1);
        db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        var itemId = Guid.NewGuid();
        var item = new ReleaseDeliveryItem(
            ReleaseDeliveryKind.WebLink, "Subtitles", null, "https://example.org/subtitles");
        db.Add(item);
        db.Entry(item).StampVersionedKey(itemId, 1);
        db.Entry(item).Property<Guid>("ReleaseId").CurrentValue = releaseId;
        db.Entry(item).Property<long>("ReleaseVersion").CurrentValue = 1;
        await db.SaveChangesAsync();
        return (releaseId, unitId, itemId);
    }

    private static async Task VerifyEditedReleaseAndStaleDelete(
        IFanSubContext module, (Guid ReleaseId, Guid UnitId, Guid ItemId) ids)
    {
        var releaseVersion = await module.Releases.AsNoTracking()
            .Where(row => EF.Property<Guid>(row, VersionedColumns.Key) == ids.ReleaseId)
            .Select(row => EF.Property<long>(row, VersionedColumns.Version))
            .MaxAsync();
        Assert.Equal(2, releaseVersion);
        Assert.True(await module.ReleaseDeliveryItems.AsNoTracking().AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == ids.ReleaseId
            && EF.Property<long>(row, "ReleaseVersion") == 2
            && row.Name == "Subtitles"
            && row.Address == "https://example.org/subtitles"));

        Assert.IsType<VersionedSaveResult.VersionConflict>(await new ReleaseDeliveryCommands(
                module,
                Substitute.For<IModuleFiles>(),
                Substitute.For<IFanSubTeamMemberAccountLinkQueries>())
            .DeleteObserved(ids.ReleaseId, 1, ids.ItemId, 1, 0));
    }
}
