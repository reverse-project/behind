using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database.Postgres;
using Behind.FanSub.Database;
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
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubCatalogIndexPersistenceTests
{
    [Fact]
    public async Task SqlitePublicIndexFiltersAndPages()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        await ExerciseIndex(context);
        await ExerciseCatalogFilters(context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresPublicIndexFiltersAndPages()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "fansub-index").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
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
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        await ExerciseIndex(context);
        await ExerciseCatalogFilters(context);
    }

    private static async Task ExerciseCatalogFilters(IFanSubContext module)
    {
        var db = module.Context;
        var alpha = AddProperty("Filter Alpha", WorkKind.Manga, WorkStatus.Active);
        var beta = AddProperty("Filter Beta", WorkKind.AnimeSeries, WorkStatus.Closed);
        var empty = AddProperty("Filter Empty", WorkKind.LightNovel, WorkStatus.Planned);
        var hiddenWork = AddProperty("Filter Hidden work", WorkKind.Manga, WorkStatus.Active);
        var hiddenRelease = AddProperty("Filter Hidden release", WorkKind.Manga, WorkStatus.Active);
        var localized = AddProperty("Filter Localized", WorkKind.Manga, WorkStatus.Active);
        var deleted = AddProperty("Filter Deleted", WorkKind.Manga, WorkStatus.Active);
        var deletedTeam = AddProperty("Filter Deleted team", WorkKind.Manga, WorkStatus.Active);
        var deletedRelease = AddProperty("Filter Deleted release", WorkKind.Manga, WorkStatus.Active);
        var staleMembership = AddProperty("Filter Stale membership", WorkKind.Manga, WorkStatus.Active);
        var draft = AddProperty("Filter Draft", WorkKind.Manga, WorkStatus.Active);
        var split = AddProperty("Filter Split", WorkKind.Manga, WorkStatus.Active);
        var splitWork = new Work("Other", "", WorkKind.AnimeSeries) { Status = WorkStatus.Closed };
        Add(splitWork, Guid.NewGuid());
        db.Entry(splitWork).Property<Guid>("IntellectualPropertyId").CurrentValue = split.PropertyId;
        var teamId = Guid.NewGuid();
        Add(new FanSubTeam("Filter Translators", "FLT", [], ""), teamId);
        Add(new FanSubTeam("Renamed Translators", "NEW", [], ""), teamId, 2);
        var secondTeamId = Guid.NewGuid();
        Add(new FanSubTeam("Another Team", "OTHER", [], ""), secondTeamId);
        var draftTeamId = Guid.NewGuid();
        Add(new FanSubTeam("Draft Team", "DRAFT", [], ""), draftTeamId);
        var deadTeamId = Guid.NewGuid();
        Add(new FanSubTeam("Filter Translators", "FLT", [], ""), deadTeamId);
        var genreId = Guid.NewGuid();
        Add(new Genre("Filter Adventure"), genreId);
        foreach (var owner in new[] { alpha, hiddenWork, hiddenRelease, localized, deleted, deletedTeam, staleMembership, draft })
        {
            var assignment = new WorkGenre();
            Add(assignment, Guid.NewGuid());
            db.Entry(assignment).Property<Guid>("WorkId").CurrentValue = owner.WorkId;
            db.Entry(assignment).Property<Guid>("GenreId").CurrentValue = genreId;
        }
        foreach (var owner in new[] { beta, empty })
        {
            var assignment = new IntellectualPropertyGenre();
            Add(assignment, Guid.NewGuid());
            db.Entry(assignment).Property<Guid>("IntellectualPropertyId").CurrentValue = owner.PropertyId;
            db.Entry(assignment).Property<Guid>("GenreId").CurrentValue = genreId;
        }
        foreach (var owner in new[] { alpha, beta, hiddenWork, hiddenRelease, localized, deleted, deletedTeam, deletedRelease, staleMembership })
        {
            var language = owner == hiddenWork ? "fr-FR"
                : owner == hiddenRelease ? "it-IT"
                : owner == localized ? "ja-JP"
                : owner == deletedRelease ? "es-ES"
                : "en-US";
            AddRelease(owner, ReleaseStatus.Published, locale: language);
            var membership = new ReleaseTeamMembership();
            Add(membership, Guid.NewGuid());
            db.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = owner.ReleaseId;
            db.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = owner == staleMembership ? 2 : 1;
            db.Entry(membership).Property<Guid>("TeamId").CurrentValue = owner == deletedTeam ? deadTeamId : teamId;
            db.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;
        }
        AddRelease(alpha, ReleaseStatus.Draft, 2, "de-DE");
        AddRelease(deletedRelease, ReleaseStatus.Draft, 2, "es-ES");
        AddRelease(draft, ReleaseStatus.Draft, locale: "pt-PT");
        var extraWorkId = Guid.NewGuid();
        var extraWork = new Work("Additional work", "", WorkKind.Manga);
        Add(extraWork, extraWorkId);
        db.Entry(extraWork).Property<Guid>("IntellectualPropertyId").CurrentValue = alpha.PropertyId;
        var extraUnitId = Guid.NewGuid();
        var extraUnit = new WorkUnit("Additional unit", 1);
        Add(extraUnit, extraUnitId);
        db.Entry(extraUnit).Property<Guid>("WorkId").CurrentValue = extraWorkId;
        var extraReleaseId = Guid.NewGuid();
        var extraRelease = new Release("hu-HU", ReleaseStatus.Published, "");
        Add(extraRelease, extraReleaseId);
        db.Entry(extraRelease).Property<Guid>("WorkUnitId").CurrentValue = extraUnitId;
        foreach (var releaseId in new[] { alpha.ReleaseId, alpha.ReleaseId })
        {
            var duplicateMembership = new ReleaseTeamMembership();
            Add(duplicateMembership, Guid.NewGuid());
            db.Entry(duplicateMembership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            db.Entry(duplicateMembership).Property<long>("ReleaseVersion").CurrentValue = 1;
            db.Entry(duplicateMembership).Property<Guid>("TeamId").CurrentValue = teamId;
            db.Entry(duplicateMembership).Property<long>("TeamVersion").CurrentValue = 1;
        }
        foreach (var (releaseId, version, participatingTeamId) in new[]
                 {
                     (extraReleaseId, 1L, secondTeamId),
                     (alpha.ReleaseId, 2L, draftTeamId)
                 })
        {
            var membership = new ReleaseTeamMembership();
            Add(membership, Guid.NewGuid());
            db.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            db.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = version;
            db.Entry(membership).Property<Guid>("TeamId").CurrentValue = participatingTeamId;
            db.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;
        }
        var draftMembership = new ReleaseTeamMembership();
        Add(draftMembership, Guid.NewGuid());
        db.Entry(draftMembership).Property<Guid>("ReleaseId").CurrentValue = draft.ReleaseId;
        db.Entry(draftMembership).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(draftMembership).Property<Guid>("TeamId").CurrentValue = teamId;
        db.Entry(draftMembership).Property<long>("TeamVersion").CurrentValue = 1;
        var assignmentOnly = new WorkTeamAssignment();
        Add(assignmentOnly, Guid.NewGuid());
        db.Entry(assignmentOnly).Property<Guid>("WorkId").CurrentValue = empty.WorkId;
        db.Entry(assignmentOnly).Property<Guid>("TeamId").CurrentValue = teamId;
        await db.SaveChangesAsync();
        await db.MarkSoftDeletedAsync(module.IntellectualProperties.OfKey(deleted.PropertyId));
        await db.MarkSoftDeletedAsync(module.FanSubTeams.OfKey(deadTeamId));
        await db.MarkSoftDeletedAsync(module.Releases.OfKey(deletedRelease.ReleaseId));
        await db.SaveChangesAsync();
        var restriction = Assert.IsAssignableFrom<IContentRestrictionContext>(db);
        restriction.HiddenContentIds = restriction.HiddenContentIds
            .Concat([hiddenWork.WorkId, hiddenRelease.ReleaseId]).ToArray();
        var locale = Assert.IsAssignableFrom<IContentLocaleContext>(db);
        locale.HiddenLocaleContentKeys = locale.HiddenLocaleContentKeys
            .Concat([$"{nameof(WorkUnit)}:{localized.UnitId:D}"]).ToArray();
        var queries = new FanSubCatalogQueries(module);
        var cardPage = Assert.IsType<JsonHttpResult<PublicCatalogResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(
                new DefaultHttpContext(), queries, page: 1, pageSize: 100, search: "Filter "));
        var cards = cardPage.Value!.Items.Items.ToDictionary(item => item.Id);
        Assert.Equal(["en-US", "hu-HU"], cards[alpha.PropertyId].Languages);
        Assert.Equal(
            [new PublicCatalogTeamResponse(secondTeamId, "Another Team", "OTHER"),
             new PublicCatalogTeamResponse(teamId, "Renamed Translators", "NEW")],
            cards[alpha.PropertyId].Teams);
        Assert.Equal(["en-US"], cards[deletedTeam.PropertyId].Languages);
        Assert.Empty(cards[deletedTeam.PropertyId].Teams);
        Assert.Empty(cards[staleMembership.PropertyId].Teams);
        foreach (var owner in new[] { empty, hiddenWork, hiddenRelease, localized, deletedRelease, draft })
        {
            Assert.Empty(cards[owner.PropertyId].Languages);
            Assert.Empty(cards[owner.PropertyId].Teams);
        }
        Assert.DoesNotContain(deleted.PropertyId, cards.Keys);
        var pagedCards = Assert.IsType<JsonHttpResult<PublicCatalogResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(
                new DefaultHttpContext(), queries, page: 1, pageSize: 1, search: "Filter "));
        Assert.Equal(alpha.PropertyId, Assert.Single(pagedCards.Value!.Items.Items).Id);
        Assert.Equal(["en-US", "hu-HU"], pagedCards.Value.Items.Items[0].Languages);
        var filteredCards = Assert.IsType<JsonHttpResult<PublicCatalogResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(
                new DefaultHttpContext(), queries, page: 1, pageSize: 1, search: "Filter ", team: "FLT"));
        Assert.Equal([secondTeamId, teamId],
            Assert.Single(filteredCards.Value!.Items.Items).Teams.Select(team => team.Id));
        var teamFilter = new PublicCatalogFilters(Some(" FLT "), None, None, None);
        var teamPage = await List(teamFilter, 1, 1);
        Assert.Equal(2, teamPage.Total);
        Assert.Equal(alpha.PropertyId, Assert.Single(teamPage.Results.GetOrElse([])).Id);
        Assert.Equal(beta.PropertyId, Assert.Single((await List(teamFilter, 2, 1)).Results.GetOrElse([])).Id);
        Assert.Empty((await List(teamFilter, int.MaxValue, 100)).Results.GetOrElse([]));
        var renamedCode = await List(teamFilter with { Team = Some(" new ") });
        Assert.Equal(2, renamedCode.Total);
        Assert.Equal([alpha.PropertyId, beta.PropertyId], renamedCode.Results.GetOrElse([]).Select(item => item.Id));
        var renamedName = await List(teamFilter with { Team = Some(" renamed translators ") });
        Assert.Equal(2, renamedName.Total);
        Assert.Equal([alpha.PropertyId, beta.PropertyId], renamedName.Results.GetOrElse([]).Select(item => item.Id));
        Assert.DoesNotContain(deletedRelease.PropertyId,
            renamedName.Results.GetOrElse([]).Select(item => item.Id));
        Assert.Contains(deletedRelease.PropertyId,
            (await List(new PublicCatalogFilters(None, None, Some(WorkKind.Manga), Some(WorkStatus.Active))))
            .Results.GetOrElse([]).Select(item => item.Id));
        Assert.Equal(1, (await List(teamFilter with
        {
            Genre = Some(" adventure "), Kind = Some(WorkKind.Manga), Status = Some(WorkStatus.Active)
        })).Total);
        Assert.Equal(0, (await List(teamFilter with { Genre = Some("missing") })).Total);
        Assert.Equal(0, (await List(teamFilter with { Kind = Some(WorkKind.Manga), Status = Some(WorkStatus.Closed) })).Total);
        Assert.Equal(1, (await List(new PublicCatalogFilters(None, Some("Adventure"), Some(WorkKind.LightNovel), Some(WorkStatus.Planned)))).Total);
        Assert.DoesNotContain(hiddenWork.PropertyId,
            (await List(new PublicCatalogFilters(None, Some("Adventure"), None, None))).Results.GetOrElse([]).Select(item => item.Id));
        Assert.DoesNotContain(split.PropertyId,
            (await List(new PublicCatalogFilters(None, None, Some(WorkKind.Manga), Some(WorkStatus.Closed)))).Results.GetOrElse([]).Select(item => item.Id));
        var searched = await queries.ListPublicIntellectualProperties(
            new ListRequest(new Flipper(1, 10), Some("Filter Beta"), None), default, teamFilter);
        Assert.Equal(beta.PropertyId, Assert.Single(searched.Results.GetOrElse([])).Id);

        var crossWork = AddProperty("Same work split", WorkKind.Manga, WorkStatus.Active);
        var otherWorkId = Guid.NewGuid();
        var otherWork = new Work("Other work", "", WorkKind.AnimeSeries) { Status = WorkStatus.Closed };
        Add(otherWork, otherWorkId);
        db.Entry(otherWork).Property<Guid>("IntellectualPropertyId").CurrentValue = crossWork.PropertyId;
        var otherGenre = new WorkGenre();
        Add(otherGenre, Guid.NewGuid());
        db.Entry(otherGenre).Property<Guid>("WorkId").CurrentValue = otherWorkId;
        db.Entry(otherGenre).Property<Guid>("GenreId").CurrentValue = genreId;
        AddRelease(crossWork, ReleaseStatus.Published);
        var crossMembership = new ReleaseTeamMembership();
        Add(crossMembership, Guid.NewGuid());
        db.Entry(crossMembership).Property<Guid>("ReleaseId").CurrentValue = crossWork.ReleaseId;
        db.Entry(crossMembership).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(crossMembership).Property<Guid>("TeamId").CurrentValue = teamId;
        db.Entry(crossMembership).Property<long>("TeamVersion").CurrentValue = 1;
        var noWorksId = Guid.NewGuid();
        Add(new IntellectualProperty("Same work no works", ""), noWorksId);
        var noWorksGenre = new IntellectualPropertyGenre();
        Add(noWorksGenre, Guid.NewGuid());
        db.Entry(noWorksGenre).Property<Guid>("IntellectualPropertyId").CurrentValue = noWorksId;
        db.Entry(noWorksGenre).Property<Guid>("GenreId").CurrentValue = genreId;
        await db.SaveChangesAsync();

        Assert.Empty((await ListSameWork(teamFilter with { Kind = Some(WorkKind.AnimeSeries) }))
            .Results.GetOrElse([]).Select(item => item.Name));
        Assert.Equal(0, (await ListSameWork(teamFilter with { Status = Some(WorkStatus.Closed) })).Total);
        Assert.Equal(0, (await ListSameWork(teamFilter with { Genre = Some("Adventure") })).Total);
        Assert.Equal(0, (await ListSameWork(new PublicCatalogFilters(
            None, Some("Adventure"), Some(WorkKind.Manga), None))).Total);
        Assert.Equal(0, (await ListSameWork(new PublicCatalogFilters(
            None, Some("Adventure"), None, Some(WorkStatus.Active)))).Total);
        Assert.Equal(0, (await ListSameWork(teamFilter with
        {
            Genre = Some("Adventure"), Kind = Some(WorkKind.Manga), Status = Some(WorkStatus.Active)
        })).Total);
        Assert.Equal(crossWork.PropertyId, Assert.Single((await ListSameWork(new PublicCatalogFilters(
            None, Some("Adventure"), Some(WorkKind.AnimeSeries), Some(WorkStatus.Closed))))
            .Results.GetOrElse([])).Id);
        var genreOnly = await ListSameWork(new PublicCatalogFilters(None, Some("Adventure"), None, None));
        Assert.Equal(2, genreOnly.Total);
        Assert.Contains(noWorksId, genreOnly.Results.GetOrElse([]).Select(item => item.Id));
        var inheritedMatch = new IntellectualPropertyGenre();
        Add(inheritedMatch, Guid.NewGuid());
        db.Entry(inheritedMatch).Property<Guid>("IntellectualPropertyId").CurrentValue = crossWork.PropertyId;
        db.Entry(inheritedMatch).Property<Guid>("GenreId").CurrentValue = genreId;
        await db.SaveChangesAsync();
        var combined = teamFilter with
        {
            Genre = Some("Adventure"), Kind = Some(WorkKind.Manga), Status = Some(WorkStatus.Active)
        };
        Assert.Equal(crossWork.PropertyId,
            Assert.Single((await ListSameWork(combined)).Results.GetOrElse([])).Id);
        restriction.HiddenContentIds = restriction.HiddenContentIds.Concat([crossWork.WorkId]).ToArray();
        Assert.Equal(0, (await ListSameWork(combined)).Total);

        Task<PagedResult<IntellectualPropertyListing>> ListSameWork(PublicCatalogFilters filters) =>
            queries.ListPublicIntellectualProperties(
                new ListRequest(new Flipper(1, 100), Some("Same work"), None), default, filters);

        Task<PagedResult<IntellectualPropertyListing>> List(PublicCatalogFilters filters, int page = 1, int size = 100) =>
            queries.ListPublicIntellectualProperties(
                new ListRequest(new Flipper(page, size), Some("Filter "), None), default, filters);

        void Add<T>(T entity, Guid id, long version = 1) where T : class
        {
            db.Set<T>().Add(entity);
            db.Entry(entity).StampVersionedKey(id, version);
        }

        (Guid PropertyId, Guid WorkId, Guid UnitId, Guid ReleaseId) AddProperty(
            string name, WorkKind kind, WorkStatus status)
        {
            var propertyId = Guid.NewGuid();
            Add(new IntellectualProperty(name, ""), propertyId);
            var workId = Guid.NewGuid();
            var work = new Work(name, "", kind) { Status = status };
            Add(work, workId);
            db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
            var unitId = Guid.NewGuid();
            var unit = new WorkUnit("Unit", 1);
            Add(unit, unitId);
            db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
            return (propertyId, workId, unitId, Guid.NewGuid());
        }

        void AddRelease((Guid PropertyId, Guid WorkId, Guid UnitId, Guid ReleaseId) owner,
            ReleaseStatus status, long version = 1, string locale = "en-US")
        {
            var release = new Release(locale, status, "");
            Add(release, owner.ReleaseId, version);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = owner.UnitId;
        }
    }

    private static async Task ExerciseIndex(IFanSubContext module)
    {
        var db = module.Context;
        var alphaCoverId = Guid.NewGuid();
        var alpha = AddProperty("Alpha", ReleaseStatus.Published);
        var alpine = AddProperty("Alpine", ReleaseStatus.Published);
        var beta = AddProperty("Beta", ReleaseStatus.Published);
        var restricted = AddProperty("Restricted", ReleaseStatus.Published);
        var localized = AddProperty("Localized", ReleaseStatus.Published);
        var hiddenProperty = AddProperty("Hidden property", ReleaseStatus.Draft);
        var removed = AddProperty("Removed", ReleaseStatus.Published);
        var draft = AddProperty("Draft only", ReleaseStatus.Draft);
        var empty = new IntellectualProperty("Empty", "No works");
        var emptyId = Guid.NewGuid();
        db.Set<IntellectualProperty>().Add(empty);
        db.Entry(empty).StampVersionedKey(emptyId, 1);
        var link = new CatalogLink(CatalogLinkKind.ExternalReference, "Reference", "https://example.org/");
        db.Set<CatalogLink>().Add(link);
        db.Entry(link).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(link).Property<int>("OwnerScope").CurrentValue = (int)CatalogLinkOwnerScope.IntellectualProperty;
        db.Entry(link).Property<Guid>("OwnerId").CurrentValue = draft.PropertyId;
        AddAlias(CatalogAliasOwnerScope.IntellectualProperty, alpha.PropertyId, "Alpha alias");
        AddAlias(CatalogAliasOwnerScope.Work, alpha.WorkId, "Alpha work alias");
        AddAlias(CatalogAliasOwnerScope.Work, hiddenProperty.WorkId, "Hidden work alias");
        AddRelationship(alpha.WorkId, beta.WorkId, WorkRelationshipKind.Sequel);
        AddRelationship(alpha.WorkId, hiddenProperty.WorkId, WorkRelationshipKind.SourceWork);
        var inheritedGenreId = AddGenre("Adventure");
        var directGenreId = AddGenre("Mystery");
        var inheritedGenre = new IntellectualPropertyGenre();
        db.Set<IntellectualPropertyGenre>().Add(inheritedGenre);
        db.Entry(inheritedGenre).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(inheritedGenre).Property<Guid>("IntellectualPropertyId").CurrentValue = alpha.PropertyId;
        db.Entry(inheritedGenre).Property<Guid>("GenreId").CurrentValue = inheritedGenreId;
        var directGenre = new WorkGenre();
        db.Set<WorkGenre>().Add(directGenre);
        db.Entry(directGenre).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(directGenre).Property<Guid>("WorkId").CurrentValue = alpha.WorkId;
        db.Entry(directGenre).Property<Guid>("GenreId").CurrentValue = directGenreId;
        var secondRelease = AddRelease(alpha.UnitId, ReleaseStatus.Published);
        var hiddenRelease = AddRelease(alpha.UnitId, ReleaseStatus.Published);
        var latestDraft = new Release("en-US", ReleaseStatus.Draft, "");
        db.Set<Release>().Add(latestDraft);
        db.Entry(latestDraft).StampVersionedKey(alpha.ReleaseId, 2);
        db.Entry(latestDraft).Property<Guid>("WorkUnitId").CurrentValue = alpha.UnitId;
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.MarkSoftDeletedAsync(module.IntellectualProperties.OfKey(removed.PropertyId)));
        await db.SaveChangesAsync();
        var restriction = Assert.IsAssignableFrom<IContentRestrictionContext>(db);
        restriction.HiddenContentIds = [restricted.PropertyId, hiddenRelease];
        var locale = Assert.IsAssignableFrom<IContentLocaleContext>(db);
        locale.IncludeAllContentLocales = false;
        locale.HiddenLocaleContentKeys =
            [$"{nameof(WorkUnit)}:{localized.UnitId:D}", $"{nameof(IntellectualProperty)}:{hiddenProperty.PropertyId:D}"];

        var queries = new FanSubCatalogQueries(module);
        Assert.Empty(await queries.ListPublicCatalogCardData([]));
        var first = await queries.ListPublicIntellectualProperties(new ListRequest(new Flipper(1, 2), None, None));
        Assert.Equal(6, first.Total);
        Assert.Equal(["Alpha", "Alpine"], first.Results.GetOrElse([]).Select(item => item.Name));
        var second = await queries.ListPublicIntellectualProperties(new ListRequest(new Flipper(2, 2), None, None));
        Assert.Equal([beta.PropertyId, draft.PropertyId], second.Results.GetOrElse([]).Select(item => item.Id));
        Assert.Empty(await queries.ResolvePublicIntellectualProperties([]));
        var resolved = await queries.ResolvePublicIntellectualProperties(
            [draft.PropertyId, removed.PropertyId, restricted.PropertyId, hiddenProperty.PropertyId, alpine.PropertyId, alpha.PropertyId]);
        Assert.Equal([alpha.PropertyId, alpine.PropertyId], resolved.Select(item => item.Id));
        Assert.Empty(await queries.SearchPublicIntellectualProperties("  ", 10));
        Assert.Equal([alpha.PropertyId, alpine.PropertyId],
            (await queries.SearchPublicIntellectualProperties(" ALP ", 10)).Select(item => item.Id));
        Assert.Equal(alpha.PropertyId, Assert.Single(await queries.SearchPublicIntellectualProperties("alp", 0)).Id);
        Assert.Empty(await queries.SearchPublicIntellectualProperties("restricted", 10));
        Assert.Empty(await queries.SearchPublicIntellectualProperties("hidden property", 10));
        Assert.Empty(await queries.SearchPublicIntellectualProperties("removed", 10));
        Assert.Empty(await queries.SearchPublicIntellectualProperties("draft only", 10));
        var search = await queries.ListPublicIntellectualProperties(
            new ListRequest(new Flipper(1, 10), Some(" ALP "), None));
        Assert.Equal(2, search.Total);
        Assert.Equal([alpha.PropertyId, alpine.PropertyId], search.Results.GetOrElse([]).Select(item => item.Id));
        var noMatch = await queries.ListPublicIntellectualProperties(
            new ListRequest(new Flipper(1, 10), Some("draft"), None));
        Assert.Equal(1, noMatch.Total);
        Assert.Equal(draft.PropertyId, Assert.Single(noMatch.Results.GetOrElse([])).Id);
        Assert.Equal(emptyId, (await queries.FindPublicIntellectualProperty(emptyId)).ToNullable()!.Id);
        Assert.Equal(draft.PropertyId, (await queries.FindPublicIntellectualProperty(draft.PropertyId)).ToNullable()!.Id);
        Assert.True((await queries.FindPublicIntellectualProperty(restricted.PropertyId)).IsNone());
        Assert.True((await queries.FindPublicIntellectualProperty(removed.PropertyId)).IsNone());
        Assert.True((await queries.FindPublicIntellectualProperty(hiddenProperty.PropertyId)).IsNone());
        Assert.Empty((await queries.FindPublicIntellectualPropertyCatalog(emptyId))
            .ToNullable()!.Works);
        Assert.True((await queries.FindPublicIntellectualPropertyCatalog(hiddenProperty.PropertyId)).IsNone());
        var catalog = (await queries.FindPublicIntellectualPropertyCatalog(alpha.PropertyId)).ToNullable()!;
        Assert.Equal(["Alpha alias"], catalog.Aliases);
        Assert.Equal(["Adventure"], catalog.Genres);
        var publicWork = Assert.Single(catalog.Works);
        Assert.Equal(alpha.WorkId, publicWork.Id);
        Assert.Equal(alphaCoverId, publicWork.CoverImageId);
        Assert.Equal("Alpha work", publicWork.Name);
        Assert.Equal(["Alpha work alias"], publicWork.Aliases);
        Assert.Equal(["Adventure", "Mystery"], publicWork.Genres);
        var relatedWork = Assert.Single(publicWork.Relationships);
        Assert.Equal("Beta work", relatedWork.RelatedWorkName);
        Assert.Equal(beta.PropertyId, relatedWork.RelatedIntellectualPropertyId);
        var publicUnit = Assert.Single(publicWork.Units);
        Assert.Equal("Alpha unit", publicUnit.Name);
        Assert.Equal(
            new[] { alpha.ReleaseId, secondRelease }.Order(),
            publicUnit.Releases.Select(release => release.Id).Order());
        var farPage = await queries.ListPublicIntellectualProperties(
            new ListRequest(new Flipper(int.MaxValue, 100), None, None));
        Assert.Equal(6, farPage.Total);
        Assert.Empty(farPage.Results.GetOrElse([]));

        var releases = await queries.ListPublicReleases(alpha.PropertyId, new Flipper(1, 1));
        var nextRelease = await queries.ListPublicReleases(alpha.PropertyId, new Flipper(2, 1));
        Assert.Equal(2, releases.Total);
        Assert.Equal(2, nextRelease.Total);
        Assert.Equal(new[] { alpha.ReleaseId, secondRelease }.Order(),
            releases.Results.GetOrElse([]).Concat(nextRelease.Results.GetOrElse([])).Select(item => item.Id));
        Assert.All(releases.Results.GetOrElse([]).Concat(nextRelease.Results.GetOrElse([])),
            release => Assert.Equal(1, release.Version));
        Assert.Empty((await queries.ListPublicReleases(restricted.PropertyId, new Flipper(1, 10))).Results.GetOrElse([]));
        Assert.Empty((await queries.ListPublicReleases(localized.PropertyId, new Flipper(1, 10))).Results.GetOrElse([]));
        Assert.Empty((await queries.ListPublicReleases(removed.PropertyId, new Flipper(1, 10))).Results.GetOrElse([]));
        Assert.Empty((await queries.ListPublicReleases(alpha.PropertyId, new Flipper(int.MaxValue, 100))).Results.GetOrElse([]));
        Assert.Empty((await queries.ListPublicReleases(draft.PropertyId, new Flipper(1, 10))).Results.GetOrElse([]));
        Assert.Empty(await queries.ResolvePublicReleases([]));
        var resolvedReleases = await queries.ResolvePublicReleases(
            [alpha.ReleaseId, secondRelease, hiddenRelease, restricted.ReleaseId, localized.ReleaseId, draft.ReleaseId]);
        Assert.Equal(new[] { alpha.ReleaseId, secondRelease }.Order(),
            resolvedReleases.Select(item => item.Id).Order());
        Assert.Empty(await queries.SearchPublicReleases("  ", 10));
        Assert.Equal(new[] { alpha.ReleaseId, secondRelease }.Order(),
            (await queries.SearchPublicReleases(" ALPHA ", 10)).Select(item => item.Id).Order());
        Assert.Single(await queries.SearchPublicReleases("alpha", 0));
        Assert.Empty(await queries.SearchPublicReleases("restricted", 10));
        Assert.Empty(await queries.SearchPublicReleases("draft only", 10));
        Assert.True((await queries.GetReleaseChecklistProgress(beta.ReleaseId, 1)).IsNone());
        Assert.Equal(0, (await queries.ListReleaseCredits(Guid.NewGuid(), 1,
            new ListRequest(new Flipper(1, 10), None, None))).Total);
        var favourites = new FanSubFavourites(module);
        var userId = Guid.NewGuid();
        Assert.True(await favourites.IsVisible(FanSubFavouriteKinds.IntellectualProperty, draft.PropertyId));
        Assert.False(await favourites.IsVisible(FanSubFavouriteKinds.IntellectualProperty, restricted.PropertyId));
        Assert.False(await favourites.IsVisible(FanSubFavouriteKinds.IntellectualProperty, hiddenProperty.PropertyId));
        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(http).Returns(Some(userId));
        Assert.IsType<NoContent>(await FanSubFavouriteEndpoints.Add(
            FanSubFavouriteKinds.IntellectualProperty, draft.PropertyId, http, identity, favourites));
        var favourite = Assert.Single(await favourites.ListForUser(userId));
        Assert.Equal(draft.PropertyId, favourite.Id);
        Assert.True(favourite.ReleaseId.IsNone());
        var links = Assert.IsType<JsonHttpResult<CatalogLinksResponse>>(await FanSubCatalogLinkEndpoints.ListPublic(
            FanSubFavouriteKinds.IntellectualProperty, draft.PropertyId, http, favourites,
            new FanSubCatalogLinkQueries(module)));
        Assert.Equal("Reference", Assert.Single(links.Value!.Items.Items).Label);
        var emptyReleases = Assert.IsType<JsonHttpResult<PublicCatalogReleasesResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicReleases(draft.PropertyId, http, queries));
        Assert.Empty(emptyReleases.Value!.Items.Items);

        var prequelId = AddRelationship(alpha.WorkId, alpine.WorkId, WorkRelationshipKind.Prequel);
        var reverseId = AddRelationship(beta.WorkId, alpha.WorkId, WorkRelationshipKind.Adaptation);
        await db.SaveChangesAsync();
        var searchRelations = new ListRequest(new Flipper(1, 1), Some(" BeTa "), None);
        Assert.Equal(0, (await queries.ListWorkRelationships(Guid.NewGuid(), searchRelations)).Total);
        Assert.Equal(0, (await queries.ListWorkRelationships(
            Guid.NewGuid(), searchRelations, includeLifecycleTokens: true)).Total);
        var betaRelations = await queries.ListWorkRelationships(alpha.WorkId, searchRelations);
        Assert.Equal(2, betaRelations.Total);
        Assert.Equal(beta.WorkId, Assert.Single(betaRelations.Results.GetOrElse([])).TargetWorkId);
        var secondBetaPage = await queries.ListWorkRelationships(alpha.WorkId,
            new ListRequest(new Flipper(2, 1), Some(" BeTa "), None));
        Assert.Equal(reverseId, Assert.Single(secondBetaPage.Results.GetOrElse([])).Id);
        var filteredRelations = await queries.ListWorkRelationships(alpha.WorkId,
            new ListRequest(new Flipper(1, 1), Some(" ALPINE "), None),
            kind: Some(WorkRelationshipKind.Prequel));
        Assert.Equal(1, filteredRelations.Total);
        Assert.Equal(prequelId, Assert.Single(filteredRelations.Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListWorkRelationships(alpha.WorkId,
            new ListRequest(new Flipper(1, 1), Some(" ALPINE "), None),
            kind: Some(WorkRelationshipKind.Sequel))).Total);
        restriction.HiddenContentIds = [beta.WorkId];
        Assert.Equal(0, (await queries.ListWorkRelationships(alpha.WorkId, searchRelations)).Total);

        (Guid PropertyId, Guid WorkId, Guid UnitId, Guid ReleaseId) AddProperty(
            string name,
            ReleaseStatus status)
        {
            var property = new IntellectualProperty(name, "Description");
            var propertyId = Guid.NewGuid();
            db.Set<IntellectualProperty>().Add(property);
            db.Entry(property).StampVersionedKey(propertyId, 1);
            var work = new Work(name + " work", "", WorkKind.Manga);
            var workId = Guid.NewGuid();
            db.Set<Work>().Add(work);
            db.Entry(work).StampVersionedKey(workId, 1);
            db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
            if (name == "Alpha")
            {
                db.Entry(work).Property<Guid?>("CoverImageId").CurrentValue = alphaCoverId;
            }
            var unit = new WorkUnit(name + " unit", 1);
            var unitId = Guid.NewGuid();
            db.Set<WorkUnit>().Add(unit);
            db.Entry(unit).StampVersionedKey(unitId, 1);
            db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
            return (propertyId, workId, unitId, AddRelease(unitId, status));
        }

        void AddAlias(CatalogAliasOwnerScope scope, Guid ownerId, string name)
        {
            var alias = new CatalogAlias(name);
            db.Set<CatalogAlias>().Add(alias);
            db.Entry(alias).StampVersionedKey(Guid.NewGuid(), 1);
            db.Entry(alias).Property<string>("OwnerScope").CurrentValue = scope.ToString();
            db.Entry(alias).Property<Guid>("OwnerId").CurrentValue = ownerId;
        }

        Guid AddRelationship(Guid sourceWorkId, Guid targetWorkId, WorkRelationshipKind kind)
        {
            var relationship = new WorkRelationship(kind);
            db.Set<WorkRelationship>().Add(relationship);
            var id = Guid.NewGuid();
            db.Entry(relationship).StampVersionedKey(id, 1);
            db.Entry(relationship).Property<Guid>("SourceWorkId").CurrentValue = sourceWorkId;
            db.Entry(relationship).Property<Guid>("TargetWorkId").CurrentValue = targetWorkId;
            return id;
        }

        Guid AddGenre(string name)
        {
            var genre = new Genre(name);
            var genreId = Guid.NewGuid();
            db.Set<Genre>().Add(genre);
            db.Entry(genre).StampVersionedKey(genreId, 1);
            return genreId;
        }

        Guid AddRelease(Guid unitId, ReleaseStatus status)
        {
            var release = new Release("en-US", status, "");
            var id = Guid.NewGuid();
            db.Set<Release>().Add(release);
            db.Entry(release).StampVersionedKey(id, 1);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
            return id;
        }
    }
}
