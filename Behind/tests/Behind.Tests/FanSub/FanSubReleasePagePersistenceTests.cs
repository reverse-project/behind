using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Contact.Database.Postgres;
using Behind.Contact.WebApi;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Forum.Database.Postgres;
using Behind.Forum.WebApi;
using Behind.Quotes.Database.Postgres;
using Behind.Quotes.WebApi;
using Behind.Sport.Database.Postgres;
using Behind.Sport.WebApi;
using Behind.Tests.Helpers;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NSubstitute;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubReleasePagePersistenceTests
{
    [Fact]
    public async Task DraftContentLocaleInheritsFromItsIntellectualProperty()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var propertyId = await context.Set<IntellectualProperty>()
            .Select(property => EF.Property<Guid>(property, "Key"))
            .SingleAsync();
        var locales = Assert.IsAssignableFrom<IContentLocaleStore>(context);
        await locales.StageContentLocale(
            nameof(IntellectualProperty),
            propertyId,
            Some("hu-HU"),
            CancellationToken.None);
        await context.SaveChangesAsync();

        Assert.Equal(
            Some<Option<string>>(Some("hu-HU")),
            await new FanSubReleasePageQueries(context).FindDraftContentLocale(ids.ReleaseId, 1));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresDraftContentLocaleInheritsFromItsIntellectualProperty()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "fansub-page-locale").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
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
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        var ids = await SeedPages(context);
        var propertyId = await context.Set<IntellectualProperty>()
            .Select(property => EF.Property<Guid>(property, "Key"))
            .SingleAsync();
        var locales = Assert.IsAssignableFrom<IContentLocaleStore>(context);
        await locales.StageContentLocale(
            nameof(IntellectualProperty),
            propertyId,
            Some("hu-HU"),
            CancellationToken.None);
        await context.SaveChangesAsync();

        Assert.Equal(
            Some<Option<string>>(Some("hu-HU")),
            await new FanSubReleasePageQueries(context).FindDraftContentLocale(ids.ReleaseId, 1));
    }

    [Fact]
    public async Task HardDeleteRejectsSubmittedPageVersions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var pageFiles = Substitute.For<IModuleFiles>();
        pageFiles.GetScoped(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        pageFiles.DeleteScopedFile(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(true);
        var commands = new ReleasePageCommands(
            context,
            pageFiles,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var queries = new FanSubReleasePageQueries(context);
        var active = Assert.Single(
            (await queries.ListDraft(ids.ReleaseId, 1)).GetOrElse([]),
            page => page.Id == ids.PageIds[0]);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteDraftPageObserved(
            ids.ReleaseId, 1, active.Id, active.Version, active.LifecycleToken));
        var deleted = Assert.Single((await queries.ListDraft(
            ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));

        var submission = new FanSubReleaseSubmission(Guid.NewGuid(), FanSubReleaseSubmissionStatus.Pending);
        context.Add(submission);
        context.Entry(submission).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(submission).Property<Guid>("ReleaseId").CurrentValue = ids.ReleaseId;
        context.Entry(submission).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(submission).Property<Guid>("SubmitterTeamId").CurrentValue = Guid.NewGuid();
        await context.SaveChangesAsync();

        Assert.Equal(HardDeleteResult.Rejected, await commands.HardDeletePageObserved(
            ids.ReleaseId, 1, deleted.Id, deleted.Version, deleted.LifecycleToken));
        await pageFiles.DidNotReceive().DeleteScopedFile(
            FanSubFileTypes.ReleasePages,
            ids.ReleaseId,
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HardDeleteRejectsPageWhenItsOwnerChainIsHidden()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var ids = await SeedPages(context);
        var pageFiles = Substitute.For<IModuleFiles>();
        pageFiles.GetScoped(
                FanSubFileTypes.ReleasePages,
                ids.ReleaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        var commands = new ReleasePageCommands(
            context,
            pageFiles,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var queries = new FanSubReleasePageQueries(context);
        var active = Assert.Single(
            (await queries.ListDraft(ids.ReleaseId, 1)).GetOrElse([]),
            page => page.Id == ids.PageIds[0]);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.DeleteDraftPageObserved(
            ids.ReleaseId, 1, active.Id, active.Version, active.LifecycleToken));
        var deleted = Assert.Single((await queries.ListDraft(
            ids.ReleaseId, 1, state: DeletionState.Deleted)).GetOrElse([]));

        var propertyId = await context.Set<IntellectualProperty>()
            .Select(property => EF.Property<Guid>(property, "Key"))
            .SingleAsync();
        var ownerCommands = new IntellectualPropertyCommands(context, Substitute.For<IModuleFiles>());
        Assert.Equal(
            Behind.Common.Database.VersionedLifecycleResult.Applied,
            await ownerCommands.DeleteObserved(propertyId, 1, 0));

        Assert.Equal(HardDeleteResult.NotFound, await commands.HardDeletePageObserved(
            ids.ReleaseId, 1, deleted.Id, deleted.Version, deleted.LifecycleToken));
        await pageFiles.DidNotReceive().DeleteScopedFile(
            FanSubFileTypes.ReleasePages,
            ids.ReleaseId,
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SqliteObservedDeleteRacingReorderRejectsStaleDelete()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-release-page-race-{Guid.NewGuid():N}",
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

        (Guid ReleaseId, Guid[] PageIds) ids;
        await using (var seed = new WebContextSqlite(options, WebToolsModules.Catalog))
        {
            TestDbContextFactory.InitializeSchema(seed);
            ids = await SeedPages(seed);
        }

        await using var editing = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var editTransaction =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var pages = await DraftPages(editing, ids.ReleaseId);
        Assert.IsType<VersionedSaveResult.Saved>(await Commands(editing, ids.ReleaseId).Reorder(
            ids.ReleaseId,
            1,
            pages.Reverse().Select(page => new ReleasePageOrderItem(page.Id, page.Version)).ToArray()));

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => Commands(deleting, ids.ReleaseId).DeleteDraftPageObserved(
                ids.ReleaseId, 1, ids.PageIds[0], 1, 0));
        var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
        Assert.NotNull(sqliteException);
        Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
        await editTransaction.CommitAsync();

        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        var current = await DraftPages(verify, ids.ReleaseId);
        var editedPage = Assert.Single(current, page => page.Id == ids.PageIds[0]);
        Assert.Equal(2, editedPage.Version);
        Assert.Equal(1, editedPage.Position);
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await Commands(verify, ids.ReleaseId).DeleteDraftPageObserved(
                ids.ReleaseId, 1, editedPage.Id, 1, 0));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresObservedDeleteRacingReorderRejectsStaleDelete()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "fansub-page-race").Build();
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

        (Guid ReleaseId, Guid[] PageIds) ids;
        await using (var seed = new WebContextPostgres(options, WebToolsModules.Catalog))
        {
            ids = await SeedPages(seed);
        }

        await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var editing = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var deletion =
            await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(await Commands(deleting, ids.ReleaseId)
            .DeleteDraftPageObserved(ids.ReleaseId, 1, ids.PageIds[0], 1, 0));
        await using var edit =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        var pages = await DraftPages(editing, ids.ReleaseId);
        Assert.IsType<VersionedSaveResult.Saved>(await Commands(editing, ids.ReleaseId).Reorder(
            ids.ReleaseId,
            1,
            pages.Reverse().Select(page => new ReleasePageOrderItem(page.Id, page.Version)).ToArray()));
        await edit.CommitAsync();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => deletion.CommitAsync());
        Assert.Equal(PostgresErrorCodes.SerializationFailure, exception.SqlState);

        await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
        var current = await DraftPages(verify, ids.ReleaseId);
        var editedPage = Assert.Single(current, page => page.Id == ids.PageIds[0]);
        Assert.Equal(2, editedPage.Version);
        Assert.Equal(1, editedPage.Position);
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await Commands(verify, ids.ReleaseId).DeleteDraftPageObserved(
                ids.ReleaseId, 1, editedPage.Id, 1, 0));
    }

    private static async Task<(Guid ReleaseId, Guid[] PageIds)> SeedPages(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Page race property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Page race work", "", WorkKind.Manga);
        db.Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Page race unit", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var releaseId = Guid.NewGuid();
        var release = new Release("en-US", ReleaseStatus.Draft, "");
        db.Add(release);
        db.Entry(release).StampVersionedKey(releaseId, 1);
        db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;

        var pageIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        for (var position = 0; position < pageIds.Length; position++)
        {
            var page = new ReleasePage(Guid.NewGuid(), $"{position + 1:00}.png", position);
            db.Add(page);
            db.Entry(page).StampVersionedKey(pageIds[position], 1);
            db.Entry(page).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            db.Entry(page).Property<long>("ReleaseVersion").CurrentValue = 1;
        }
        await db.SaveChangesAsync();
        return (releaseId, pageIds);
    }

    private static async Task<IReadOnlyList<ReleasePageListing>> DraftPages(
        IFanSubContext module, Guid releaseId) =>
        (await new FanSubReleasePageQueries(module).ListDraft(releaseId, 1)).GetOrElse([]);

    private static ReleasePageCommands Commands(IFanSubContext module, Guid releaseId)
    {
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(
                FanSubFileTypes.ReleasePages,
                releaseId,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        return new ReleasePageCommands(
            module,
            files,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
    }
}
