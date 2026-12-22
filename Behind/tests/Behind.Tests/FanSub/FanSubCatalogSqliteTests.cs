using System.Collections.Immutable;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Sites.FSE.Database.Postgres;
using Behind.Sites.FSE.Database.Sqlite;
using Behind.Sites.FSE.Tools;
using Behind.Sites.RPDotHu.Database.Postgres;
using Behind.Sites.RPDotHu.Database.Sqlite;
using Behind.Sites.RPDotHu.Tools;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubCatalogSqliteTests
{
    [Fact]
    public async Task PropertyLettersFilterBeforePaging()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options,
            WebToolsModules.Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyPropertyLetterPaging(context);
    }

    internal static async Task VerifyPropertyLetterPaging(IFanSubContext context)
    {
        foreach (var name in new[] { "Alpha", "apple", "Beta", "1 Story" })
        {
            var property = new IntellectualProperty(name, string.Empty);
            context.IntellectualProperties.Add(property);
            context.Context.Entry(property).StampVersionedKey(Guid.NewGuid(), 1);
        }
        await context.Context.SaveChangesAsync();
        var queries = new FanSubCatalogQueries(context);
        var first = await queries.ListIntellectualProperties(new ListRequest(new Flipper(1, 1), None, Some("A")));
        var second = await queries.ListIntellectualProperties(new ListRequest(new Flipper(2, 1), None, Some("A")));
        var other = await queries.ListIntellectualProperties(new ListRequest(new Flipper(1, 10), None, Some("#")));
        var searched = await queries.ListIntellectualProperties(new ListRequest(new Flipper(1, 10), Some("pp"), Some("A")));
        Assert.Equal(2, first.Total);
        Assert.Equal("Alpha", Assert.Single(first.Results.GetOrElse([])).Name);
        Assert.Equal("apple", Assert.Single(second.Results.GetOrElse([])).Name);
        Assert.Equal("1 Story", Assert.Single(other.Results.GetOrElse([])).Name);
        Assert.Equal("apple", Assert.Single(searched.Results.GetOrElse([])).Name);
    }

    [Fact]
    public async Task WebContextIncludesFanSubEntitiesFromInstalledModuleCatalog()
    {
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);

        var work = context.Model.FindEntityType(typeof(Work));
        var releaseSubmission = context.Model.FindEntityType(typeof(FanSubReleaseSubmission));

        Assert.NotNull(work);
        Assert.NotNull(releaseSubmission);
        Assert.NotNull(context.Model.FindEntityType(typeof(FanSubFavourite)));
        Assert.Equal(
            [VersionedColumns.Key, VersionedColumns.Version],
            work.FindPrimaryKey()?.Properties.Select(property => property.Name));
        Assert.NotNull(work.FindProperty("IntellectualPropertyId"));
        Assert.True(work.FindAnnotation("Behind:AgeRestricted")?.Value is true);
        Assert.Contains(WebToolsModules.Catalog.Modules, module => module.Key == FanSubModuleNames.Key);
    }

    [Fact]
    public async Task SitesWithoutFanSubDoNotIncludeItsEntities()
    {
        var modules = ModuleCatalog.Create(WebToolsModules.Catalog.Modules
                .Where(module => module.Key != FanSubModuleNames.Key))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), catalog => catalog);
        await using var sqlite = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite("Data Source=:memory:").Options, modules);
        await using var postgres = new WebContextPostgres(
            new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql("Host=localhost;Database=behind").Options, modules);
        await using var fse = new FseContextSqlite(
            new DbContextOptionsBuilder<FseContextSqlite>().UseSqlite("Data Source=:memory:").Options, FseToolsModules.Catalog);
        await using var rp = new RpDotHuContextSqlite(
            new DbContextOptionsBuilder<RpDotHuContextSqlite>().UseSqlite("Data Source=:memory:").Options, RpDotHuToolsModules.Catalog);
        await using var fsePostgres = new FseContextPostgres(
            new DbContextOptionsBuilder<FseContextPostgres>().UseNpgsql("Host=localhost;Database=behind").Options, FseToolsModules.Catalog);
        await using var rpPostgres = new RpDotHuContextPostgres(
            new DbContextOptionsBuilder<RpDotHuContextPostgres>().UseNpgsql("Host=localhost;Database=behind").Options, RpDotHuToolsModules.Catalog);

        Assert.All(new[] { sqlite.Model, postgres.Model, fse.Model, rp.Model, fsePostgres.Model, rpPostgres.Model },
            model =>
            {
                Assert.Null(model.FindEntityType(typeof(Work)));
                Assert.Null(model.FindEntityType(typeof(FanSubFavourite)));
            });
        Assert.DoesNotContain(FseToolsModules.Catalog.Modules, module => module.Key == FanSubModuleNames.Key);
        Assert.DoesNotContain(RpDotHuToolsModules.Catalog.Modules, module => module.Key == FanSubModuleNames.Key);
    }

    [Fact]
    public async Task MigrationCreatesVersionedCatalogAndStoresRelationships()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<FanSubContextSqlite>()
            .UseSqlite(
                connection,
                sqlite => sqlite.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using var context = new FanSubContextSqlite(options);

        await context.Database.MigrateAsync();

        var properties = context.Set<IntellectualProperty>();
        var works = context.Set<Work>();
        var units = context.Set<WorkUnit>();
        var relationships = context.Set<WorkRelationship>();
        var genres = context.Set<Genre>();
        var propertyGenres = context.Set<IntellectualPropertyGenre>();
        var workGenres = context.Set<WorkGenre>();
        var releases = context.Set<Release>();
        var checklistItems = context.Set<ReleaseChecklistItem>();
        var releaseCredits = context.Set<ReleaseCredit>();
        var teams = context.Set<FanSubTeam>();
        var teamRegistrationRequests = context.Set<FanSubTeamRegistrationRequest>();
        var releaseSubmissions = context.Set<FanSubReleaseSubmission>();
        var releaseTeamMemberships = context.Set<ReleaseTeamMembership>();
        var workTeamAssignments = context.Set<WorkTeamAssignment>();
        var teamMemberAccountLinks = context.Set<FanSubTeamMemberAccountLink>();
        var propertyKey = Guid.NewGuid();
        var headerImageId = Guid.NewGuid();
        var propertyCoverImageId = Guid.NewGuid();
        var property = new IntellectualProperty("Example", string.Empty);
        properties.Add(property);
        context.Entry(property).StampVersionedKey(propertyKey, 1);
        context.Entry(property).Property<Guid?>("HeaderImageId").CurrentValue = headerImageId;
        context.Entry(property).Property<Guid?>("CoverImageId").CurrentValue = propertyCoverImageId;

        var workKey = Guid.NewGuid();
        var workCoverImageId = Guid.NewGuid();
        var work = new Work("Adaptation", string.Empty, WorkKind.AnimeSeries);
        works.Add(work);
        context.Entry(work).StampVersionedKey(workKey, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyKey;
        context.Entry(work).Property<Guid?>("CoverImageId").CurrentValue = workCoverImageId;

        var unit = new WorkUnit("Episode 1", 1);
        units.Add(unit);
        context.Entry(unit).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(unit).Property<Guid>("WorkId").CurrentValue = workKey;

        var relatedWorkKey = Guid.NewGuid();
        var relationship = new WorkRelationship(WorkRelationshipKind.Adaptation);
        relationships.Add(relationship);
        context.Entry(relationship).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(relationship).Property<Guid>("SourceWorkId").CurrentValue = workKey;
        context.Entry(relationship).Property<Guid>("TargetWorkId").CurrentValue = relatedWorkKey;

        var genreKey = Guid.NewGuid();
        var genre = new Genre("Adventure");
        genres.Add(genre);
        context.Entry(genre).StampVersionedKey(genreKey, 1);

        var propertyGenre = new IntellectualPropertyGenre();
        propertyGenres.Add(propertyGenre);
        context.Entry(propertyGenre).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(propertyGenre).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyKey;
        context.Entry(propertyGenre).Property<Guid>("GenreId").CurrentValue = genreKey;

        var workGenre = new WorkGenre();
        workGenres.Add(workGenre);
        context.Entry(workGenre).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(workGenre).Property<Guid>("WorkId").CurrentValue = workKey;
        context.Entry(workGenre).Property<Guid>("GenreId").CurrentValue = genreKey;

        var release = new Release("en-US", ReleaseStatus.Draft, "Draft description");
        releases.Add(release);
        context.Entry(release).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(release).Property<Guid>("WorkUnitId").CurrentValue =
            context.Entry(unit).VersionedId.Key;

        var releaseKey = context.Entry(release).VersionedId.Key;
        var checklistItem = new ReleaseChecklistItem("Translate page", "en-US", false);
        checklistItems.Add(checklistItem);
        context.Entry(checklistItem).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(checklistItem).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(checklistItem).Property<long>("ReleaseVersion").CurrentValue = 1;

        var releaseCredit = new ReleaseCredit("Example translator", "Translator", ReleaseCreditScope.Release);
        releaseCredits.Add(releaseCredit);
        context.Entry(releaseCredit).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(releaseCredit).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(releaseCredit).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(releaseCredit).Property<Guid>("OwnerId").CurrentValue = releaseKey;
        context.Entry(releaseCredit).Property<string>("OwnerScope").CurrentValue =
            ReleaseCreditScope.Release.ToString();

        var team = new FanSubTeam(
            "Example Fansub",
            "EXAMPLE",
            ImmutableArray.Create("Alice", "Bob"),
            "A short description.");
        teams.Add(team);
        var teamKey = Guid.NewGuid();
        context.Entry(team).StampVersionedKey(teamKey, 1);
        context.Entry(team).Property<string?>("WebsiteUrl").CurrentValue = "https://example.org/team";

        var registrationRequest = new FanSubTeamRegistrationRequest(
            Guid.NewGuid(),
            FanSubTeamRegistrationStatus.Pending);
        teamRegistrationRequests.Add(registrationRequest);
        context.Entry(registrationRequest).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(registrationRequest).Property<Guid>("TeamId").CurrentValue = teamKey;
        context.Entry(registrationRequest).Property<long>("TeamVersion").CurrentValue = 1;

        var teamMemberAccountLink = new FanSubTeamMemberAccountLink(
            Guid.NewGuid(),
            FanSubTeamMemberAccountLinkStatus.Pending);
        teamMemberAccountLinks.Add(teamMemberAccountLink);
        context.Entry(teamMemberAccountLink).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(teamMemberAccountLink).Property<Guid>("TeamId").CurrentValue = teamKey;
        context.Entry(teamMemberAccountLink).Property<long>("TeamVersion").CurrentValue = 1;
        context.Entry(teamMemberAccountLink).Property<int>("MemberIndex").CurrentValue = 0;
        context.Entry(teamMemberAccountLink).Property<Guid>("AccountId").CurrentValue = Guid.NewGuid();

        var releaseSubmission = new FanSubReleaseSubmission(
            Guid.NewGuid(),
            FanSubReleaseSubmissionStatus.Pending);
        releaseSubmissions.Add(releaseSubmission);
        context.Entry(releaseSubmission).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(releaseSubmission).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(releaseSubmission).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(releaseSubmission).Property<Guid>("SubmitterTeamId").CurrentValue = teamKey;

        var releaseTeamMembership = new ReleaseTeamMembership();
        releaseTeamMemberships.Add(releaseTeamMembership);
        context.Entry(releaseTeamMembership).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(releaseTeamMembership).Property<Guid>("ReleaseId").CurrentValue = releaseKey;
        context.Entry(releaseTeamMembership).Property<long>("ReleaseVersion").CurrentValue = 1;
        context.Entry(releaseTeamMembership).Property<Guid>("TeamId").CurrentValue = teamKey;
        context.Entry(releaseTeamMembership).Property<long>("TeamVersion").CurrentValue = 1;

        var workTeamAssignment = new WorkTeamAssignment();
        workTeamAssignments.Add(workTeamAssignment);
        context.Entry(workTeamAssignment).StampVersionedKey(Guid.NewGuid(), 1);
        context.Entry(workTeamAssignment).Property<Guid>("WorkId").CurrentValue = workKey;
        context.Entry(workTeamAssignment).Property<Guid>("TeamId").CurrentValue = teamKey;

        await context.SaveChangesAsync();

        Assert.Equal(propertyKey, context.Entry(await properties.SingleAsync()).VersionedId.Key);
        Assert.Equal(
            headerImageId,
            await properties.Select(row => EF.Property<Guid?>(row, "HeaderImageId")).SingleAsync());
        Assert.Equal(
            propertyCoverImageId,
            await properties.Select(row => EF.Property<Guid?>(row, "CoverImageId")).SingleAsync());
        Assert.Equal(
            workCoverImageId,
            await works.Select(row => EF.Property<Guid?>(row, "CoverImageId")).SingleAsync());
        Assert.Equal(WorkKind.AnimeSeries, (await works.SingleAsync()).Kind);
        Assert.Equal("Episode 1", (await units.SingleAsync()).Name);
        Assert.Equal(WorkRelationshipKind.Adaptation, (await relationships.SingleAsync()).Kind);
        Assert.Equal(1, await propertyGenres.CountAsync());
        Assert.Equal(1, await workGenres.CountAsync());
        Assert.Equal(ReleaseStatus.Draft, (await releases.SingleAsync()).Status);
        Assert.Equal("Translate page", (await checklistItems.SingleAsync()).Text);
        Assert.Equal("Translator", (await releaseCredits.SingleAsync()).Position);
        Assert.Equal(new[] { "Alice", "Bob" }, (await teams.SingleAsync()).Members);
        Assert.Equal(
            FanSubTeamRegistrationStatus.Pending,
            (await teamRegistrationRequests.SingleAsync()).Status);
        Assert.Equal(
            FanSubTeamMemberAccountLinkStatus.Pending,
            (await teamMemberAccountLinks.SingleAsync()).Status);
        Assert.Equal(
            teamKey,
            await teamMemberAccountLinks.Select(link => EF.Property<Guid>(link, "TeamId")).SingleAsync());
        Assert.Equal(
            FanSubReleaseSubmissionStatus.Pending,
            (await releaseSubmissions.SingleAsync()).Status);
        Assert.Equal(teamKey, await releaseTeamMemberships
            .Select(membership => EF.Property<Guid>(membership, "TeamId"))
            .SingleAsync());
        Assert.Equal(workKey, await workTeamAssignments
            .Select(assignment => EF.Property<Guid>(assignment, "WorkId"))
            .SingleAsync());
        Assert.Equal(teamKey, await workTeamAssignments
            .Select(assignment => EF.Property<Guid>(assignment, "TeamId"))
            .SingleAsync());
        Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        Assert.False(context.Database.HasPendingModelChanges());

        var moduleDatabase = FanSubModule.Descriptor.Database.Match(
            () => throw new InvalidOperationException("FanSub module database descriptor is missing."),
            database => database);
        Assert.Equal(19, moduleDatabase.SoftDeletedEntities.Count);
        Assert.Contains(typeof(WorkGroup), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(CatalogLink), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(WikiPage), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(Release), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(ReleaseChecklistItem), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(ReleaseCredit), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(FanSubTeam), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(ReleaseTeamMembership), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(WorkTeamAssignment), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(ReleasePage), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(FanSubTeamMemberAccountLink), moduleDatabase.SoftDeletedEntities);
        Assert.Contains(typeof(Release), moduleDatabase.ContentRestrictedEntities);
        Assert.Contains(typeof(ReleaseChecklistItem), moduleDatabase.ContentRestrictedEntities);
        Assert.Contains(typeof(ReleaseCredit), moduleDatabase.ContentRestrictedEntities);
        Assert.Contains(typeof(ReleaseTeamMembership), moduleDatabase.ContentRestrictedEntities);
        Assert.Contains(typeof(WorkTeamAssignment), moduleDatabase.ContentRestrictedEntities);
        Assert.Contains(typeof(FanSubReleaseSubmission), moduleDatabase.ContentRestrictedEntities);
        Assert.Contains(typeof(Work), moduleDatabase.ContentRestrictedEntities);
        Assert.Contains(typeof(WorkGroup), moduleDatabase.ContentRestrictedEntities);
        Assert.Equal(12, moduleDatabase.ContentLocaleEditPolicies.Count);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, moduleDatabase.ContentLocaleEditPolicies[nameof(WorkGroup)]);
        Assert.Contains(typeof(WikiPage), moduleDatabase.ContentRestrictedEntities);
        Assert.Equal(FanSubModuleNames.WikiWriteGrant, moduleDatabase.ContentLocaleEditPolicies[nameof(WikiPage)]);
        Assert.Contains(nameof(IntellectualProperty), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(Work), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(WorkUnit), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(WorkRelationship), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(Release), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(ReleasePage), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(ReleaseChecklistItem), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(ReleaseCredit), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Contains(nameof(ReleaseTeamMembership), moduleDatabase.ContentLocaleEditPolicies.Keys);
        Assert.Equal(FanSubModuleNames.CatalogWriteGrant, moduleDatabase.ContentLocaleEditPolicies[nameof(WorkTeamAssignment)]);
    }

    [Fact]
    public async Task PublicIntellectualPropertyIsVisibleBeforePublicationAndIncludesItsHeaderImage()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        await context.Database.EnsureCreatedAsync();

        var propertyId = Guid.NewGuid();
        var headerImageId = Guid.NewGuid();
        var coverImageId = Guid.NewGuid();
        var property = new IntellectualProperty("Published work", string.Empty);
        context.Set<IntellectualProperty>().Add(property);
        context.Entry(property).StampVersionedKey(propertyId, 1);
        context.Entry(property).Property<Guid?>("HeaderImageId").CurrentValue = headerImageId;
        context.Entry(property).Property<Guid?>("CoverImageId").CurrentValue = coverImageId;

        var workId = Guid.NewGuid();
        var workCoverImageId = Guid.NewGuid();
        var work = new Work("Adaptation", string.Empty, WorkKind.Manga);
        context.Set<Work>().Add(work);
        context.Entry(work).StampVersionedKey(workId, 1);
        context.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        context.Entry(work).Property<Guid?>("CoverImageId").CurrentValue = workCoverImageId;

        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Volume 1", 1);
        context.Set<WorkUnit>().Add(unit);
        context.Entry(unit).StampVersionedKey(unitId, 1);
        context.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;

        var releaseId = Guid.NewGuid();
        var draft = new Release("en", ReleaseStatus.Draft, string.Empty);
        context.Set<Release>().Add(draft);
        context.Entry(draft).StampVersionedKey(releaseId, 1);
        context.Entry(draft).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        await context.SaveChangesAsync();

        var queries = new FanSubCatalogQueries(context);
        Assert.False((await queries.FindPublicIntellectualProperty(propertyId)).IsNone());

        var published = new Release("en", ReleaseStatus.Published, string.Empty);
        context.Set<Release>().Add(published);
        context.Entry(published).StampVersionedKey(releaseId, 2);
        context.Entry(published).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        await context.SaveChangesAsync();

        var visibleProperty = (await queries.FindPublicIntellectualProperty(propertyId))
            .Match(
                () => throw new InvalidOperationException("The published intellectual property was not visible."),
                value => value);
        Assert.Equal(headerImageId, visibleProperty.HeaderImageId);
        Assert.Equal(coverImageId, visibleProperty.CoverImageId);
        Assert.Equal(
            coverImageId,
            (await queries.FindIntellectualProperty(propertyId)).Match(
                () => throw new InvalidOperationException("The property was not found in the management query."),
                listing => listing.CoverImageId));
        Assert.Equal(
            workCoverImageId,
            (await queries.FindWork(workId)).Match(
                () => throw new InvalidOperationException("The work was not found in the management query."),
                listing => listing.CoverImageId));
    }

}
