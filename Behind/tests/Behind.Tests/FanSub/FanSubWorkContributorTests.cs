using System.Collections.Immutable;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database.Postgres;
using Behind.FanSub.Common;
using Behind.FanSub.Database;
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
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Testcontainers.PostgreSql;

namespace Behind.Tests.FanSub;

public sealed class FanSubWorkContributorTests
{
    [Fact]
    public async Task RouteRequiresCatalogReadAndModuleMetadata()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddFanSub();
        builder.Services.AddSingleton(Substitute.For<IModuleUsers>());
        builder.Services.AddSingleton(Substitute.For<IModuleIdentity>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        builder.Services.AddSingleton(Substitute.For<IContentLinks>());
        builder.Services.AddAuthorization();
        await using var application = builder.Build();
        application.UseFanSub();
        var endpoint = Assert.Single(((IEndpointRouteBuilder)application).DataSources
            .SelectMany(source => source.Endpoints).OfType<RouteEndpoint>(),
            item => item.RoutePattern.RawText ==
                    "/fansub/catalog/intellectual-properties/{propertyId:guid}/works/{workId:guid}/contributors");
        Assert.Contains(endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>(),
            data => data.Policy == FanSubModuleNames.CatalogReadGrant);
        Assert.NotNull(endpoint.Metadata.GetMetadata<ModuleEndpoint>());
    }

    [Fact]
    public async Task SqliteContributorsRespectVisibilityAndVersions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        await Exercise(context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresContributorsRespectVisibilityAndVersions()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "fansub-contributors").Build();
        await postgres.StartAsync();
        await using (var core = new CoreContextPostgres(
                         new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options))
        {
            await core.Database.MigrateAsync();
        }
        await using (var module = new FanSubContextPostgres(
                         new DbContextOptionsBuilder<FanSubContextPostgres>()
                             .UseNpgsql(postgres.GetConnectionString(),
                                 provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable)).Options))
        {
            await module.Database.MigrateAsync();
        }
        await using var context = new WebContextPostgres(
            new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options,
            WebToolsModules.Catalog);
        await Exercise(context);
    }

    private static async Task Exercise(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var secondId = Guid.NewGuid();
        var draftId = Guid.NewGuid();
        var restrictedId = Guid.NewGuid();
        var localizedId = Guid.NewGuid();
        var deletedId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var assignmentTeamId = Guid.NewGuid();
        var deletedTeamId = Guid.NewGuid();
        var hiddenTeamId = Guid.NewGuid();
        var deletedCreditId = Guid.NewGuid();
        var deletedMembershipId = Guid.NewGuid();
        var emptyWorkId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        Add(new IntellectualProperty("Property", ""), propertyId);
        var work = Add(new Work("Work", "", WorkKind.Manga), workId);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var emptyWork = Add(new Work("Empty", "", WorkKind.Manga), emptyWorkId);
        db.Entry(emptyWork).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unit = Add(new WorkUnit("Unit", 1), unitId);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        AddRelease(releaseId, 1, ReleaseStatus.Published);
        AddRelease(releaseId, 2, ReleaseStatus.Draft);
        AddRelease(secondId, 1, ReleaseStatus.Published);
        AddRelease(secondId, 2, ReleaseStatus.Published);
        AddRelease(draftId, 1, ReleaseStatus.Draft);
        AddRelease(restrictedId, 1, ReleaseStatus.Published);
        AddRelease(localizedId, 1, ReleaseStatus.Published);
        AddRelease(deletedId, 1, ReleaseStatus.Published);
        Add(new FanSubTeam("Team", "T", ImmutableArray<string>.Empty, ""), teamId);
        Add(new FanSubTeam("Authorization only", "AUTH", ImmutableArray<string>.Empty, ""), assignmentTeamId);
        Add(new FanSubTeam("Deleted membership", "DEL", ImmutableArray<string>.Empty, ""), deletedTeamId);
        Add(new FanSubTeam("Hidden release team", "HIDDEN", ImmutableArray<string>.Empty, ""), hiddenTeamId);
        var assignment = Add(new WorkTeamAssignment(), Guid.NewGuid());
        db.Entry(assignment).Property<Guid>("WorkId").CurrentValue = workId;
        db.Entry(assignment).Property<Guid>("TeamId").CurrentValue = assignmentTeamId;
        AddMembership(releaseId, 1);
        AddMembership(secondId, 2);
        var hiddenMembership = Add(new ReleaseTeamMembership(), Guid.NewGuid());
        db.Entry(hiddenMembership).Property<Guid>("ReleaseId").CurrentValue = restrictedId;
        db.Entry(hiddenMembership).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(hiddenMembership).Property<Guid>("TeamId").CurrentValue = hiddenTeamId;
        db.Entry(hiddenMembership).Property<long>("TeamVersion").CurrentValue = 1;
        var invalidMembership = Add(new ReleaseTeamMembership(), Guid.NewGuid());
        db.Entry(invalidMembership).Property<Guid>("ReleaseId").CurrentValue = secondId;
        db.Entry(invalidMembership).Property<long>("ReleaseVersion").CurrentValue = 2;
        db.Entry(invalidMembership).Property<Guid>("TeamId").CurrentValue = assignmentTeamId;
        db.Entry(invalidMembership).Property<long>("TeamVersion").CurrentValue = 999;
        var deletedMembership = Add(new ReleaseTeamMembership(), deletedMembershipId);
        db.Entry(deletedMembership).Property<Guid>("ReleaseId").CurrentValue = secondId;
        db.Entry(deletedMembership).Property<long>("ReleaseVersion").CurrentValue = 2;
        db.Entry(deletedMembership).Property<Guid>("TeamId").CurrentValue = deletedTeamId;
        db.Entry(deletedMembership).Property<long>("TeamVersion").CurrentValue = 1;
        AddCredit(releaseId, 1, "Alice", "Translator", accountId);
        AddCredit(secondId, 2, "Alice", "Translator", accountId);
        AddCredit(secondId, 2, "Alice", "Editor", null);
        AddCredit(secondId, 1, "Old version", "Hidden", null);
        AddCredit(releaseId, 2, "Draft version", "Hidden", null);
        AddCredit(draftId, 1, "Draft", "Hidden", null);
        AddCredit(restrictedId, 1, "Age hidden", "Hidden", null);
        AddCredit(localizedId, 1, "Locale hidden", "Hidden", null);
        AddCredit(deletedId, 1, "Deleted", "Hidden", null);
        var deletedCredit = Add(new ReleaseCredit("Deleted credit", "Hidden", ReleaseCreditScope.Release), deletedCreditId);
        db.Entry(deletedCredit).Property<Guid>("ReleaseId").CurrentValue = secondId;
        db.Entry(deletedCredit).Property<long>("ReleaseVersion").CurrentValue = 2;
        db.Entry(deletedCredit).Property<Guid>("OwnerId").CurrentValue = secondId;
        db.Entry(deletedCredit).Property<string>("OwnerScope").CurrentValue = ReleaseCreditScope.Release.ToString();
        await db.SaveChangesAsync();
        await db.MarkSoftDeletedAsync(module.Releases.OfKey(deletedId));
        await db.MarkSoftDeletedAsync(module.ReleaseCredits.OfKey(deletedCreditId));
        await db.MarkSoftDeletedAsync(module.ReleaseTeamMemberships.OfKey(deletedMembershipId));
        await db.SaveChangesAsync();
        var restrictions = Assert.IsAssignableFrom<IContentRestrictionContext>(db);
        restrictions.HiddenContentIds = [restrictedId];
        var locale = Assert.IsAssignableFrom<IContentLocaleContext>(db);
        locale.IncludeAllContentLocales = false;
        locale.HiddenLocaleContentKeys = [$"{nameof(Release)}:{localizedId:D}"];

        var queries = new FanSubWorkContributorQueries(module);
        var result = (await queries.Find(propertyId, workId)).ToNullable()!;
        var team = Assert.Single(result.Teams);
        Assert.Equal(teamId, team.Id);
        Assert.Equal("Team", team.Name);
        var catalogQueries = new FanSubCatalogQueries(module);
        var card = Assert.Single(await catalogQueries.ListPublicCatalogCardData([propertyId]));
        Assert.Equal(["en-US"], card.Languages);
        Assert.Equal(result.Teams, card.Teams);
        Assert.Equal(2, result.Credits.Count);
        Assert.Contains(result.Credits, credit => credit.PersonName == "Alice" && credit.Position == "Translator" && credit.AccountId == accountId);
        Assert.Contains(result.Credits, credit => credit.PersonName == "Alice" && credit.Position == "Editor" && credit.AccountId is null);
        Assert.True((await queries.Find(Guid.NewGuid(), workId)).IsNone());
        Assert.True((await queries.Find(propertyId, Guid.NewGuid())).IsNone());
        var empty = (await queries.Find(propertyId, emptyWorkId)).ToNullable()!;
        Assert.Empty(empty.Teams);
        Assert.Empty(empty.Credits);
        var http = new DefaultHttpContext();
        var response = Assert.IsType<JsonHttpResult<PublicWorkContributorsResponse>>(
            await FanSubWorkContributorEndpoints.List(propertyId, workId, http, queries));
        Assert.Equal("no-store", http.Response.Headers.CacheControl.ToString());
        var json = JsonSerializer.Serialize(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("\"accountId\":null", json);
        Assert.IsType<NotFound>(await FanSubWorkContributorEndpoints.List(Guid.NewGuid(), workId, http, queries));
        restrictions.HiddenContentIds = [propertyId];
        Assert.True((await queries.Find(propertyId, workId)).IsNone());
        Assert.Empty(Assert.Single(await catalogQueries.ListPublicCatalogCardData([propertyId])).Teams);
        restrictions.HiddenContentIds = [workId];
        Assert.True((await queries.Find(propertyId, workId)).IsNone());
        Assert.Empty(Assert.Single(await catalogQueries.ListPublicCatalogCardData([propertyId])).Languages);
        restrictions.HiddenContentIds = [unitId];
        Assert.Empty((await queries.Find(propertyId, workId)).ToNullable()!.Credits);
        Assert.Empty(Assert.Single(await catalogQueries.ListPublicCatalogCardData([propertyId])).Languages);
        restrictions.HiddenContentIds = [restrictedId];
        await db.MarkSoftDeletedAsync(module.FanSubTeams.OfKey(teamId));
        await db.SaveChangesAsync();
        Assert.Empty((await queries.Find(propertyId, workId)).ToNullable()!.Teams);
        var withoutTeam = Assert.Single(await catalogQueries.ListPublicCatalogCardData([propertyId]));
        Assert.Equal(["en-US"], withoutTeam.Languages);
        Assert.Empty(withoutTeam.Teams);
        locale.HiddenLocaleContentKeys = [$"{nameof(Work)}:{workId:D}"];
        Assert.True((await queries.Find(propertyId, workId)).IsNone());
        Assert.Empty(Assert.Single(await catalogQueries.ListPublicCatalogCardData([propertyId])).Languages);

        T Add<T>(T entity, Guid id, long version = 1) where T : class
        {
            db.Set<T>().Add(entity);
            db.Entry(entity).StampVersionedKey(id, version);
            return entity;
        }
        void AddRelease(Guid id, long version, ReleaseStatus status)
        {
            var release = Add(new Release("en-US", status, ""), id, version);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        }
        void AddMembership(Guid id, long version)
        {
            var membership = Add(new ReleaseTeamMembership(), Guid.NewGuid());
            db.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = id;
            db.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = version;
            db.Entry(membership).Property<Guid>("TeamId").CurrentValue = teamId;
            db.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;
        }
        void AddCredit(Guid id, long version, string name, string position, Guid? account)
        {
            var credit = Add(new ReleaseCredit(name, position, ReleaseCreditScope.Release), Guid.NewGuid());
            db.Entry(credit).Property<Guid>("ReleaseId").CurrentValue = id;
            db.Entry(credit).Property<long>("ReleaseVersion").CurrentValue = version;
            db.Entry(credit).Property<Guid>("OwnerId").CurrentValue = id;
            db.Entry(credit).Property<string>("OwnerScope").CurrentValue = ReleaseCreditScope.Release.ToString();
            db.Entry(credit).Property<Guid?>("AccountId").CurrentValue = account;
        }
    }
}
