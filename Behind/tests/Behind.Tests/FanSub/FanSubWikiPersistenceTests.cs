using Behind.Core.Database.Auditing;
using Behind.Core.Database;
using Behind.Core.Database.Postgres;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Common.WebApi;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Testcontainers.PostgreSql;

namespace Behind.Tests.FanSub;

public sealed class FanSubWikiPersistenceTests
{
    private static readonly DateTimeOffset AuditAt =
        new DateTimeOffset(2026, 12, 21, 1, 2, 3, TimeSpan.Zero).AddTicks(1234567);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqliteMigrationsUpgradeAndPreserveCatalog(bool upgrade)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<FanSubContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using var context = new FanSubContextSqlite(options);
        if (upgrade)
        {
            await context.GetService<IMigrator>().MigrateAsync("20261221055743_AddFanSubFavourites");
        }
        else
        {
            await context.Database.MigrateAsync();
        }
        var property = new IntellectualProperty("Existing", "");
        context.Set<IntellectualProperty>().Add(property);
        context.Entry(property).StampVersionedKey(Guid.NewGuid(), 1);
        await context.SaveChangesAsync();
        await context.Database.MigrateAsync();
        await context.Database.MigrateAsync();
        Assert.Equal("Existing", (await context.Set<IntellectualProperty>().SingleAsync()).Name);
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());
        Assert.Empty(await context.Set<WikiPage>().ToListAsync());
    }

    [Fact]
    public async Task SqliteWikiVersionsAndVisibility()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var conflict = new WikiVersionConflictInjector();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt)), conflict)
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        await ExerciseWiki(context, conflict);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "Integration")]
    public async Task PostgresMigrationsAndWikiVersions(bool upgrade)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "fansub-wiki").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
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
                await migration.GetService<IMigrator>().MigrateAsync("20261221055746_AddFanSubFavourites");
            }
            else
            {
                await migration.Database.MigrateAsync();
            }
            var property = new IntellectualProperty("Existing", "");
            migration.Set<IntellectualProperty>().Add(property);
            migration.Entry(property).StampVersionedKey(Guid.NewGuid(), 1);
            await migration.SaveChangesAsync();
            await migration.Database.MigrateAsync();
            await migration.Database.MigrateAsync();
            Assert.Equal("Existing", (await migration.Set<IntellectualProperty>().SingleAsync()).Name);
            Assert.Empty(await migration.Database.GetPendingMigrationsAsync());
            Assert.False(migration.Database.HasPendingModelChanges());
        }
        var conflict = new WikiVersionConflictInjector();
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), new FixedTimeProvider(AuditAt)), conflict)
            .Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        await ExerciseWiki(context, conflict);
    }

    private static async Task ExerciseWiki(IFanSubContext module, WikiVersionConflictInjector conflict)
    {
        var context = module.Context;
        var core = Assert.IsAssignableFrom<AbstractCoreContext>(context);
        var table = core.FindRawTable("FanSubWikiPages")
            .Match(() => throw new InvalidOperationException("Raw wiki table missing."), value => value);
        Assert.False(core.IsReadOnly(table));
        Assert.Equal(
            ["Body", "CoreArticleUrl", "Key", "ReferencedIntellectualPropertyId", "ReferencedWorkId", "Status", "Title", "Version"],
            table.Columns.Select(column => column.Name).OrderBy(name => name).ToArray());
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Property", "");
        context.Set<IntellectualProperty>().Add(property);
        context.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Work", "", WorkKind.AnimeSeries);
        context.Set<Work>().Add(work);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Episode", 1);
        context.Set<WorkUnit>().Add(unit);
        context.Entry(unit).StampVersionedKey(unitId, 1);
        context.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var release = new Release("en-US", ReleaseStatus.Published, "");
        context.Set<Release>().Add(release);
        context.Entry(release).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        await context.SaveChangesAsync();

        var catalog = new FanSubCatalogQueries(module);
        var propertyChoices = Assert.IsType<JsonHttpResult<WikiPropertyChoicesResponse>>(
            await FanSubWikiEndpoints.ListPropertyChoices(new DefaultHttpContext(), catalog, 1, 10, "Property"));
        Assert.Contains(propertyChoices.Value!.Items.Items, item => item.Id == propertyId && item.Name == "Property");
        var workChoices = Assert.IsType<JsonHttpResult<WikiWorkChoicesResponse>>(
            await FanSubWikiEndpoints.ListWorkChoices(new DefaultHttpContext(), catalog, 1, 10, "Work", propertyId));
        var workChoice = Assert.Single(workChoices.Value!.Items.Items);
        Assert.Equal(workId, workChoice.Id);
        Assert.Equal(propertyId, workChoice.IntellectualPropertyId);
        Assert.Equal("Property", workChoice.IntellectualPropertyName);
        var otherWorks = Assert.IsType<JsonHttpResult<WikiWorkChoicesResponse>>(
            await FanSubWikiEndpoints.ListWorkChoices(new DefaultHttpContext(), catalog, 1, 10, null, Guid.NewGuid()));
        Assert.Empty(otherWorks.Value!.Items.Items);
        var resolvedProperty = Assert.IsType<JsonHttpResult<WikiPropertyChoice>>(
            await FanSubWikiEndpoints.FindPropertyChoice(propertyId, new DefaultHttpContext(), catalog));
        Assert.Equal("Property", resolvedProperty.Value!.Name);
        var resolvedWork = Assert.IsType<JsonHttpResult<WikiWorkChoice>>(
            await FanSubWikiEndpoints.FindWorkChoice(workId, new DefaultHttpContext(), catalog));
        Assert.Equal("Work", resolvedWork.Value!.Name);
        Assert.IsType<NotFound>(
            await FanSubWikiEndpoints.FindPropertyChoice(Guid.NewGuid(), new DefaultHttpContext(), catalog));
        Assert.IsType<NotFound>(
            await FanSubWikiEndpoints.FindWorkChoice(Guid.NewGuid(), new DefaultHttpContext(), catalog));

        var commands = new FanSubWikiCommands(module);
        var queries = new FanSubWikiQueries(module);
        var apiCreated = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(
            await FanSubWikiEndpoints.Create(
                new CreateWikiPageRequest("Endpoint draft", "Endpoint body", null, null, null),
                new DefaultHttpContext(),
                commands));
        Assert.Equal(1, apiCreated.Value!.Version);
        var apiUpdated = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(
            await FanSubWikiEndpoints.Update(
                apiCreated.Value.Id,
                new UpdateWikiPageRequest("Endpoint draft", "Updated body", null, null, null, 1),
                new DefaultHttpContext(),
                commands));
        Assert.Equal(2, apiUpdated.Value!.Version);
        Assert.IsType<NotFound>(await FanSubWikiEndpoints.FindPublished(
            apiCreated.Value.Id,
            new DefaultHttpContext(),
            queries));
        var managementPage = Assert.IsType<JsonHttpResult<WikiPageResponse>>(
            await FanSubWikiEndpoints.ManageFind(
                apiCreated.Value.Id,
                new DefaultHttpContext(),
                queries));
        Assert.Equal("Updated body", managementPage.Value!.Body);
        Assert.Equal(WikiPageStatus.Draft, managementPage.Value.Status);
        var managementList = Assert.IsType<JsonHttpResult<WikiPagesResponse>>(
            await FanSubWikiEndpoints.ManageList(
                new DefaultHttpContext(),
                queries,
                Substitute.For<IAuthorizationService>(),
                1,
                20,
                "Endpoint",
                false));
        Assert.Equal(apiCreated.Value.Id, Assert.Single(managementList.Value!.Items.Items).Id);
        var hiddenDrafts = Assert.IsType<JsonHttpResult<WikiPagesResponse>>(
            await FanSubWikiEndpoints.ListPublished(
                new DefaultHttpContext(),
                queries,
                1,
                20,
                "Endpoint"));
        Assert.Empty(hiddenDrafts.Value!.Items.Items);
        var articleUrl = $"#/articles/{Guid.NewGuid():D}";
        var link = $"[Another page](#/fansub/wiki/{Guid.NewGuid():D})";
        var draft = new WikiPageDraft("First", $"Published body {link}", Some(propertyId), Some(workId), Some(articleUrl));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(draft with { CoreArticleUrl = Some("https://example.org/not-an-article") }));
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Create(draft with { WorkId = Some(Guid.NewGuid()) }));
        var created = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(draft)).Id;
        Assert.True((await queries.FindPublished(created.Key)).IsNone());
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.Publish(created.Key, 2));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Publish(created.Key, 1));
        Assert.Equal($"Published body {link}", Required(await queries.FindPublished(created.Key)).Body);
        var publicPage = Assert.IsType<JsonHttpResult<WikiPageResponse>>(
            await FanSubWikiEndpoints.FindPublished(created.Key, new DefaultHttpContext(), queries));
        Assert.Equal(created.Key, publicPage.Value!.Id);
        Assert.Equal("Published body " + link, publicPage.Value.Body);
        Assert.Equal(WikiPageStatus.Published, publicPage.Value.Status);
        var publicList = Assert.IsType<JsonHttpResult<WikiPagesResponse>>(
            await FanSubWikiEndpoints.ListPublished(new DefaultHttpContext(), queries, 1, 10, "First"));
        Assert.Equal(created.Key, Assert.Single(publicList.Value!.Items.Items).Id);
        Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Update(created.Key, 2, draft with { Title = "Second", Body = "Draft body" }));
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await commands.Update(created.Key, 2, draft));
        Assert.Equal("Draft body", Required(await queries.Find(created.Key)).Body);
        var published = Required(await queries.FindPublished(created.Key));
        Assert.Equal($"Published body {link}", published.Body);
        Assert.Equal(Some(articleUrl), published.CoreArticleUrl);
        var list = await queries.ListPublished(new ListRequest(new Flipper(1, 10), None, None));
        Assert.Equal(created.Key, Assert.Single(list.Results.GetOrElse([])).Id);
        var matches = await queries.ListPublished(new ListRequest(new Flipper(1, 10), Some("first"), None));
        Assert.Equal(created.Key, Assert.Single(matches.Results.GetOrElse([])).Id);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Publish(created.Key, 3));
        Assert.Equal("Draft body", Required(await queries.FindPublished(created.Key)).Body);
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Publish(created.Key, 4));
        Assert.Contains(await new FanSubAuditLabelSource(module).LabelsAsync([created.Key]),
            label => label.Id == created.Key && label.Label == "Second");
        var audit = await context.Set<AuditLogEntry>()
            .Where(item => item.EntityName == nameof(WikiPage)).FirstAsync();
        Assert.Equal(AuditAt.UtcTicks, audit.Timestamp.UtcTicks);
        Assert.Equal(TimeSpan.Zero, audit.Timestamp.Offset);

        var standalone = new WikiPageDraft("Standalone", "Original", None, None, None);
        var localeStore = Assert.IsAssignableFrom<IContentLocaleStore>(context);
        localeStore.ContentLocaleSpecified = true;
        localeStore.SelectedContentLocale = Some("en-US");
        var standaloneId = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(standalone)).Id.Key;
        Assert.Equal(Some("en-US"), await localeStore.FindContentLocale(nameof(WikiPage), standaloneId, default));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Publish(standaloneId, 1));
        Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Update(standaloneId, 2, standalone with { WorkId = Some(workId) }));
        localeStore.SelectedContentLocale = Some("hu-HU");
        Assert.IsType<VersionedSaveResult.Rejected>(
            await commands.Update(standaloneId, 3, standalone));
        localeStore.ContentLocaleSpecified = false;
        localeStore.SelectedContentLocale = None;
        var ageContext = Assert.IsAssignableFrom<IContentRestrictionContext>(context);
        ageContext.HiddenContentIds = context.Database.IsSqlite()
            ? await context.InheritContentRestrictions([propertyId])
            : [propertyId];
        Assert.True((await queries.FindPublished(created.Key)).IsNone());
        Assert.Equal("Original", Required(await queries.FindPublished(standaloneId)).Body);
        Assert.True((await queries.Find(standaloneId)).IsNone());
        ageContext.HiddenContentIds = [];
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Publish(standaloneId, 3));
        ageContext.HiddenContentIds = [propertyId];
        Assert.True((await queries.FindPublished(standaloneId)).IsNone());
        ageContext.HiddenContentIds = [];
        await using (var transaction = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
        {
            Assert.IsType<VersionedSaveResult.Saved>(
                await commands.Update(standaloneId, 4, standalone with { Body = "Rolled back" }));
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Publish(standaloneId, 5));
            await transaction.RollbackAsync();
        }
        context.ChangeTracker.Clear();
        Assert.Equal("Original", Required(await queries.FindPublished(standaloneId)).Body);
        var localeContext = Assert.IsAssignableFrom<IContentLocaleContext>(context);
        localeContext.IncludeAllContentLocales = false;
        localeContext.HiddenLocaleContentKeys = [$"{nameof(WikiPage)}:{created.Key:D}"];
        Assert.True((await queries.FindPublished(created.Key)).IsNone());
        localeContext.HiddenLocaleContentKeys = [];
        localeContext.IncludeAllContentLocales = true;
        var staleDelete = Assert.IsType<Conflict<VersionedConflictResponse>>(
            await FanSubWikiEndpoints.DeleteVersioned(
                created.Key,
                new WikiPageLifecycleRequest(3),
                new DefaultHttpContext(),
                commands));
        Assert.Equal(VersionedSaveResultExtensions.VersionConflictReason, staleDelete.Value!.Reason);
        Assert.Equal(
            VersionedWikiLifecycleResult.VersionConflict,
            await commands.Delete(created.Key, 3));
        Assert.Equal("Draft body", Required(await queries.Find(created.Key)).Body);
        Assert.Equal(
            VersionedWikiLifecycleResult.Applied,
            await commands.Delete(created.Key, 4));
        Assert.True((await queries.FindPublished(created.Key)).IsNone());
        var deleted = await queries.List(new ListRequest(new Flipper(1, 10), None, None), DeletionState.Deleted);
        Assert.True(Assert.Single(deleted.Results.GetOrElse([])).IsDeleted);
        Assert.Equal(
            VersionedWikiLifecycleResult.VersionConflict,
            await commands.Restore(created.Key, 3));
        Assert.Equal(
            VersionedWikiLifecycleResult.Applied,
            await commands.Restore(created.Key, 4));
        Assert.Equal("Draft body", Required(await queries.FindPublished(created.Key)).Body);
        Assert.Equal(
            VersionedWikiLifecycleResult.Applied,
            await commands.Delete(created.Key, 4));
        Assert.Equal(
            VersionedWikiLifecycleResult.VersionConflict,
            await commands.HardDelete(created.Key, 3));
        Assert.Contains((await queries.List(
            new ListRequest(new Flipper(1, 10), None, None),
            DeletionState.Deleted)).Results.GetOrElse([]),
            item => item.Id == created.Key);
        Assert.Equal(
            VersionedWikiLifecycleResult.Applied,
            await commands.HardDelete(created.Key, 4));
        Assert.True((await queries.Find(created.Key)).IsNone());
        await ExercisePublishErrors(module, conflict);
    }

    private static async Task ExercisePublishErrors(IFanSubContext module, WikiVersionConflictInjector conflict)
    {
        var context = module.Context;
        context.ChangeTracker.Clear();
        var commands = new FanSubWikiCommands(module);
        var queries = new FanSubWikiQueries(module);
        var draft = new WikiPageDraft("Conflict test", "Body", None, None, None);
        var id = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(draft)).Id.Key;

        conflict.PageId = id;
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.Publish(id, 1));
        Assert.True((await queries.FindPublished(id)).IsNone());
        Assert.Equal(1, Required(await queries.Find(id)).Version);

        var genreId = Guid.NewGuid();
        var genre = new Genre("Existing genre");
        context.Set<Genre>().Add(genre);
        context.Entry(genre).StampVersionedKey(genreId, 1);
        await context.SaveChangesAsync();
        context.Entry(genre).State = EntityState.Detached;
        var duplicate = new Genre("Duplicate genre key");
        context.Set<Genre>().Add(duplicate);
        context.Entry(duplicate).StampVersionedKey(genreId, 1);

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => commands.Publish(id, 1));
        Assert.True(UniqueConstraintViolation.Matches(
            exception, "PK_FanSubGenres", "FanSubGenres.Key, FanSubGenres.Version"));
        Assert.True((await queries.FindPublished(id)).IsNone());
        Assert.Equal(1, Required(await queries.Find(id)).Version);

        context.ChangeTracker.Clear();
        var invalid = new Genre(null!);
        context.Set<Genre>().Add(invalid);
        context.Entry(invalid).StampVersionedKey(Guid.NewGuid(), 1);
        var notNull = await Assert.ThrowsAsync<DbUpdateException>(() => commands.Publish(id, 1));
        Assert.False(UniqueConstraintViolation.Matches(
            notNull, "PK_FanSubWikiPages", "FanSubWikiPages.Key, FanSubWikiPages.Version"));
        Assert.True((await queries.FindPublished(id)).IsNone());
    }

    private sealed class WikiVersionConflictInjector : SaveChangesInterceptor
    {
        public Guid? PageId { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (PageId is not { } id)
            {
                return result;
            }

            PageId = null;
            await eventData.Context!.Database.ExecuteSqlAsync($"""
                INSERT INTO "FanSubWikiPages"
                    ("Key", "Version", "Title", "Body", "Status", "CoreArticleUrl",
                     "ReferencedIntellectualPropertyId", "ReferencedWorkId")
                SELECT "Key", "Version" + 1, "Title", "Body", "Status", "CoreArticleUrl",
                       "ReferencedIntellectualPropertyId", "ReferencedWorkId"
                FROM "FanSubWikiPages" WHERE "Key" = {id} AND "Version" = 1
                """, cancellationToken);
            return result;
        }
    }

    private static WikiPageListing Required(Option<WikiPageListing> page) =>
        page.Match(() => throw new InvalidOperationException("Wiki page not found."), value => value);

}
