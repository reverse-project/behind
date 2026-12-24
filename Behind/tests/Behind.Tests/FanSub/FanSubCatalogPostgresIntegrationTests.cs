using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Core.Database;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Auditing;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Sites.BehindDotHu.Database.Postgres;
using Behind.Sites.BehindDotHu.Tools;
using Behind.Web.Database.Postgres;
using Behind.Web.Tools;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using Npgsql;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

[Trait("Category", "Integration")]
public sealed class FanSubCatalogPostgresIntegrationTests
{
    [Fact]
    public async Task TranslationWorkUnitSearchFiltersAndPagesInSql()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "fansub-translation-search").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        var migrationOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable)).Options;
        await using (var migrations = new FanSubContextPostgres(migrationOptions))
        {
            await migrations.Database.MigrateAsync();
        }

        var statements = new List<string>();
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .LogTo(statements.Add, [RelationalEventId.CommandExecuted]).Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var firstId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var property = new IntellectualProperty("Őrzők", "");
        var work = new Work("Évad", "", WorkKind.Manga);
        var first = new WorkUnit("Árvíz 𐐀 %_\\[]().*+?{}^$|# ς", 1);
        var second = new WorkUnit("Árvíz 𐐀 %_\\[]().*+?{}^$|# second σ", 2);
        var unrelated = new WorkUnit("Árvíz unrelated", 3);
        context.Add(property);
        context.Entry(property).StampVersionedKey(propertyId, 1);
        context.Add(work);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        foreach (var (unit, id) in new[] { (first, firstId), (second, secondId), (unrelated, Guid.NewGuid()) })
        {
            context.Add(unit);
            context.Entry(unit).StampVersionedKey(id, 1);
            context.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        }
        await context.SaveChangesAsync();
        statements.Clear();

        var queries = new FanSubCatalogQueries(context);
        var page = await queries.ListTranslationWorkUnits(
            new ListRequest(new Flipper(2, 1), Some("árvíz 𐐨 %_\\[]().*+?{}^$|#"), None));
        Assert.Equal(2, page.Total);
        Assert.Equal(secondId, Assert.Single(page.Results.GetOrElse([])).Id);
        Assert.Contains(statements, sql => sql.Contains("COUNT(", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("~", StringComparison.Ordinal));
        Assert.Contains(statements, sql => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("~", StringComparison.Ordinal));
        foreach (var term in new[] { "σ", "ς", "Σ" })
        {
            var sigma = await queries.ListTranslationWorkUnits(
                new ListRequest(new Flipper(1, 10), Some(term), None));
            Assert.Equal(2, sigma.Total);
        }
        var literalDot = await queries.ListTranslationWorkUnits(
            new ListRequest(new Flipper(1, 10), Some("."), None));
        Assert.Equal(2, literalDot.Total);
        foreach (var term in new[] { "ı", "a\0b" })
        {
            var absent = await queries.ListTranslationWorkUnits(
                new ListRequest(new Flipper(1, 10), Some(term), None));
            Assert.Equal(0, absent.Total);
        }
        foreach (var term in new[] { "őRZŐK", "éVAD" })
        {
            var parent = await queries.ListTranslationWorkUnits(
                new ListRequest(new Flipper(1, 1), Some(term), None));
            Assert.Equal(3, parent.Total);
            Assert.Equal(firstId, Assert.Single(parent.Results.GetOrElse([])).Id);
        }

        var siteOptions = new DbContextOptionsBuilder<BehindDotHuContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using var site = new BehindDotHuContextPostgres(siteOptions, BehindDotHuToolsModules.Catalog);
        var sitePage = await new FanSubCatalogQueries(site).ListTranslationWorkUnits(
            new ListRequest(new Flipper(1, 1), Some("árvíz 𐐨"), None));
        Assert.Equal(2, sitePage.Total);
        Assert.Equal(firstId, Assert.Single(sitePage.Results.GetOrElse([])).Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WorkSubscriptionMigrationSupportsFreshAndExistingDatabases(bool upgrade)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "fansub-subscriptions").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        var migrationOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable)).Options;
        var propertyId = Guid.NewGuid();
        await using (var migrations = new FanSubContextPostgres(migrationOptions))
        {
            if (upgrade)
            {
                await migrations.GetService<IMigrator>().MigrateAsync("20261224124155_AddFanSubTeamMemberStatuses");
                await migrations.Database.ExecuteSqlAsync($"""
                    INSERT INTO "FanSubIntellectualProperties" ("Key", "Version", "Name", "Description")
                    VALUES ({propertyId}, {1L}, {"Existing"}, {""})
                    """);
            }
            await migrations.Database.MigrateAsync();
            await migrations.Database.MigrateAsync();
            Assert.Empty(await migrations.Database.GetPendingMigrationsAsync());
            Assert.False(migrations.Database.HasPendingModelChanges());
        }
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        if (upgrade)
        {
            Assert.True(await context.IntellectualProperties.OfKey(propertyId).AnyAsync());
        }
        else
        {
            var property = new IntellectualProperty("New", "");
            context.Add(property);
            context.Entry(property).StampVersionedKey(propertyId, 1);
        }
        var workId = Guid.NewGuid();
        var work = new Work("Work", "", WorkKind.Manga);
        context.Add(work);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        await context.SaveChangesAsync();
        var subscriptions = new FanSubWorkSubscriptions(context);
        var user = Guid.NewGuid();
        Assert.False(await subscriptions.Set(user, Guid.Empty, true));
        Assert.True(await subscriptions.Set(user, Guid.Empty, false));
        Assert.False(await subscriptions.IsSubscribed(user, Guid.Empty));
        Assert.True(await subscriptions.Set(user, workId, true));
        Assert.True(await subscriptions.IsSubscribed(user, workId));
        Assert.Equal([user], await subscriptions.Recipients(workId));
        Assert.True(await subscriptions.Set(user, workId, false));
        Assert.False(await subscriptions.IsSubscribed(user, workId));
        Assert.Empty(await subscriptions.Recipients(workId));
        Assert.True(await subscriptions.Set(user, workId, true));
        Assert.Equal(3, await context.Set<FanSubWorkSubscription>().CountAsync());
        Assert.True(await subscriptions.IsSubscribed(user, workId));
        var subscriptionId = await context.Set<FanSubWorkSubscription>()
            .Select(item => EF.Property<Guid>(item, VersionedColumns.Key)).FirstAsync();
        Assert.Contains(await new FanSubAuditLabelSource(context).LabelsAsync([subscriptionId]),
            label => label.Id == subscriptionId && label.Label == "Work subscription");
        var table = context.FindRawTable("FanSubWorkSubscriptions")
            .Match(() => throw new InvalidOperationException(), found => found);
        Assert.True(context.IsReadOnly(table));
        Assert.True(table.FindColumn("UserId").Match(() => false, found => found.IsSensitive));
        Assert.Equal(["Key", "Version"], table.KeyColumns.Select(column => column.Name));

        await using var first = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var second = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var firstTransaction = await DatabaseTransactions.BeginSerializable(first, default);
        await using var secondTransaction = await DatabaseTransactions.BeginSerializable(second, default);
        Assert.True(await new FanSubWorkSubscriptions(first).IsSubscribed(user, workId));
        Assert.True(await new FanSubWorkSubscriptions(second).IsSubscribed(user, workId));
        Assert.True(await new FanSubWorkSubscriptions(first).Set(user, workId, false));
        var competingChange = new FanSubWorkSubscriptions(second).Set(user, workId, false);
        await firstTransaction.CommitAsync();
        var conflict = await Record.ExceptionAsync(async () =>
        {
            await competingChange;
            await secondTransaction.CommitAsync();
        });
        var databaseError = conflict is DbUpdateException update ? update.InnerException : conflict;
        Assert.Equal("40001", Assert.IsType<PostgresException>(databaseError).SqlState);
        await using var verification = new WebContextPostgres(options, WebToolsModules.Catalog);
        Assert.False(await new FanSubWorkSubscriptions(verification).IsSubscribed(user, workId));
        Assert.Equal(4, await verification.Set<FanSubWorkSubscription>().CountAsync());
    }

    [Fact]
    public async Task MigrationCreatesAndPersistsVersionedCatalogEntities()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "fansub-catalog")
            .Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .Options;
        await using (var coreContext = new CoreContextPostgres(coreOptions))
        {
            await coreContext.Database.MigrateAsync();
        }

        var migrationOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(
                postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using (var migrationContext = new FanSubContextPostgres(migrationOptions))
        {
            await migrationContext.Database.MigrateAsync();

            Assert.Empty(await migrationContext.Database.GetPendingMigrationsAsync());
            Assert.False(migrationContext.Database.HasPendingModelChanges());
        }

        var webOptions = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous),
                TimeProvider.System))
            .Options;
        await using var context = new WebContextPostgres(webOptions, WebToolsModules.Catalog);
        var properties = context.Set<IntellectualProperty>();
        var works = context.Set<Work>();
        var units = context.Set<WorkUnit>();
        var relationships = context.Set<WorkRelationship>();
        var genres = context.Set<Genre>();
        var propertyGenres = context.Set<IntellectualPropertyGenre>();
        var workGenres = context.Set<WorkGenre>();
        var releases = context.Set<Release>();
        var releasePages = context.Set<ReleasePage>();
        var teams = context.Set<FanSubTeam>();
        var releaseTeamMemberships = context.Set<ReleaseTeamMembership>();
        var releaseSubmissions = context.Set<FanSubReleaseSubmission>();
        var propertyKey = Guid.NewGuid();
        var headerImageId = Guid.NewGuid();
        var property = new IntellectualProperty("Example", string.Empty);
        properties.Add(property);
        context.Entry(property).StampVersionedKey(propertyKey, 1);
        context.Entry(property).Property<Guid?>("HeaderImageId").CurrentValue = headerImageId;

        var workKey = Guid.NewGuid();
        var work = new Work("Adaptation", string.Empty, WorkKind.Manga);
        works.Add(work);
        context.Entry(work).StampVersionedKey(workKey, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyKey;

        var relatedWorkKey = Guid.NewGuid();
        var relatedWork = new Work("Related work", string.Empty, WorkKind.Manga);
        works.Add(relatedWork);
        context.Entry(relatedWork).StampVersionedKey(relatedWorkKey, 1);
        context.Entry(relatedWork).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyKey;

        var unit = new WorkUnit("Átalakulás", 1);
        units.Add(unit);
        var unitKey = Guid.NewGuid();
        context.Entry(unit).StampVersionedKey(unitKey, 1);
        context.Entry(unit).Property<Guid>("WorkId").CurrentValue = workKey;

        var relationship = new WorkRelationship(WorkRelationshipKind.Adaptation);
        relationships.Add(relationship);
        var relationshipKey = Guid.NewGuid();
        context.Entry(relationship).StampVersionedKey(relationshipKey, 1);
        context.Entry(relationship).Property<Guid>("SourceWorkId").CurrentValue = workKey;
        context.Entry(relationship).Property<Guid>("TargetWorkId").CurrentValue = relatedWorkKey;

        var genreKey = Guid.NewGuid();
        var genre = new Genre("Adventure");
        genres.Add(genre);
        context.Entry(genre).StampVersionedKey(genreKey, 1);

        var release = new Release("en-US", ReleaseStatus.Draft, "Translation draft");
        releases.Add(release);
        var releaseKey = Guid.NewGuid();
        context.Entry(release).StampVersionedKey(releaseKey, 1);
        context.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitKey;

        var reorderRelease = new Release("hu-HU", ReleaseStatus.Draft, "Reorder test");
        releases.Add(reorderRelease);
        var reorderReleaseKey = Guid.NewGuid();
        context.Entry(reorderRelease).StampVersionedKey(reorderReleaseKey, 1);
        context.Entry(reorderRelease).Property<Guid>("WorkUnitId").CurrentValue = unitKey;
        var reorderPages = new[]
        {
            new ReleasePage(Guid.NewGuid(), "01.png", 0),
            new ReleasePage(Guid.NewGuid(), "02.png", 1)
        };
        var reorderPageIds = new[] { Guid.NewGuid(), Guid.NewGuid() };
        for (var index = 0; index < reorderPages.Length; index++)
        {
            releasePages.Add(reorderPages[index]);
            context.Entry(reorderPages[index]).StampVersionedKey(reorderPageIds[index], 1);
            context.Entry(reorderPages[index]).Property<Guid>("ReleaseId").CurrentValue = reorderReleaseKey;
            context.Entry(reorderPages[index]).Property<long>("ReleaseVersion").CurrentValue = 1;
        }

        var releasePage = new ReleasePage(Guid.NewGuid(), "001.png", 0);
        releasePages.Add(releasePage);
        context.Entry(releasePage).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(releasePage).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(releasePage).Property<long>("ReleaseVersion").CurrentValue = 1;

        var team = new FanSubTeam(
            "Example Fansub",
            "EXAMPLE",
            ["Alice"],
            "Translation team");
        teams.Add(team);
        var teamKey = Guid.NewGuid();
        context.Entry(team).StampVersionedKey(teamKey, 1);
        context.Entry(team).Property<string?>("WebsiteUrl").CurrentValue = "https://example.org";

        var unlinkedTeamKey = Guid.NewGuid();
        var unlinkedTeam = new FanSubTeam(
            "Unlinked Fansub",
            "UNLINKED",
            ["Bob"],
            "Another translation team");
        teams.Add(unlinkedTeam);
        context.Entry(unlinkedTeam).StampVersionedKey(unlinkedTeamKey, 1);

        var membership = new ReleaseTeamMembership();
        releaseTeamMemberships.Add(membership);
        context.Entry(membership).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(membership).Property<Guid>("TeamId").CurrentValue = teamKey;
        context.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;

        var submission = new FanSubReleaseSubmission(
            Guid.NewGuid(),
            FanSubReleaseSubmissionStatus.Approved);
        releaseSubmissions.Add(submission);
        var submissionKey = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        var reviewedAt = new DateTimeOffset(2026, 12, 20, 16, 58, 40, TimeSpan.Zero);
        context.Entry(submission).StampVersionedKey(submissionKey, 1);
        context.Entry(submission).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(submission).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(submission).Property<Guid>("SubmitterTeamId").CurrentValue = teamKey;
        context.Entry(submission).Property<Guid?>("ReviewedBy").CurrentValue = reviewerId;
        context.Entry(submission).Property<DateTimeOffset?>("ReviewedAt").CurrentValue = reviewedAt;
        context.Entry(submission).Property<string?>("DecisionNote").CurrentValue = "Approved";

        await context.SaveChangesAsync();
        foreach (var term in new[] { "Átalakulás", "átalakulás", "ÁTALAKULÁS" })
        {
            var found = await new FanSubCatalogQueries(context).ListTranslationWorkUnits(
                new ListRequest(new Flipper(1, 10), Some(term), None));
            Assert.Equal(unitKey, Assert.Single(found.Results.GetOrElse([])).Id);
        }

        var groupCommands = new WorkGroupCommands(context, Substitute.For<IModuleFiles>());
        var groupKey = Assert.IsType<VersionedSaveResult.Saved>(
            await groupCommands.Create(new WorkGroupDraft("Transaction group", 1, workKey))).Id.Key;
        var activeGroup = await groupCommands.ObserveLifecycle(groupKey)
            ?? throw new InvalidOperationException("The created group was not observable.");
        Assert.Equal(new VersionedLifecycleSnapshot(1, false, 0), activeGroup);
        await using (var transaction = await context.Database.BeginTransactionAsync(
                         System.Data.IsolationLevel.ReadCommitted))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                groupCommands.DeleteObserved(groupKey, activeGroup.Version, activeGroup.LifecycleToken));
            await transaction.RollbackAsync();
        }
        Assert.Equal(activeGroup, await groupCommands.ObserveLifecycle(groupKey));
        await using (var transaction = await context.Database.BeginTransactionAsync(
                         System.Data.IsolationLevel.Serializable))
        {
            Assert.Equal(VersionedLifecycleResult.Applied,
                await groupCommands.DeleteObserved(groupKey, activeGroup.Version, activeGroup.LifecycleToken));
            await transaction.RollbackAsync();
        }
        context.ChangeTracker.Clear();
        Assert.Equal(activeGroup, await groupCommands.ObserveLifecycle(groupKey));

        var relationshipQueries = new FanSubCatalogQueries(context);
        var activeRelationships = await relationshipQueries.ListWorkRelationships(
            workKey,
            new ListRequest(new Flipper(1, 10), None, None),
            includeLifecycleTokens: true);
        var activeRelationship = Assert.Single(activeRelationships.Results.GetOrElse([]));
        Assert.Equal(0, activeRelationship.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await new WorkRelationshipCommands(context).DeleteObserved(
                relationshipKey, activeRelationship.Version, activeRelationship.LifecycleToken));
        var deletedRelationship = Assert.Single((await relationshipQueries.ListWorkRelationships(
            workKey,
            new ListRequest(new Flipper(1, 10), None, None),
            DeletionState.Deleted,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.True(deletedRelationship.IsDeleted);
        Assert.Equal(1, deletedRelationship.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await new WorkRelationshipCommands(context).RestoreObserved(
                relationshipKey, deletedRelationship.Version, deletedRelationship.LifecycleToken));
        var restoredRelationship = Assert.Single((await relationshipQueries.ListWorkRelationships(
            workKey,
            new ListRequest(new Flipper(1, 10), None, None),
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restoredRelationship.LifecycleToken);

        var savedAlias = Assert.IsType<VersionedSaveResult.Saved>(
            await new CatalogAliasCommands(context).Create(
                new CatalogAliasDraft(
                    propertyKey,
                    CatalogAliasOwnerScope.IntellectualProperty,
                    "Original Work")));
        var aliasPage = await new FanSubCatalogQueries(context).ListCatalogAliases(
            CatalogAliasOwnerScope.IntellectualProperty,
            propertyKey,
            new ListRequest(new Flipper(1, 10), None, None),
            includeLifecycleTokens: true);
        Assert.Equal(0, Assert.Single(aliasPage.Results.GetOrElse([])).LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new IntellectualPropertyGenreCommands(context)
                .Create(new IntellectualPropertyGenreDraft(propertyKey, genreKey)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await new WorkGenreCommands(context).Create(new WorkGenreDraft(workKey, genreKey)));
        var effectiveGenres = await new FanSubGenreQueries(context)
            .ListEffectiveWorkGenres(
                workKey,
                new ListRequest(new Flipper(1, 10), None, None));
        var submissionListing = await new FanSubReleaseSubmissionQueries(context).Find(submissionKey);
        var files = Substitute.For<IModuleFiles>();
        files.GetScoped(
                FanSubFileTypes.ReleasePages,
                reorderReleaseKey,
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult<Option<IModuleFiles.FileMetadata>>(
                Some(new IModuleFiles.FileMetadata(Guid.NewGuid(), 1, "page.png", "image/png", 1))));
        var pageCommands = new ReleasePageCommands(
            context,
            files,
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var reordered = await pageCommands.Reorder(
            reorderReleaseKey,
            1,
            reorderPageIds
                .Reverse()
                .Select(id => new ReleasePageOrderItem(id, 1))
                .ToArray());
        var staleReorder = await pageCommands.Reorder(
            reorderReleaseKey,
            1,
            reorderPageIds.Select(id => new ReleasePageOrderItem(id, 1)).ToArray());
        var persistedOrder = (await new FanSubReleasePageQueries(context).ListDraft(reorderReleaseKey, 1))
            .Match(() => [], pages => pages.ToArray());
        var staleDelete = await pageCommands.DeleteDraftPage(
            reorderReleaseKey,
            1,
            reorderPageIds[1],
            1);
        var currentPage = Assert.Single(persistedOrder, page => page.Id == reorderPageIds[1]);
        var currentDelete = await pageCommands.DeleteDraftPageObserved(
            reorderReleaseKey,
            1,
            reorderPageIds[1],
            currentPage.Version,
            currentPage.LifecycleToken);
        var pagesAfterDelete = (await new FanSubReleasePageQueries(context).ListDraft(reorderReleaseKey, 1))
            .Match(() => [], pages => pages.ToArray());
        var deletedPage = Assert.Single((await new FanSubReleasePageQueries(context).ListDraft(
            reorderReleaseKey, 1, state: DeletionState.Deleted)).GetOrElse([]));
        var restoredPage = await pageCommands.RestoreDraftPageObserved(
            reorderReleaseKey, 1, deletedPage.Id, deletedPage.Version, deletedPage.LifecycleToken);
        var staleDeleteAfterRestore = await pageCommands.DeleteDraftPageObserved(
            reorderReleaseKey, 1, deletedPage.Id, deletedPage.Version, currentPage.LifecycleToken);
        var activePageAfterRestore = Assert.Single((await new FanSubReleasePageQueries(context)
            .ListDraft(reorderReleaseKey, 1)).GetOrElse([]), page => page.Id == deletedPage.Id);

        Assert.Equal(1, await properties.CountAsync());
        Assert.Equal(
            headerImageId,
            await properties.Select(row => EF.Property<Guid?>(row, "HeaderImageId")).SingleAsync());
        Assert.Equal(2, await works.CountAsync());
        Assert.Equal(1, await units.CountAsync());
        Assert.Equal(5, await releasePages.CountAsync());
        Assert.Equal(1, await relationships.CountAsync());
        Assert.Equal(1, await genres.CountAsync());
        Assert.Equal(1, await context.Set<CatalogAlias>().CountAsync());
        Assert.Equal("Original Work", Assert.Single(aliasPage.Results.GetOrElse([])).Name);
        Assert.Equal(1, await propertyGenres.CountAsync());
        Assert.Equal(1, await workGenres.CountAsync());
        Assert.Single(effectiveGenres.Results.GetOrElse([]));
        var savedSubmission = submissionListing.Match(
            () => throw new InvalidOperationException("The release submission was not persisted."),
            value => value);
        Assert.Equal(teamKey, savedSubmission.SubmitterTeamId);
        Assert.Equal("EXAMPLE", savedSubmission.SubmitterTeamShortCode);
        Assert.Equal(Some(reviewerId), savedSubmission.ReviewedBy);
        Assert.Equal(Some(reviewedAt), savedSubmission.ReviewedAt);
        Assert.Equal(Some("Approved"), savedSubmission.DecisionNote);
        Assert.IsType<VersionedSaveResult.Saved>(reordered);
        Assert.IsType<VersionedSaveResult.VersionConflict>(staleReorder);
        Assert.Equal(reorderPageIds.Reverse(), persistedOrder.Select(page => page.Id));
        Assert.All(persistedOrder, page => Assert.Equal(2, page.Version));
        Assert.IsType<VersionedSaveResult.VersionConflict>(staleDelete);
        Assert.IsType<VersionedSaveResult.Saved>(currentDelete);
        Assert.Equal(reorderPageIds[0], Assert.Single(pagesAfterDelete).Id);
        Assert.Equal(1, deletedPage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(restoredPage);
        Assert.IsType<VersionedSaveResult.VersionConflict>(staleDeleteAfterRestore);
        Assert.Equal(2, activePageAfterRestore.LifecycleToken);

        var linkedAccountId = Guid.NewGuid();
        var accountLinkId = Guid.NewGuid();
        var accountLink = new FanSubTeamMemberAccountLink(
            linkedAccountId,
            FanSubTeamMemberAccountLinkStatus.Approved);
        context.FanSubTeamMemberAccountLinks.Add(accountLink);
        var accountLinkEntry = context.Entry(accountLink);
        accountLinkEntry.StampVersionedKey(accountLinkId, 1);
        accountLinkEntry.Property<Guid>("TeamId").CurrentValue = teamKey;
        accountLinkEntry.Property<long>("TeamVersion").CurrentValue = 1;
        accountLinkEntry.Property<int>("MemberIndex").CurrentValue = 0;
        accountLinkEntry.Property<Guid>("AccountId").CurrentValue = linkedAccountId;
        accountLinkEntry.Property<Guid?>("ReviewedBy").CurrentValue = Guid.NewGuid();
        accountLinkEntry.Property<DateTimeOffset?>("ReviewedAt").CurrentValue = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync();

        var accountLinkQueries = new FanSubTeamMemberAccountLinkQueries(context);
        var linkLabels = await new FanSubAuditLabelSource(context).LabelsAsync([accountLinkId]);
        Assert.Contains(
            linkLabels,
            label => label.Id == accountLinkId && label.Label == "EXAMPLE member account link");
        Assert.True(await accountLinkQueries.IsUploaderAccountAllowed(teamKey, 1, linkedAccountId));
        Assert.False(await accountLinkQueries.IsUploaderAccountAllowed(teamKey, 1, Guid.NewGuid()));
        Assert.True(await accountLinkQueries.IsUploaderAccountAllowed(unlinkedTeamKey, 1, Guid.NewGuid()));

        var linkCommands = new FanSubTeamMemberAccountLinkCommands(context, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var requestedAccountId = Guid.NewGuid();
        var pendingLink = Assert.IsType<VersionedSaveResult.Saved>(
            await linkCommands.RequestLink(
                unlinkedTeamKey,
                1,
                0,
                requestedAccountId,
                requestedAccountId));
        var pendingForTeam = await accountLinkQueries.ListForTeam(
            unlinkedTeamKey,
            1,
            new ListRequest(new Flipper(1, 10), None, None));
        Assert.Equal("Bob", Assert.Single(pendingForTeam.Results.GetOrElse([])).MemberName);
        var pendingModeration = await accountLinkQueries.ListForModeration(
            new ListRequest(new Flipper(1, 10), None, None),
            Some(FanSubTeamMemberAccountLinkStatus.Pending));
        Assert.Contains(pendingModeration.Results.GetOrElse([]), listing => listing.Id == pendingLink.Id.Key);
        Assert.True(await accountLinkQueries.IsUploaderAccountAllowed(
            unlinkedTeamKey,
            1,
            Guid.NewGuid()));

        var approvedLink = Assert.IsType<VersionedSaveResult.Saved>(
            await linkCommands.Review(
                pendingLink.Id.Key,
                pendingLink.Id.Version,
                Guid.NewGuid(),
                FanSubTeamMemberAccountLinkDecision.Approve,
                None));
        Assert.True(await accountLinkQueries.IsUploaderAccountAllowed(
            unlinkedTeamKey,
            1,
            requestedAccountId));
        Assert.False(await accountLinkQueries.IsUploaderAccountAllowed(
            unlinkedTeamKey,
            1,
            Guid.NewGuid()));

        var pendingRemoval = Assert.IsType<VersionedSaveResult.Saved>(
            await linkCommands.RequestRemoval(
                approvedLink.Id.Key,
                approvedLink.Id.Version,
                requestedAccountId));
        Assert.True(await accountLinkQueries.IsUploaderAccountAllowed(
            unlinkedTeamKey,
            1,
            requestedAccountId));
        Assert.False(await accountLinkQueries.IsUploaderAccountAllowed(
            unlinkedTeamKey,
            1,
            Guid.NewGuid()));

        var removedLink = Assert.IsType<VersionedSaveResult.Saved>(
            await linkCommands.Review(
                pendingRemoval.Id.Key,
                pendingRemoval.Id.Version,
                Guid.NewGuid(),
                FanSubTeamMemberAccountLinkDecision.Approve,
                None));
        Assert.True((await accountLinkQueries.Find(removedLink.Id.Key)).Match(
            () => false,
            listing => listing.Status == FanSubTeamMemberAccountLinkStatus.Removed
                       && listing.RemovalRequestedBy == Some(requestedAccountId)));
        Assert.False(await accountLinkQueries.IsUploaderAccountAllowed(
            unlinkedTeamKey,
            1,
            requestedAccountId));
        Assert.False(await accountLinkQueries.IsUploaderAccountAllowed(
            unlinkedTeamKey,
            1,
            Guid.NewGuid()));

        var removalRequest = new FanSubTeamMemberAccountLink(
            linkedAccountId,
            FanSubTeamMemberAccountLinkStatus.RemovalPending);
        context.FanSubTeamMemberAccountLinks.Add(removalRequest);
        var removalEntry = context.Entry(removalRequest);
        removalEntry.StampVersionedKey(accountLinkId, 2);
        removalEntry.Property<Guid>("TeamId").CurrentValue = teamKey;
        removalEntry.Property<long>("TeamVersion").CurrentValue = 1;
        removalEntry.Property<int>("MemberIndex").CurrentValue = 0;
        removalEntry.Property<Guid>("AccountId").CurrentValue = linkedAccountId;
        removalEntry.Property<Guid?>("RemovalRequestedBy").CurrentValue = linkedAccountId;
        removalEntry.Property<DateTimeOffset?>("RemovalRequestedAt").CurrentValue = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync();
        Assert.True(await accountLinkQueries.IsUploaderAccountAllowed(teamKey, 1, linkedAccountId));
        Assert.False(await accountLinkQueries.IsUploaderAccountAllowed(teamKey, 1, Guid.NewGuid()));

        var firstArchiveFileId = Guid.NewGuid();
        var publishedReleaseVersion = new Release("en-US", ReleaseStatus.Published, "Published release");
        context.Releases.Add(publishedReleaseVersion);
        context.Entry(publishedReleaseVersion).StampVersionedKey(releaseKey, 2);
        context.Entry(publishedReleaseVersion).Property<Guid>("WorkUnitId").CurrentValue = unitKey;
        var firstArchive = new ReleaseArchiveRecord(firstArchiveFileId, "{}");
        context.ReleaseArchiveRecords.Add(firstArchive);
        context.Entry(firstArchive).StampVersionedKey(releaseKey, 2);
        var creditedAccountId = Guid.NewGuid();
        var credit = new ReleaseCredit("Alice", "Translation", ReleaseCreditScope.Release);
        context.Set<ReleaseCredit>().Add(credit);
        context.Entry(credit).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(credit).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(credit).Property<long>("ReleaseVersion").CurrentValue = 2;
        context.Entry(credit).Property<Guid>("OwnerId").CurrentValue = releaseKey;
        context.Entry(credit).Property<string>("OwnerScope").CurrentValue = ReleaseCreditScope.Release.ToString();
        context.Entry(credit).Property<Guid?>("AccountId").CurrentValue = creditedAccountId;
        await context.SaveChangesAsync();
        var profile = await new FanSubProfileQueries(context).Find(creditedAccountId);
        Assert.Equal(propertyKey, Assert.Single(profile.Properties).Id);
        Assert.Equal(workKey, Assert.Single(Assert.Single(profile.Properties).Works).Id);
        var favourites = new FanSubFavourites(context);
        Assert.True(await favourites.IsVisible(FanSubFavouriteKinds.IntellectualProperty, propertyKey));
        await favourites.Add(creditedAccountId, FanSubFavouriteKinds.IntellectualProperty, propertyKey);
        await favourites.Add(creditedAccountId, FanSubFavouriteKinds.IntellectualProperty, propertyKey);
        Assert.Equal(1, await favourites.CountForProperty(propertyKey));
        var favourite = Assert.Single(await favourites.ListForUser(creditedAccountId));
        Assert.Equal(propertyKey, favourite.Id);
        Assert.Equal(releaseKey, favourite.ReleaseId.ToNullable());
        var catalog = new FanSubCatalogQueries(context);
        Assert.Equal(releaseKey, Assert.Single(await catalog.ResolvePublicReleases([releaseKey])).Id);
        Assert.Equal(releaseKey, Assert.Single(await catalog.SearchPublicReleases("en-US", 20)).Id);
        await favourites.Remove(creditedAccountId, FanSubFavouriteKinds.IntellectualProperty, propertyKey);
        Assert.False(await favourites.Has(creditedAccountId, FanSubFavouriteKinds.IntellectualProperty, propertyKey));

        var newerDraft = new Release("en-US", ReleaseStatus.Draft, "Newer draft");
        context.Releases.Add(newerDraft);
        context.Entry(newerDraft).StampVersionedKey(releaseKey, 3);
        context.Entry(newerDraft).Property<Guid>("WorkUnitId").CurrentValue = unitKey;
        await context.SaveChangesAsync();

        var catalogQueries = new FanSubCatalogQueries(context);
        var publishedArchive = (await catalogQueries.FindPublishedReleaseArchive(firstArchiveFileId))
            .Match(
                () => throw new InvalidOperationException("The archive was hidden by a newer PostgreSQL draft."),
                value => value);
        Assert.Equal(releaseKey, publishedArchive.ReleaseId);
        Assert.Equal(2, publishedArchive.ReleaseVersion);
        Assert.Equal(unitKey, publishedArchive.WorkUnitId);
        Assert.Equal(publishedArchive, (await catalogQueries.FindPublishedReleaseArchiveForRelease(releaseKey)).ToNullable());
        Assert.True((await catalogQueries.FindPublishedReleaseArchiveForRelease(Guid.NewGuid())).IsNone());

        var nextArchiveFileId = Guid.NewGuid();
        var republishedRelease = new Release("en-US", ReleaseStatus.Published, "Republished release");
        context.Releases.Add(republishedRelease);
        context.Entry(republishedRelease).StampVersionedKey(releaseKey, 4);
        context.Entry(republishedRelease).Property<Guid>("WorkUnitId").CurrentValue = unitKey;
        var nextArchive = new ReleaseArchiveRecord(nextArchiveFileId, "{}");
        context.ReleaseArchiveRecords.Add(nextArchive);
        context.Entry(nextArchive).StampVersionedKey(releaseKey, 4);
        await context.SaveChangesAsync();
        Assert.True((await catalogQueries.FindPublishedReleaseArchive(firstArchiveFileId)).IsNone());
        var currentArchive = (await catalogQueries.FindPublishedReleaseArchive(nextArchiveFileId))
            .Match(
                () => throw new InvalidOperationException("The current PostgreSQL archive was not visible."),
                value => value);
        Assert.Equal(4, currentArchive.ReleaseVersion);
        Assert.Equal(currentArchive, (await catalogQueries.FindPublishedReleaseArchiveForRelease(releaseKey)).ToNullable());
        await using (var hidden = new WebContextPostgres(webOptions, WebToolsModules.Catalog))
        {
            hidden.HiddenContentIds = [propertyKey];
            Assert.True((await new FanSubCatalogQueries(hidden).FindPublishedReleaseArchiveForRelease(releaseKey)).IsNone());
        }
        await using (var hiddenLocale = new WebContextPostgres(webOptions, WebToolsModules.Catalog))
        {
            hiddenLocale.IncludeAllContentLocales = false;
            hiddenLocale.HiddenLocaleContentKeys = [$"{nameof(WorkUnit)}:{unitKey:D}"];
            Assert.True((await new FanSubCatalogQueries(hiddenLocale).FindPublishedReleaseArchiveForRelease(releaseKey)).IsNone());
        }

        var unitQueries = new FanSubCatalogQueries(context);
        var activeUnit = Assert.Single((await unitQueries.ListWorkUnits(
            workKey,
            new ListRequest(new Flipper(1, 10), None, None),
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(0, activeUnit.LifecycleToken);
        var unitCommands = new WorkUnitCommands(context, Substitute.For<IModuleFiles>());
        Assert.Equal(VersionedLifecycleResult.Applied,
            await unitCommands.DeleteObserved(unitKey, activeUnit.Version, activeUnit.LifecycleToken));
        var deletedUnit = Assert.Single((await unitQueries.ListWorkUnits(
            workKey,
            new ListRequest(new Flipper(1, 10), None, None),
            DeletionState.Deleted,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(1, deletedUnit.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await unitCommands.RestoreObserved(unitKey, deletedUnit.Version, deletedUnit.LifecycleToken));
        var restoredUnit = Assert.Single((await unitQueries.ListWorkUnits(
            workKey,
            new ListRequest(new Flipper(1, 10), None, None),
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restoredUnit.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await unitCommands.DeleteObserved(unitKey, restoredUnit.Version, restoredUnit.LifecycleToken));
        var deletedUnitAgain = Assert.Single((await unitQueries.ListWorkUnits(
            workKey,
            new ListRequest(new Flipper(1, 10), None, None),
            DeletionState.Deleted,
            includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deletedUnitAgain.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await unitCommands.HardDeleteObserved(
                unitKey, deletedUnitAgain.Version, deletedUnitAgain.LifecycleToken));

        await using (var migrationContext = new FanSubContextPostgres(migrationOptions))
        {
            await migrationContext.Database.MigrateAsync();
        }

        Assert.Equal(2, await works.CountAsync());
        using (context.SoftDelete.IncludeDeleted())
        {
            Assert.Equal(1, await units.CountAsync());
        }
        Assert.Equal(1, await releaseSubmissions.CountAsync());
        Assert.Equal(savedAlias.Id.Key, Assert.Single(aliasPage.Results.GetOrElse([])).Id);
        await FanSubCatalogSqliteTests.VerifyPropertyLetterPaging(context);

        var teamCommands = new FanSubTeamCommands(context, files);
        var duplicateDraft = new FanSubTeamDraft("Another Fansub", "example", [], None, "Another team", None);
        var duplicateTeam = Assert.IsType<VersionedSaveResult.Saved>(await teamCommands.Create(duplicateDraft));
        Assert.NotEqual(teamKey, duplicateTeam.Id.Key);
        Assert.IsType<VersionedSaveResult.Saved>(await teamCommands.Update(
            duplicateTeam.Id.Key, duplicateTeam.Id.Version, duplicateDraft with { ShortCode = "EXAMPLE" }));
        var matches = await catalogQueries.ListTeams(new ListRequest(new Flipper(1, 10), Some("example"), None));
        Assert.Equal(new[] { teamKey, duplicateTeam.Id.Key }.Order(),
            matches.Results.GetOrElse([]).Select(item => item.Id).Order());
        await FanSubGenreTests.VerifyAssignmentFilters(context, propertyKey, workKey);
        await using var hiddenAssignments = new WebContextPostgres(webOptions, WebToolsModules.Catalog);
        hiddenAssignments.HiddenContentIds = [propertyKey];
        var hiddenGenres = new FanSubGenreQueries(hiddenAssignments);
        var genreFilter = new ListRequest(new Flipper(1, 10), Some("filter"), Some("A"));
        Assert.Equal(0, (await hiddenGenres.ListIntellectualPropertyAssignments(propertyKey, genreFilter)).Total);
        Assert.Equal(0, (await hiddenGenres.ListWorkAssignments(workKey, genreFilter)).Total);
        Assert.Equal(0, (await hiddenGenres.ListEffectiveWorkGenres(workKey, genreFilter)).Total);

        var historicalTeamId = Guid.NewGuid();
        var historicalTeamV1 = new FanSubTeam(
            "Historical Link Team", "HISTLINK", ["Alice", "Bob"], "Profile link history test");
        teams.Add(historicalTeamV1);
        context.Entry(historicalTeamV1).StampVersionedKey(historicalTeamId, 1);
        await context.SaveChangesAsync();
        var historicalAccountId = Guid.NewGuid();
        var historicalLinkId = Guid.NewGuid();
        var historicalLink = new FanSubTeamMemberAccountLink(
            Guid.NewGuid(), FanSubTeamMemberAccountLinkStatus.Approved);
        context.FanSubTeamMemberAccountLinks.Add(historicalLink);
        var historicalLinkEntry = context.Entry(historicalLink);
        historicalLinkEntry.StampVersionedKey(historicalLinkId, 1);
        historicalLinkEntry.Property<Guid>("TeamId").CurrentValue = historicalTeamId;
        historicalLinkEntry.Property<long>("TeamVersion").CurrentValue = 1;
        historicalLinkEntry.Property<int>("MemberIndex").CurrentValue = 0;
        historicalLinkEntry.Property<Guid>("AccountId").CurrentValue = historicalAccountId;
        historicalLinkEntry.Property<Guid?>("ReviewedBy").CurrentValue = Guid.NewGuid();
        historicalLinkEntry.Property<DateTimeOffset?>("ReviewedAt").CurrentValue = DateTimeOffset.UtcNow;
        await context.SaveChangesAsync();
        var historicalTeamV2 = new FanSubTeam(
            "Historical Link Team", "HISTLINK", ["Bob", "Alice"], "Profile link history test");
        teams.Add(historicalTeamV2);
        context.Entry(historicalTeamV2).StampVersionedKey(historicalTeamId, 2);
        await context.SaveChangesAsync();
        var currentMemberLink = Assert.Single(
            await new FanSubTeamMemberAccountLinkQueries(context)
                .ListCurrentTeamMemberAccountLinks(historicalTeamId, 2));
        Assert.Equal(historicalAccountId, currentMemberLink.AccountId);
        Assert.Equal(1, currentMemberLink.MemberIndex);

        var historicalTeamV3 = new FanSubTeam(
            "Historical Link Team", "HISTLINK", ["Bob"], "Profile link history test");
        teams.Add(historicalTeamV3);
        context.Entry(historicalTeamV3).StampVersionedKey(historicalTeamId, 3);
        await context.SaveChangesAsync();
        var historicalTeamV4 = new FanSubTeam(
            "Historical Link Team", "HISTLINK", ["Bob", "Alice"], "Profile link history test");
        teams.Add(historicalTeamV4);
        context.Entry(historicalTeamV4).StampVersionedKey(historicalTeamId, 4);
        await context.SaveChangesAsync();
        Assert.Empty(await new FanSubTeamMemberAccountLinkQueries(context)
            .ListCurrentTeamMemberAccountLinks(historicalTeamId, 4));

        var lifecycleProperty = new IntellectualProperty("Lifecycle property", string.Empty);
        var lifecyclePropertyId = Guid.NewGuid();
        properties.Add(lifecycleProperty);
        context.Entry(lifecycleProperty).StampVersionedKey(lifecyclePropertyId, 1);
        var lifecycleWork = new Work("Lifecycle work", string.Empty, WorkKind.Manga);
        var lifecycleWorkId = Guid.NewGuid();
        works.Add(lifecycleWork);
        context.Entry(lifecycleWork).StampVersionedKey(lifecycleWorkId, 1);
        context.Entry(lifecycleWork).Property<Guid>("IntellectualPropertyId").CurrentValue = lifecyclePropertyId;
        var lifecycleGenre = new Genre("Lifecycle genre");
        var lifecycleGenreId = Guid.NewGuid();
        genres.Add(lifecycleGenre);
        context.Entry(lifecycleGenre).StampVersionedKey(lifecycleGenreId, 1);
        await context.SaveChangesAsync();
        await FanSubGenreTests.ExerciseAssignmentLifecycle(context, lifecyclePropertyId, lifecycleWorkId, lifecycleGenreId);
    }
}
