using System.Text.Json;
using Behind.Common.Database.Modules;
using Behind.Sport.Database;
using Behind.Sport.Database.Queries;
using Behind.Sport.Domain;

namespace Behind.Tests.Sport;

public sealed class SportQueriesTests : IDisposable
{
    [Fact]
    public async Task PlayerWithoutBirthDateOrMembershipHasNoAgeOrTeam()
    {
        var discipline = await _bed.CreateDisciplineAsync();
        await _bed.CreateAsync(new PlayerDraft(discipline, "New", "Player",
            null, null, null, null, null, null, null));

        var player = Assert.Single(await _bed.ListAsync<PlayerListing>());
        Assert.Null(player.BirthDate);
        Assert.Null(player.Age);
        Assert.Null(player.TeamId);
        Assert.Null(player.TeamName);
        Assert.Null(player.PositionName);
    }

    [Fact]
    public async Task PlayerListingUsesNewestSeasonAndFirstAvailablePicture()
    {
        var discipline = await _bed.CreateDisciplineAsync();
        var playerId = await _bed.CreatePlayerAsync(discipline);
        var team = await _bed.CreateTeamAsync(discipline);
        var older = await _bed.CreateSeasonAsync(discipline, "Older", new DateOnly(2024, 1, 1));
        var newer = await _bed.CreateSeasonAsync(discipline, "Newer", new DateOnly(2025, 1, 1));
        var picture = await _bed.Files.Add(new IModuleFiles.Upload(SportFileTypes.Players, "player.png", "image/png", [1]));
        await _bed.CreateMembershipAsync(playerId, older, team, picture: picture);
        await _bed.CreateMembershipAsync(playerId, newer, team);

        var player = Assert.Single(await _bed.ListAsync<PlayerListing>());
        Assert.Equal(25, player.Age);
        Assert.Equal(team, player.TeamId);
        Assert.Equal("Rovers", player.TeamName);
        Assert.Equal(SportFileTypes.PlayerImage(picture), player.PictureUrl);
    }

    private readonly SportTestBed _bed = new();

    public void Dispose() => _bed.Dispose();

    private sealed record World(
        Guid Soccer,
        Guid Hockey,
        Guid Season,
        Guid OldSeason,
        Guid Rovers,
        Guid United,
        Guid Goalie,
        Guid Ada,
        Guid Bob,
        Guid Goals,
        Guid Wins);

    private async Task<World> BuildAsync()
    {
        var soccer = await _bed.CreateDisciplineAsync();
        var hockey = await _bed.CreateDisciplineAsync("Hockey", "hockey");
        var season = await _bed.CreateSeasonAsync(soccer);
        var oldSeason = await _bed.CreateSeasonAsync(soccer, "2024/25", new DateOnly(2024, 8, 1));
        var rovers = await _bed.CreateTeamAsync(soccer);
        var united = await _bed.CreateTeamAsync(soccer, "United");
        var goalie = await _bed.CreatePositionAsync(soccer);
        var ada = await _bed.CreatePlayerAsync(soccer, "Ada", "Lovelace", goalie);
        var bob = await _bed.CreatePlayerAsync(soccer, "Bob", "Zed");
        var goals = await _bed.CreateStatTypeAsync(soccer);
        var wins = await _bed.CreateStatTypeAsync(soccer, "Wins", StatScope.Team);
        await _bed.CreateStatTypeAsync(hockey, "Saves");

        await _bed.CreateMembershipAsync(ada, oldSeason, united, 7);
        await _bed.CreateMembershipAsync(ada, season, rovers, 9);
        await _bed.CreateMembershipAsync(bob, season, united, 11);
        await _bed.CreateStatAsync(season, goals, ada, 12);
        await _bed.CreateStatAsync(season, goals, bob, 12);
        await _bed.CreateStatAsync(oldSeason, goals, ada, 3);
        await _bed.CreateStatAsync(season, wins, rovers, 20);

        return new World(soccer, hockey, season, oldSeason, rovers, united, goalie, ada, bob, goals, wins);
    }

    [Fact]
    public async Task Players_ShowAgePositionAndTheTeamOfTheNewestSeason()
    {
        var world = await BuildAsync();

        var players = await _bed.ListAsync<PlayerListing>();

        Assert.Equal(["Lovelace", "Zed"], players.Select(player => player.LastName));
        var ada = players[0];
        Assert.Equal(25, ada.Age);
        Assert.Equal("Goalkeeper", ada.PositionName);
        Assert.Equal((world.Rovers, "Rovers", "Soccer"), (ada.TeamId, ada.TeamName, ada.DisciplineName));
        Assert.Equal("Ada Lovelace", ada.Name);
    }

    [Fact]
    public async Task Players_AreFilteredBySportTeamSeasonPositionAndSearch()
    {
        var world = await BuildAsync();

        Assert.Equal(["Ada", "Bob"], (await _bed.ListAsync<PlayerListing>(filter: SportFilter.Empty with { Discipline = world.Soccer })).Select(row => row.FirstName));
        Assert.Empty(await _bed.ListAsync<PlayerListing>(filter: SportFilter.Empty with { Discipline = world.Hockey }));
        Assert.Equal(["Bob"], (await _bed.ListAsync<PlayerListing>(filter: SportFilter.Empty with { Team = world.United, Season = world.Season })).Select(row => row.FirstName));
        Assert.Equal(["Ada"], (await _bed.ListAsync<PlayerListing>(filter: SportFilter.Empty with { Position = world.Goalie })).Select(row => row.FirstName));
        Assert.Equal(["Bob"], (await _bed.ListAsync<PlayerListing>(search: "ZED")).Select(row => row.FirstName));
        Assert.Equal(
            ["Z"],
            await _bed.WithQueriesAsync<PlayerListing, IReadOnlyList<string>>(
                queries => queries.GetLetters(
                    new SportListRequest(
                        new ListRequest(new Flipper(1, 10), Some("bob"), None),
                        DeletionState.Active,
                        SportFilter.Empty))));
        Assert.Equal(["Ada"], (await _bed.ListAsync<PlayerListing>(letter: "L")).Select(row => row.FirstName));
    }

    [Fact]
    public async Task Teams_AreFilteredByTheSeasonTheyPlayed()
    {
        var world = await BuildAsync();

        var teams = await _bed.ListAsync<TeamListing>(filter: SportFilter.Empty with { Season = world.OldSeason });

        Assert.Equal(["United"], teams.Select(team => team.Name));
        Assert.Equal(["Rovers", "United"], (await _bed.ListAsync<TeamListing>(search: "o")).Select(team => team.Name).Order());
    }

    [Fact]
    public async Task Memberships_StatsAndSeasonsAreFiltered()
    {
        var world = await BuildAsync();

        Assert.Equal(2, (await _bed.ListAsync<PlayerSeasonListing>(filter: SportFilter.Empty with { Player = world.Ada })).Count);
        Assert.Single(await _bed.ListAsync<PlayerSeasonListing>(filter: SportFilter.Empty with { Team = world.Rovers }));
        Assert.Single(await _bed.ListAsync<PlayerSeasonListing>(search: "bob"));
        Assert.Single(await _bed.ListAsync<PlayerSeasonListing>(search: "zed bob"));
        Assert.Equal(["Bob"], (await _bed.ListAsync<PlayerListing>(search: "zed bob")).Select(row => row.FirstName));
        Assert.Equal(["Lovelace"], (await _bed.ListAsync<StatListing>(search: "lovelace ada")).Select(row => row.SubjectLastName).Distinct());
        Assert.Equal(["Ada"], (await _bed.ListAsync<PlayerSeasonListing>(search: "lovelace ada")).Select(row => row.PlayerFirstName).Distinct());
        Assert.Equal(3, (await _bed.ListAsync<StatListing>(filter: SportFilter.Empty with { Season = world.Season })).Count);
        Assert.Equal(["Wins"], (await _bed.ListAsync<StatListing>(filter: SportFilter.Empty with { Scope = StatScope.Team })).Select(row => row.StatTypeName));
        Assert.Equal(2, (await _bed.ListAsync<StatListing>(filter: SportFilter.Empty with { Player = world.Ada })).Count);
        Assert.Equal(["Rovers"], (await _bed.ListAsync<StatListing>(search: "rovers")).Select(row => row.SubjectName));
        Assert.Equal(4, (await _bed.ListAsync<StatListing>(filter: SportFilter.Empty with { Discipline = world.Soccer })).Count);
        Assert.Equal(2, (await _bed.ListAsync<SeasonListing>(filter: SportFilter.Empty with { Discipline = world.Soccer })).Count);
        Assert.Equal(["2025/26", "2024/25"], (await _bed.ListAsync<SeasonListing>()).Select(row => row.Name));
        Assert.Equal(2, (await _bed.ListAsync<StatTypeListing>(filter: SportFilter.Empty with { Discipline = world.Soccer })).Count);
        Assert.Equal(["Goalkeeper"], (await _bed.ListAsync<PositionListing>(filter: SportFilter.Empty with { Discipline = world.Soccer })).Select(row => row.Name));
        Assert.Equal(["Hockey", "Soccer"], (await _bed.ListAsync<DisciplineListing>()).Select(row => row.Name));
    }

    [Fact]
    public async Task MembershipListing_KeepsThePositionOfADeletedPlayer()
    {
        var discipline = await _bed.CreateDisciplineAsync();
        var position = await _bed.CreatePositionAsync(discipline);
        var player = await _bed.CreatePlayerAsync(discipline, position: position);
        var season = await _bed.CreateSeasonAsync(discipline);
        var team = await _bed.CreateTeamAsync(discipline);
        await _bed.CreateMembershipAsync(player, season, team);
        await _bed.WithCommandsAsync<PlayerDraft, bool>(commands => commands.Delete(player));

        var membership = Assert.Single(await _bed.ListAsync<PlayerSeasonListing>());

        Assert.Equal((player, position, "Goalkeeper"), (membership.PlayerId, membership.PositionId, membership.PositionName));
    }

    [Fact]
    public async Task SubjectNames_KeepSameIdSubjectsSeparatedByDomainScope()
    {
        var discipline = await _bed.CreateDisciplineAsync();
        var player = await _bed.CreatePlayerAsync(discipline);
        await using var context = _bed.Read();
        var team = new Team("Rovers", null, null, null, null, null);
        context.Teams.Add(team);
        context.Entry(team).Property<Guid>("Key").CurrentValue = player;
        context.Entry(team).Property<long>("Version").CurrentValue = 1;
        context.Entry(team).Property<Guid>("DisciplineId").CurrentValue = discipline;
        await context.SaveChangesAsync();

        var names = await new SportLookups(context).SubjectNames([
            (player, StatScope.Player),
            (player, StatScope.Team)
        ]);
        var playerName = names[(player, StatScope.Player)];
        var teamName = names[(player, StatScope.Team)];

        Assert.Equal("Ada Lovelace", playerName.Name);
        Assert.Equal("Ada", playerName.FirstName.GetOrElse(string.Empty));
        Assert.Equal("Lovelace", playerName.LastName.GetOrElse(string.Empty));
        Assert.Equal("Rovers", teamName.Name);
        Assert.True(teamName.FirstName.IsNone());
        Assert.True(teamName.LastName.IsNone());
    }

    [Fact]
    public async Task Lookups_HydrateRequiredAndOptionalDomainRelationships()
    {
        var world = await BuildAsync();
        var membershipId = (await _bed.ListAsync<PlayerSeasonListing>())
            .Single(row => row.PlayerId == world.Ada && row.SeasonId == world.Season).Id;
        var statRows = await _bed.ListAsync<StatListing>();
        var playerStat = statRows.Single(row => row.SubjectId == world.Ada && row.SeasonId == world.Season).Id;
        var teamStat = statRows.Single(row => row.SubjectId == world.Rovers).Id;
        await using var context = _bed.Read();
        var lookups = new SportLookups(context);

        var players = await lookups.Players([world.Ada, world.Bob]);
        Assert.Equal("Soccer", players[world.Ada].Discipline.Name);
        Assert.Equal("Goalkeeper", players[world.Ada].Position.Match(() => throw new InvalidOperationException(), value => value).Name);
        Assert.Equal("Soccer", players[world.Ada].Position.Match(() => throw new InvalidOperationException(), value => value).Discipline.Name);
        Assert.True(players[world.Bob].Position.IsNone());
        Assert.Equal("Soccer", (await lookups.Positions([world.Goalie]))[world.Goalie].Discipline.Name);
        Assert.Equal("Soccer", (await lookups.StatTypes([world.Goals]))[world.Goals].Discipline.Name);
        Assert.Equal("Soccer", (await lookups.Seasons([world.Season]))[world.Season].Discipline.Name);
        Assert.Equal("Soccer", (await lookups.Teams([world.Rovers]))[world.Rovers].Discipline.Name);

        var membership = (await lookups.Latest(context.PlayerSeasons, [membershipId]))[membershipId];
        Assert.Equal(("Ada", "2025/26", "Rovers"),
            (membership.Player.FirstName, membership.Season.Name, membership.Team.Name));
        Assert.Equal("Soccer", membership.Player.Discipline.Name);

        var stats = await lookups.Latest(context.Stats, [playerStat, teamStat]);
        Assert.Equal("2025/26", stats[playerStat].Season.Name);
        Assert.Equal("Goals", stats[playerStat].StatType.Name);
        Assert.Equal("Ada", stats[playerStat].Player.Match(() => throw new InvalidOperationException(), value => value).FirstName);
        Assert.True(stats[playerStat].Team.IsNone());
        Assert.Equal("Rovers", stats[teamStat].Team.Match(() => throw new InvalidOperationException(), value => value).Name);
        Assert.True(stats[teamStat].Player.IsNone());
    }

    [Fact]
    public async Task Find_ReturnsTheLatestVersionOrNone()
    {
        var world = await BuildAsync();
        await _bed.WithCommandsAsync<TeamDraft, VersionedSaveResult>(commands => commands.Update(world.Rovers, new TeamDraft(world.Soccer, "Rovers FC", null, null, null, null, null, null)));

        var found = await _bed.WithQueriesAsync<TeamListing, Option<TeamListing>>(queries => queries.Find(world.Rovers));
        var missing = await _bed.WithQueriesAsync<TeamListing, Option<TeamListing>>(queries => queries.Find(Guid.NewGuid()));

        Assert.Equal("Rovers FC", found.Match(() => string.Empty, team => team.Name));
        Assert.True(missing.IsNone());
    }

    [Fact]
    public async Task DeletedRowsAreListedOnlyInTheDeletedState()
    {
        var world = await BuildAsync();
        await _bed.WithCommandsAsync<PlayerDraft, bool>(commands => commands.Delete(world.Bob));

        Assert.Equal(["Ada"], (await _bed.ListAsync<PlayerListing>()).Select(row => row.FirstName));
        var deleted = Assert.Single(await _bed.ListAsync<PlayerListing>(DeletionState.Deleted));
        Assert.Equal((world.Bob, true), (deleted.Id, deleted.IsDeleted));
    }

    [Fact]
    public async Task DeletedListing_RestoresSoftDeleteScopeAfterCancellation()
    {
        await using var context = _bed.Read();
        var queries = new DisciplineQueries(context);
        var request = new SportListRequest(
            new ListRequest(new Flipper(1, 10), None, None),
            DeletionState.Deleted,
            SportFilter.Empty);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queries.List(request, cancellation.Token));

        Assert.False(context.SoftDelete.IncludesDeleted);
    }

    [Fact]
    public async Task DeletedLetters_RestoresOuterSoftDeleteScopeAfterCancellation()
    {
        await using var context = _bed.Read();
        var queries = new DisciplineQueries(context);
        var request = new SportListRequest(
            new ListRequest(new Flipper(1, 10), None, None),
            DeletionState.Deleted,
            SportFilter.Empty);
        using var outer = context.SoftDelete.IncludeDeleted();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queries.GetLetters(request, cancellation.Token));

        Assert.True(context.SoftDelete.IncludesDeleted);
    }

    [Fact]
    public async Task PlayerDetail_ShowsEverySeasonWithItsOwnPictureTeamAndStats()
    {
        var world = await BuildAsync();

        var detail = (await _bed.WithDetailsAsync(queries => queries.Player(world.Ada))).Match(() => null!, found => found);

        Assert.Equal(["2025/26", "2024/25"], detail.Seasons.Select(season => season.Season.Name));
        Assert.Equal(["Rovers", "United"], detail.Seasons.Select(season => season.Membership!.TeamName));
        Assert.Equal([12d, 3d], detail.Seasons.Select(season => Assert.Single(season.Stats).Value));
        Assert.Equal(25, detail.Player.Age);
        Assert.DoesNotContain("birthDate", JsonSerializer.Serialize(detail), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TeamDetail_GroupsTheRosterAndStatsBySeason()
    {
        var world = await BuildAsync();

        var detail = (await _bed.WithDetailsAsync(queries => queries.Team(world.Rovers))).Match(() => null!, found => found);

        var season = Assert.Single(detail.Seasons);
        Assert.Equal(world.Season, season.Season.Id);
        Assert.Equal(["Ada Lovelace"], season.Players.Select(player => player.PlayerName));
        Assert.Equal([("Ada", "Lovelace")], season.Players.Select(player => (player.PlayerFirstName, player.PlayerLastName)));
        Assert.Equal(["Wins"], season.Stats.Select(stat => stat.StatTypeName));
    }

    [Fact]
    public async Task SeasonAndDisciplineDetails_ListTheirTeamsAndCatalog()
    {
        var world = await BuildAsync();

        var season = (await _bed.WithDetailsAsync(queries => queries.Season(world.Season))).Match(() => null!, found => found);
        var discipline = (await _bed.WithDetailsAsync(queries => queries.Discipline(world.Soccer))).Match(() => null!, found => found);

        Assert.Equal([("Rovers", 1), ("United", 1)], season.Teams.Select(team => (team.Name, team.PlayerCount)));
        Assert.Equal((1, 2, 2), (discipline.Positions.Count, discipline.StatTypes.Count, discipline.Seasons.Count));
    }

    [Fact]
    public async Task DetailsOfUnknownEntitiesAreNone()
    {
        await BuildAsync();
        var unknown = Guid.NewGuid();

        Assert.True((await _bed.WithDetailsAsync(queries => queries.Team(unknown))).IsNone());
        Assert.True((await _bed.WithDetailsAsync(queries => queries.Player(unknown))).IsNone());
        Assert.True((await _bed.WithDetailsAsync(queries => queries.Season(unknown))).IsNone());
        Assert.True((await _bed.WithDetailsAsync(queries => queries.Discipline(unknown))).IsNone());
        Assert.True((await _bed.WithDetailsAsync(queries => queries.Leaderboards(unknown, 10))).IsNone());
    }

    [Fact]
    public async Task Leaderboard_RanksTiesEquallyAndLinksPlayersToTheirTeam()
    {
        var world = await BuildAsync();

        var board = (await _bed.WithDetailsAsync(queries => queries.Leaderboard(world.Season, world.Goals, 10))).Match(() => null!, found => found);

        Assert.Equal([1, 1], board.Entries.Select(entry => entry.Rank));
        Assert.Equal(["Ada Lovelace", "Bob Zed"], board.Entries.Select(entry => entry.SubjectName).Order());
        Assert.Equal(["Ada", "Bob"], board.Entries.Select(entry => entry.SubjectFirstName).Order());
        Assert.Equal(["Lovelace", "Zed"], board.Entries.Select(entry => entry.SubjectLastName).Order());
        Assert.Equal(["Rovers", "United"], board.Entries.Select(entry => entry.TeamName).Order());
    }

    [Fact]
    public async Task Leaderboard_OrdersLowerIsBetterAscendingAndHonoursTheLimit()
    {
        var soccer = await _bed.CreateDisciplineAsync();
        var season = await _bed.CreateSeasonAsync(soccer);
        var conceded = await _bed.CreateStatTypeAsync(soccer, "Conceded", StatScope.Team, false);
        var first = await _bed.CreateTeamAsync(soccer, "First");
        var second = await _bed.CreateTeamAsync(soccer, "Second");
        await _bed.CreateStatAsync(season, conceded, first, 30);
        await _bed.CreateStatAsync(season, conceded, second, 10);

        var board = (await _bed.WithDetailsAsync(queries => queries.Leaderboard(season, conceded, 1))).Match(() => null!, found => found);

        Assert.Equal(["Second"], board.Entries.Select(entry => entry.SubjectName));
        Assert.Equal(StatScope.Team, board.Entries[0].Scope);
    }

    [Fact]
    public async Task Leaderboard_OfAStatTypeFromAnotherSportIsNone()
    {
        var world = await BuildAsync();
        var saves = (await _bed.ListAsync<StatTypeListing>(filter: SportFilter.Empty with { Discipline = world.Hockey })).Single().Id;

        Assert.True((await _bed.WithDetailsAsync(queries => queries.Leaderboard(world.Season, saves, 10))).IsNone());
    }

    [Theory]
    [InlineData(2000, 2, 29, 2026, 2, 28, 26)]
    [InlineData(2000, 3, 1, 2026, 2, 28, 25)]
    [InlineData(1999, 12, 31, 2026, 1, 1, 26)]
    [InlineData(2026, 12, 31, 2026, 1, 1, -1)]
    [InlineData(2027, 1, 1, 2026, 12, 31, -1)]
    public void SeasonAgeAndRecencyCoverLeapAndBoundaryBranches(
        int birthYear, int birthMonth, int birthDay,
        int todayYear, int todayMonth, int todayDay, int expectedAge)
    {
        var birth = new DateOnly(birthYear, birthMonth, birthDay);
        var today = new DateOnly(todayYear, todayMonth, todayDay);

        Assert.Equal(expectedAge, birth.AgeOn(today));
    }

    [Fact]
    public void SeasonRecencyPrefersStartThenEndThenMinimum()
    {
        var start = new Season("start", new DateOnly(2026, 1, 2), new DateOnly(2026, 12, 1));
        var end = new Season("end", null, new DateOnly(2025, 12, 1));
        var none = new Season("none", null, null);

        Assert.Equal(new DateOnly(2026, 1, 2), start.Recency);
        Assert.Equal(new DateOnly(2025, 12, 1), end.Recency);
        Assert.Equal(DateOnly.MinValue, none.Recency);
    }

    [Fact]
    public void DictionaryFindCoversPresentMissingAndNoId()
    {
        var id = Guid.NewGuid();
        var rows = new Dictionary<Guid, Season>
        {
            [id] = new("season", null, null)
        };

        Assert.True(rows.Find(Some(id)).Match(() => false, _ => true));
        Assert.True(rows.Find(Some(Guid.NewGuid())).Match(() => true, _ => false));
        Assert.True(rows.Find((Option<Guid>)None).Match(() => true, _ => false));
    }

    [Fact]
    public async Task Leaderboards_ListOnlyTheBoardsThatHaveEntries()
    {
        var world = await BuildAsync();

        var boards = (await _bed.WithDetailsAsync(queries => queries.Leaderboards(world.Season, 10))).Match(() => null!, found => found);

        Assert.Equal(["Goals", "Wins"], boards.Boards.Select(board => board.StatType.Name).Order());
    }
}
