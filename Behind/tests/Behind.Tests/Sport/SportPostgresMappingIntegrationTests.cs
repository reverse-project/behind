using System.Data.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Sport.Common;
using Behind.Sport.Database;
using Behind.Sport.Database.Aggregates;
using Behind.Sport.Database.Commands;
using Behind.Sport.Database.Postgres;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Behind.Tests.Sport;

[Trait("Category", "Integration")]
public sealed class SportPostgresMappingIntegrationTests
{
    [Fact]
    public async Task Latest_ProjectsRelationshipsFromOneReadSnapshot()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "sport-read-snapshot")
            .Build();
        await postgres.StartAsync();
        var connectionString = postgres.GetConnectionString();
        var migrationOptions = new DbContextOptionsBuilder<SportContextPostgres>()
            .UseNpgsql(
                connectionString,
                provider => provider.MigrationsHistoryTable(
                    new ModuleDescriptor(SportModuleNames.Key, SportModuleNames.Name).MigrationsHistoryTable))
            .Options;
        await using (var migrationContext = new SportContextPostgres(migrationOptions))
        {
            await migrationContext.Database.MigrateAsync();
        }

        var options = new DbContextOptionsBuilder<SportMappingTestContext>()
            .UseNpgsql(connectionString)
            .Options;
        var originalDisciplineId = Guid.NewGuid();
        var updatedDisciplineId = Guid.NewGuid();
        var playerId = Guid.NewGuid();
        var mutationApplied = false;
        await using (var seed = new SportMappingTestContext(options))
        {
            Track(seed, new Discipline("Original", "original"), originalDisciplineId);
            Track(seed, new Discipline("Updated", "updated"), updatedDisciplineId);
            Track(seed, new Player("Ada", "Lovelace", null, null, null, null, null, null), playerId,
                ("DisciplineId", originalDisciplineId), ("PositionId", null));
            await seed.SaveChangesAsync();
        }

        var readerOptions = new DbContextOptionsBuilder<SportMappingTestContext>()
            .UseNpgsql(connectionString)
            .AddInterceptors(new ReaderCallbackInterceptor(async () =>
            {
                await using var writer = new SportMappingTestContext(options);
                Track(writer, new Player("Ada", "Lovelace", null, null, null, null, null, null), playerId, 2,
                    ("DisciplineId", updatedDisciplineId), ("PositionId", null));
                await writer.SaveChangesAsync();
                mutationApplied = true;
            }))
            .Options;
        await using var context = new SportMappingTestContext(readerOptions);

        var player = (await new SportLookups(context).Players([playerId]))[playerId];

        Assert.True(mutationApplied);
        Assert.Equal("Original", player.Discipline.Name);
    }

    [Fact]
    public async Task SportEntities_RoundTripEveryPostgresMapping()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "sport-mappings")
            .Build();
        await postgres.StartAsync();
        var connectionString = postgres.GetConnectionString();
        var migrationOptions = new DbContextOptionsBuilder<SportContextPostgres>()
            .UseNpgsql(
                connectionString,
                provider => provider.MigrationsHistoryTable(
                    new ModuleDescriptor(SportModuleNames.Key, SportModuleNames.Name).MigrationsHistoryTable))
            .Options;
        await using var migrationContext = new SportContextPostgres(migrationOptions);
        await migrationContext.Database.MigrateAsync();

        var contextOptions = new DbContextOptionsBuilder<SportMappingTestContext>()
            .UseNpgsql(connectionString)
            .Options;
        await using var context = new SportMappingTestContext(contextOptions);

        var disciplineId = Guid.NewGuid();
        var positionId = Guid.NewGuid();
        var statTypeId = Guid.NewGuid();
        var playerStatTypeId = Guid.NewGuid();
        var seasonId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var playerId = Guid.NewGuid();
        var playerWithoutPositionId = Guid.NewGuid();
        var membershipId = Guid.NewGuid();
        var playerStatId = Guid.NewGuid();
        var teamStatId = Guid.NewGuid();
        var discipline = new Discipline("Soccer", "soccer");
        var position = new Position("Goalkeeper", "GK", 1);
        var statType = new StatType("Wins", "W", StatScope.Team, false);
        var playerStatType = new StatType("Goals", "G", StatScope.Player, true);
        var season = new Season("2025/26", new DateOnly(2025, 8, 1), null);
        var team = new Team("Rovers", "RVR", "Town", "England", 1900, "Founded locally");
        var player = new Player("Ada", "Lovelace", new DateOnly(2000, 12, 10), "British", 170, 65, Side.Both, null);
        var playerWithoutPosition = new Player("Grace", "Hopper", null, null, null, null, null, null);
        var membership = new PlayerSeason(9);
        var playerStat = new Stat(12.5);
        var teamStat = new Stat(8);

        Track(context, discipline, disciplineId);
        Track(context, position, positionId, ("DisciplineId", disciplineId));
        Track(context, statType, statTypeId, ("DisciplineId", disciplineId));
        Track(context, playerStatType, playerStatTypeId, ("DisciplineId", disciplineId));
        Track(context, season, seasonId, ("DisciplineId", disciplineId));
        Track(context, team, teamId, ("DisciplineId", disciplineId), ("LogoId", null));
        Track(context, player, playerId, ("DisciplineId", disciplineId), ("PositionId", positionId));
        Track(context, playerWithoutPosition, playerWithoutPositionId, ("DisciplineId", disciplineId), ("PositionId", null));
        Track(context, membership, membershipId, ("PlayerId", playerId), ("SeasonId", seasonId), ("TeamId", teamId), ("PictureId", null));
        Track(context, playerStat, playerStatId, ("SeasonId", seasonId), ("StatTypeId", playerStatTypeId), ("SubjectId", playerId));
        Track(context, teamStat, teamStatId, ("SeasonId", seasonId), ("StatTypeId", statTypeId), ("SubjectId", teamId));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        Track(context, new Position("Sweeper", "SW", 2), positionId, 2, ("DisciplineId", disciplineId));
        Track(context, new StatType("Wins updated", "WU", StatScope.Team, false), statTypeId, 2, ("DisciplineId", disciplineId));
        Track(context, new StatType("Goals updated", "GU", StatScope.Player, true), playerStatTypeId, 2, ("DisciplineId", disciplineId));
        Track(context, new Season("2025/26 updated", new DateOnly(2025, 8, 1), null), seasonId, 2, ("DisciplineId", disciplineId));
        Track(context, new Team("Rovers United", "RU", "Town", "England", 1900, "Founded locally"), teamId, 2, ("DisciplineId", disciplineId), ("LogoId", null));
        Track(context, new Player("Ada updated", "Lovelace", new DateOnly(2000, 12, 10), "British", 170, 65, Side.Both, null), playerId, 2, ("DisciplineId", disciplineId), ("PositionId", positionId));
        Track(context, new PlayerSeason(10), membershipId, 2, ("PlayerId", playerId), ("SeasonId", seasonId), ("TeamId", teamId), ("PictureId", null));
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var loadedDiscipline = await Load<Discipline>(context, disciplineId);
        var loadedPosition = await Load<Position>(context, positionId);
        var loadedStatType = await Load<StatType>(context, statTypeId);
        var loadedPlayerStatType = await Load<StatType>(context, playerStatTypeId);
        var loadedSeason = await Load<Season>(context, seasonId);
        var loadedTeam = await Load<Team>(context, teamId);
        var loadedPlayer = await Load<Player>(context, playerId);
        var loadedPlayerWithoutPosition = await Load<Player>(context, playerWithoutPositionId);
        var loadedMembership = await Load<PlayerSeason>(context, membershipId);
        var loadedPlayerStat = await Load<Stat>(context, playerStatId);
        var loadedTeamStat = await Load<Stat>(context, teamStatId);

        Assert.Equal(("Soccer", "soccer"), (loadedDiscipline.Name, loadedDiscipline.Slug));
        Assert.Equal(("Goalkeeper", "GK", 1), (loadedPosition.Name, loadedPosition.Abbreviation, loadedPosition.SortOrder));
        Assert.Equal(("Wins", "W", StatScope.Team, false), (loadedStatType.Name, loadedStatType.Abbreviation, loadedStatType.Scope, loadedStatType.HigherIsBetter));
        Assert.Equal(("Goals", "G", StatScope.Player, true), (loadedPlayerStatType.Name, loadedPlayerStatType.Abbreviation, loadedPlayerStatType.Scope, loadedPlayerStatType.HigherIsBetter));
        Assert.Equal(("2025/26", new DateOnly(2025, 8, 1), null), (loadedSeason.Name, loadedSeason.StartsOn, loadedSeason.EndsOn));
        Assert.Equal(("Rovers", "RVR", "Town", "England", 1900, "Founded locally"), (
            loadedTeam.Name,
            loadedTeam.ShortName,
            loadedTeam.City,
            loadedTeam.Country,
            loadedTeam.FoundedYear,
            loadedTeam.Description));
        Assert.Equal(("Ada", "Lovelace", new DateOnly(2000, 12, 10), "British", 170, 65, Side.Both, null), (
            loadedPlayer.FirstName,
            loadedPlayer.LastName,
            loadedPlayer.BirthDate,
            loadedPlayer.Nationality,
            loadedPlayer.HeightCm,
            loadedPlayer.WeightKg,
            loadedPlayer.DominantSide,
            loadedPlayer.Biography));
        Assert.Equal(("Grace", "Hopper"), (loadedPlayerWithoutPosition.FirstName, loadedPlayerWithoutPosition.LastName));
        Assert.Equal(9, loadedMembership.ShirtNumber);
        Assert.Equal(12.5, loadedPlayerStat.Value);
        Assert.Equal(8d, loadedTeamStat.Value);

        AssertVersionedKey(context, loadedDiscipline, disciplineId);
        AssertVersionedKey(context, loadedPosition, positionId);
        AssertShadowGuid(context, loadedPosition, "DisciplineId", disciplineId, false);
        AssertVersionedKey(context, loadedStatType, statTypeId);
        AssertShadowGuid(context, loadedStatType, "DisciplineId", disciplineId, false);
        AssertVersionedKey(context, loadedSeason, seasonId);
        AssertShadowGuid(context, loadedSeason, "DisciplineId", disciplineId, false);
        AssertVersionedKey(context, loadedTeam, teamId);
        AssertShadowGuid(context, loadedTeam, "DisciplineId", disciplineId, false);
        AssertShadowGuid(context, loadedTeam, "LogoId", null, true);
        AssertVersionedKey(context, loadedPlayer, playerId);
        AssertShadowGuid(context, loadedPlayer, "DisciplineId", disciplineId, false);
        AssertShadowGuid(context, loadedPlayer, "PositionId", positionId, true);
        AssertVersionedKey(context, loadedPlayerWithoutPosition, playerWithoutPositionId);
        AssertShadowGuid(context, loadedPlayerWithoutPosition, "DisciplineId", disciplineId, false);
        AssertShadowGuid(context, loadedPlayerWithoutPosition, "PositionId", null, true);
        AssertVersionedKey(context, loadedMembership, membershipId);
        AssertShadowGuid(context, loadedMembership, "PlayerId", playerId, false);
        AssertShadowGuid(context, loadedMembership, "SeasonId", seasonId, false);
        AssertShadowGuid(context, loadedMembership, "TeamId", teamId, false);
        AssertShadowGuid(context, loadedMembership, "PictureId", null, true);
        AssertVersionedKey(context, loadedPlayerStat, playerStatId);
        AssertShadowGuid(context, loadedPlayerStat, "SeasonId", seasonId, false);
        AssertShadowGuid(context, loadedPlayerStat, "StatTypeId", playerStatTypeId, false);
        AssertShadowGuid(context, loadedPlayerStat, "SubjectId", playerId, false);
        AssertVersionedKey(context, loadedTeamStat, teamStatId);
        AssertShadowGuid(context, loadedTeamStat, "SeasonId", seasonId, false);
        AssertShadowGuid(context, loadedTeamStat, "StatTypeId", statTypeId, false);
        AssertShadowGuid(context, loadedTeamStat, "SubjectId", teamId, false);

        var lookups = new SportLookups(context);
        var players = await lookups.Players([playerId, playerWithoutPositionId]);
        Assert.Equal("Ada updated", players[playerId].FirstName);
        Assert.Equal("Soccer", players[playerId].Discipline.Name);
        var playerPosition = players[playerId].Position.Match(
            () => throw new InvalidOperationException(),
            value => value);
        Assert.Equal("Sweeper", playerPosition.Name);
        Assert.Equal("Soccer", playerPosition.Discipline.Name);
        Assert.True(players[playerWithoutPositionId].Position.IsNone());
        var positions = await lookups.Latest(context.Positions, [positionId]);
        Assert.Equal("Sweeper", positions[positionId].Name);
        Assert.Equal("Soccer", positions[positionId].Discipline.Name);
        var statTypes = await lookups.Latest(context.StatTypes, [statTypeId]);
        Assert.Equal("Wins updated", statTypes[statTypeId].Name);
        Assert.Equal("Soccer", statTypes[statTypeId].Discipline.Name);
        var seasons = await lookups.Latest(context.Seasons, [seasonId]);
        Assert.Equal("2025/26 updated", seasons[seasonId].Name);
        Assert.Equal("Soccer", seasons[seasonId].Discipline.Name);
        var teams = await lookups.Latest(context.Teams, [teamId]);
        Assert.Equal("Rovers United", teams[teamId].Name);
        Assert.Equal("Soccer", teams[teamId].Discipline.Name);

        var latestMembership = (await lookups.Latest(context.PlayerSeasons, [membershipId]))[membershipId];
        Assert.Equal(10, latestMembership.ShirtNumber);
        Assert.Equal(("Ada updated", "2025/26 updated", "Rovers United"),
            (latestMembership.Player.FirstName, latestMembership.Season.Name, latestMembership.Team.Name));
        Assert.Equal(("Soccer", "Soccer", "Soccer"),
            (latestMembership.Player.Discipline.Name, latestMembership.Season.Discipline.Name, latestMembership.Team.Discipline.Name));

        var stats = await lookups.Latest(context.Stats, [playerStatId, teamStatId]);
        Assert.Equal("2025/26 updated", stats[playerStatId].Season.Name);
        Assert.Equal("Goals updated", stats[playerStatId].StatType.Name);
        Assert.Equal(StatScope.Player, stats[playerStatId].StatType.Scope);
        var playerSubject = stats[playerStatId].Player.Match(
            () => throw new InvalidOperationException(),
            value => value);
        Assert.Equal("Ada updated", playerSubject.FirstName);
        Assert.Equal(("Soccer", "Soccer", "Soccer"),
            (stats[playerStatId].Season.Discipline.Name, stats[playerStatId].StatType.Discipline.Name, playerSubject.Discipline.Name));
        Assert.True(stats[playerStatId].Team.IsNone());
        Assert.Equal("2025/26 updated", stats[teamStatId].Season.Name);
        Assert.Equal("Wins updated", stats[teamStatId].StatType.Name);
        Assert.Equal(StatScope.Team, stats[teamStatId].StatType.Scope);
        var teamSubject = stats[teamStatId].Team.Match(
            () => throw new InvalidOperationException(),
            value => value);
        Assert.Equal("Rovers United", teamSubject.Name);
        Assert.Equal(("Soccer", "Soccer", "Soccer"),
            (stats[teamStatId].Season.Discipline.Name, stats[teamStatId].StatType.Discipline.Name, teamSubject.Discipline.Name));
        Assert.True(stats[teamStatId].Player.IsNone());

        context.DeletedDisciplineId = disciplineId;
        var deletion = await new DisciplineCommands(context).HardDelete(disciplineId);
        Assert.Equal(HardDeleteResult.Rejected, deletion);
        Assert.Equal(1, await context.Disciplines.CountAsync());

        Assert.Empty(await migrationContext.Database.GetPendingMigrationsAsync());
        Assert.False(migrationContext.Database.HasPendingModelChanges());
    }

    private static Task<TEntity> Load<TEntity>(DbContext context, Guid key, long version = 1)
        where TEntity : class =>
        context.Set<TEntity>().SingleAsync(entity =>
            EF.Property<Guid>(entity, VersionedColumns.Key) == key
            && EF.Property<long>(entity, VersionedColumns.Version) == version);

    private static void AssertVersionedKey(DbContext context, object entity, Guid key, long version = 1)
    {
        AssertShadowGuid(context, entity, VersionedColumns.Key, key, false);
        var versionProperty = context.Entry(entity).Property(VersionedColumns.Version);
        Assert.True(versionProperty.Metadata.IsShadowProperty());
        Assert.False(versionProperty.Metadata.IsNullable);
        Assert.Equal(version, versionProperty.CurrentValue);
    }

    private static void AssertShadowGuid(DbContext context, object entity, string propertyName, Guid? expected, bool nullable)
    {
        var property = context.Entry(entity).Property(propertyName);
        Assert.True(property.Metadata.IsShadowProperty());
        Assert.Equal(nullable, property.Metadata.IsNullable);
        Assert.Equal(expected, (Guid?)property.CurrentValue);
    }

    private sealed class ReaderCallbackInterceptor(Func<Task> callback) : DbCommandInterceptor
    {
        private int _called;

        public override async ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _called, 1) == 0)
            {
                await callback();
            }

            return result;
        }
    }

    private static void Track<TEntity>(
        DbContext context,
        TEntity entity,
        Guid key,
        params (string Name, object? Value)[] shadowProperties)
        where TEntity : class
        => Track(context, entity, key, 1, shadowProperties);

    private static void Track<TEntity>(
        DbContext context,
        TEntity entity,
        Guid key,
        long version,
        params (string Name, object? Value)[] shadowProperties)
        where TEntity : class
    {
        context.Add(entity);
        context.Entry(entity).Property<Guid>(VersionedColumns.Key).CurrentValue = key;
        context.Entry(entity).Property<long>(VersionedColumns.Version).CurrentValue = version;

        foreach (var (name, value) in shadowProperties)
        {
            context.Entry(entity).Property(name).CurrentValue = value;
        }
    }

    private sealed class SportMappingTestContext(DbContextOptions<SportMappingTestContext> options)
        : DbContext(options), ISportContext, ISoftDeleteContext
    {
        public DbSet<Discipline> Disciplines => Set<Discipline>();

        public DbSet<Position> Positions => Set<Position>();

        public DbSet<StatType> StatTypes => Set<StatType>();

        public DbSet<Season> Seasons => Set<Season>();

        public DbSet<Team> Teams => Set<Team>();

        public DbSet<Player> Players => Set<Player>();

        public DbSet<PlayerSeason> PlayerSeasons => Set<PlayerSeason>();

        public DbSet<Stat> Stats => Set<Stat>();

        public DbContext Context => this;

        public SoftDeleteSwitch SoftDelete { get; } = new();

        public EntityMarkRegistry HardDeletes { get; } = new();

        public EntityMarkRegistry Restores { get; } = new();

        public Guid? DeletedDisciplineId { get; set; }

        public IQueryable<TEntity> InDeletionState<TEntity>(IQueryable<TEntity> source, DeletionState state)
            where TEntity : class =>
            source;

        public Task<bool> IsDeletedAsync(
            string entityName,
            string entityKey,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(
                entityName == nameof(Discipline)
                && DeletedDisciplineId is { } key
                && entityKey.StartsWith($"{key}:", StringComparison.OrdinalIgnoreCase));

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            modelBuilder.ApplyConfigurationsFromAssembly(typeof(DisciplineConfiguration).Assembly);
    }
}
