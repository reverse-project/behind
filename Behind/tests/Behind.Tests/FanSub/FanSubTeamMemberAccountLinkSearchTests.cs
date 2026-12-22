using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Auditing;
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

public sealed class FanSubTeamMemberAccountLinkSearchTests
{
    [Fact]
    public async Task SqliteSearchesAllLinksBeforePaging()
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
        await Exercise(context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresSearchesAllLinksBeforePaging()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "fansub-account-search").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        var moduleOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable)).Options;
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
        await Exercise(context);
    }

    private static async Task Exercise(IFanSubContext module)
    {
        var db = module.Context;
        var teamId = Guid.NewGuid();
        var otherTeamId = Guid.NewGuid();
        AddTeam(teamId, 1, "Former", ["Alice", "Not Alice"]);
        AddTeam(teamId, 2, "Current", ["Alice", "Bob"]);
        AddTeam(otherTeamId, 1, "Other", ["Alice"]);
        var old = AddLink(teamId, 1, 0, FanSubTeamMemberAccountLinkStatus.Approved);
        AddLink(teamId, 1, 1, FanSubTeamMemberAccountLinkStatus.Pending);
        var recent = AddLink(teamId, 2, 0, FanSubTeamMemberAccountLinkStatus.Pending);
        AddLink(teamId, 2, 0, FanSubTeamMemberAccountLinkStatus.Approved, recent, 2);
        AddLink(otherTeamId, 1, 0, FanSubTeamMemberAccountLinkStatus.Approved);
        await db.SaveChangesAsync();
        await db.MarkSoftDeletedAsync(module.FanSubTeams.OfKey(teamId));
        await db.SaveChangesAsync();
        Assert.False(await module.FanSubTeams.OfKey(teamId).AnyAsync());
        using (module.SoftDelete.IncludeDeleted())
        {
            Assert.Equal(2, await module.FanSubTeams.OfKey(teamId).CountAsync());
        }

        var queries = new FanSubTeamMemberAccountLinkQueries(module);
        Assert.Equal(3, (await queries.ListForTeamManagement(teamId, Request(1, ""))).Total);
        var first = await queries.ListForTeamManagement(teamId, Request(1, "  ALICE  "),
            status: Some(FanSubTeamMemberAccountLinkStatus.Approved));
        var second = await queries.ListForTeamManagement(teamId, Request(2, "alice"),
            status: Some(FanSubTeamMemberAccountLinkStatus.Approved));
        Assert.Equal(2, first.Total);
        Assert.Equal(recent, Assert.Single(first.Results.GetOrElse([])).Id);
        Assert.Equal(old, Assert.Single(second.Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListForTeamManagement(teamId, Request(1, "Not Alice"),
            status: Some(FanSubTeamMemberAccountLinkStatus.Approved))).Total);
        Assert.Equal(2, (await queries.ListForTeam(teamId, 1, Request(1, "former"))).Total);
        Assert.Equal(0, (await queries.ListForTeamManagement(teamId, Request(1, "Bob"))).Total);
        Assert.Empty((await queries.ListForTeamManagement(teamId, Request(int.MaxValue, "alice"))).Results.GetOrElse([]));
        var moderated = await queries.ListForModeration(Request(1, "shared"),
            Some(FanSubTeamMemberAccountLinkStatus.Approved), teamId: Some(otherTeamId));
        Assert.Equal(1, moderated.Total);
        Assert.Equal(otherTeamId, Assert.Single(moderated.Results.GetOrElse([])).TeamId);

        void AddTeam(Guid id, long version, string name, System.Collections.Immutable.ImmutableArray<string> members)
        {
            var team = new FanSubTeam(name, "SHARED", members, "");
            module.FanSubTeams.Add(team);
            db.Entry(team).StampVersionedKey(id, version);
        }

        Guid AddLink(Guid id, long version, int index, FanSubTeamMemberAccountLinkStatus status,
            Guid? linkId = null, long linkVersion = 1)
        {
            var key = linkId ?? Guid.NewGuid();
            var link = new FanSubTeamMemberAccountLink(Guid.NewGuid(), status);
            module.FanSubTeamMemberAccountLinks.Add(link);
            var entry = db.Entry(link);
            entry.StampVersionedKey(key, linkVersion);
            entry.Property<Guid>("TeamId").CurrentValue = id;
            entry.Property<long>("TeamVersion").CurrentValue = version;
            entry.Property<int>("MemberIndex").CurrentValue = index;
            entry.Property<Guid>("AccountId").CurrentValue = Guid.NewGuid();
            return key;
        }
    }

    private static ListRequest Request(int page, string search) =>
        new(new Flipper(page, 1), Some(search), None);
}
