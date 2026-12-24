using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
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

public sealed class FanSubReleaseSubmissionSearchTests
{
    [Fact]
    public async Task SqliteSearchFiltersBeforePaging()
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
    public async Task PostgresSearchFiltersBeforePaging()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        await using var postgres = new PostgreSqlBuilder(configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured."))
            .WithLabel("behind.test", "fansub-submission-search").Build();
        await postgres.StartAsync();
        await using (var core = new CoreContextPostgres(
            new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options))
        {
            await core.Database.MigrateAsync();
        }
        await using (var module = new FanSubContextPostgres(new DbContextOptionsBuilder<FanSubContextPostgres>()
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
        var teamId = Guid.NewGuid();
        Add(new IntellectualProperty("Property", ""), propertyId);
        var work = new Work("Starlight Work", "", WorkKind.Manga);
        Add(work, workId);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unit = new WorkUnit("Final Chapter", 1);
        Add(unit, unitId);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        Add(new FanSubTeam("Original Team", "OT", [], ""), teamId);
        Add(new FanSubTeam("Renamed Team", "NEW", [], ""), teamId, 2);

        var ids = new List<Guid>();
        for (var index = 0; index < 4; index++)
        {
            var releaseId = Guid.NewGuid();
            var release = new Release(index == 3 ? "hu-HU" : "en-US", ReleaseStatus.Draft,
                index == 2 ? "Hidden needle 100%" : "Ordinary");
            Add(release, releaseId);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
            if (index == 2)
            {
                var newerRelease = new Release("en-US", ReleaseStatus.Draft, "Revised");
                Add(newerRelease, releaseId, 2);
                db.Entry(newerRelease).Property<Guid>("WorkUnitId").CurrentValue = unitId;
            }
            var membership = new ReleaseTeamMembership();
            Add(membership, Guid.NewGuid());
            db.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            db.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = 1;
            db.Entry(membership).Property<Guid>("TeamId").CurrentValue = teamId;
            db.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;
            var submission = new FanSubReleaseSubmission(Guid.NewGuid(),
                index == 1 ? FanSubReleaseSubmissionStatus.Approved : FanSubReleaseSubmissionStatus.Pending);
            var id = Guid.NewGuid();
            ids.Add(id);
            Add(submission, id);
            db.Entry(submission).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            db.Entry(submission).Property<long>("ReleaseVersion").CurrentValue = 1;
            db.Entry(submission).Property<Guid>("SubmitterTeamId").CurrentValue = teamId;
        }
        await db.SaveChangesAsync();
        var queries = new FanSubReleaseSubmissionQueries(module);
        async Task<PagedResult<Behind.FanSub.Database.DataTransferObjects.FanSubReleaseSubmissionListing>> Find(
            string search, int page = 1, Option<FanSubReleaseSubmissionStatus> status = default,
            Option<string> locale = default) =>
            await queries.List(new ListRequest(new Flipper(page, 1), Some(search), None),
                status, CancellationToken.None, locale);

        var needle = await Find("  NEEDLE  ");
        Assert.Equal(1, needle.Total);
        Assert.Equal(ids[2], Assert.Single(needle.Results.GetOrElse([])).Id);
        Assert.False(Assert.Single(needle.Results.GetOrElse([])).IsCurrentDraft);
        Assert.Equal(1, (await Find("100%")).Total);
        Assert.Equal(0, (await Find("revised")).Total);
        foreach (var term in new[] { "starlight", "chapter", "original", "ot", "en-us" })
        {
            Assert.True((await Find(term)).Total >= 3);
        }
        Assert.Equal(0, (await Find("renamed")).Total);
        var pending = await Find("original", 2, Some(FanSubReleaseSubmissionStatus.Pending), Some(" EN-us "));
        Assert.Equal(2, pending.Total);
        Assert.Single(pending.Results.GetOrElse([]));
        Assert.Equal(0, (await Find("needle", 1, Some(FanSubReleaseSubmissionStatus.Approved))).Total);
        Assert.Equal(0, (await Find("needle", 1, locale: Some("hu-HU"))).Total);

        void Add<TEntity>(TEntity entity, Guid id, long version = 1) where TEntity : class
        {
            db.Set<TEntity>().Add(entity);
            db.Entry(entity).StampVersionedKey(id, version);
        }
    }
}
