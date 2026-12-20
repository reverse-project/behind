using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database.Queries;

public sealed class SportDetailQueries(
    ISportContext context,
    IListingQueries<DisciplineListing> disciplines,
    IListingQueries<PositionListing> positions,
    IListingQueries<StatTypeListing> statTypes,
    IListingQueries<SeasonListing> seasons,
    IListingQueries<TeamListing> teams,
    IListingQueries<PlayerListing> players,
    IListingQueries<PlayerSeasonListing> memberships,
    IListingQueries<StatListing> stats) : ISportDetailQueries
{
    private sealed class StatReference(Guid key, Guid subjectId, double value)
    {
        public Guid Key { get; } = key;
        public Guid SubjectId { get; } = subjectId;
        public double Value { get; } = value;
    }

    private sealed class MembershipReference(Guid playerId, Guid seasonId, Guid teamId, Guid? pictureId)
    {
        public Guid PlayerId { get; } = playerId;
        public Guid SeasonId { get; } = seasonId;
        public Guid TeamId { get; } = teamId;
        public Guid? PictureId { get; } = pictureId;
    }

    private sealed class TeamLogo(Guid? id)
    {
        public Guid? Id { get; } = id;
    }

    public const int MaxItems = 500;

    private readonly SportLookups _lookups = new(context);

    public Task<Option<DisciplineDetail>> Discipline(Guid id, CancellationToken cancellationToken = default) =>
        disciplines.Find(id, cancellationToken).MapAsync(async discipline =>
        {
            var filter = SportFilter.Empty with { Discipline = id };

            return new DisciplineDetail(
                discipline,
                await Items(positions, filter, cancellationToken),
                await Items(statTypes, filter, cancellationToken),
                await Items(seasons, filter, cancellationToken));
        });

    public Task<Option<TeamDetail>> Team(Guid id, CancellationToken cancellationToken = default) =>
        teams.Find(id, cancellationToken).MapAsync(async team =>
        {
            var roster = await Items(memberships, SportFilter.Empty with { Team = id }, cancellationToken);
            var teamStats = await Items(stats, SportFilter.Empty with { Team = id }, cancellationToken);
            var refs = await SeasonRefs(roster.Select(row => row.SeasonId).Concat(teamStats.Select(row => row.SeasonId)), cancellationToken);

            return new TeamDetail(
                team,
                refs.Select(season => new TeamSeason(
                        season,
                        roster.Where(row => row.SeasonId == season.Id).ToList(),
                        teamStats.Where(row => row.SeasonId == season.Id).ToList()))
                    .ToList());
        });

    public Task<Option<PlayerDetail>> Player(Guid id, CancellationToken cancellationToken = default) =>
        players.Find(id, cancellationToken).MapAsync(async player =>
        {
            var history = await Items(memberships, SportFilter.Empty with { Player = id }, cancellationToken);
            var playerStats = await Items(stats, SportFilter.Empty with { Player = id }, cancellationToken);
            var refs = await SeasonRefs(history.Select(row => row.SeasonId).Concat(playerStats.Select(row => row.SeasonId)), cancellationToken);

            return new PlayerDetail(
                PlayerPublicListing.From(player),
                refs.Select(season => new PlayerSeasonDetail(
                        season,
                        history.FirstOrDefault(row => row.SeasonId == season.Id),
                        playerStats.Where(row => row.SeasonId == season.Id).ToList()))
                    .ToList());
        });

    public Task<Option<SeasonDetail>> Season(Guid id, CancellationToken cancellationToken = default) =>
        seasons.Find(id, cancellationToken).MapAsync(async season =>
        {
            var roster = await Items(memberships, SportFilter.Empty with { Season = id }, cancellationToken);
            var logos = await TeamLogos(roster.Select(row => row.TeamId), cancellationToken);

            return new SeasonDetail(
                season,
                roster.GroupBy(row => row.TeamId)
                    .Select(group => new SeasonTeam(
                        group.Key,
                        group.First().TeamName,
                        logos.Find(group.Key).Bind(logo => logo.Id.ToOption())
                            .Match<string?>(() => null, logo => SportFileTypes.TeamImage(logo)),
                        group.Count()))
                    .OrderBy(team => team.Name, StringComparer.CurrentCultureIgnoreCase)
                    .ToList());
        });

    public Task<Option<SeasonLeaderboards>> Leaderboards(
        Guid seasonId,
        int limit,
        CancellationToken cancellationToken = default) =>
        seasons.Find(seasonId, cancellationToken).MapAsync(async season =>
        {
            var types = await Items(statTypes, SportFilter.Empty with { Discipline = season.DisciplineId }, cancellationToken);
            var boards = new List<Leaderboard>();

            foreach (var statType in types)
            {
                boards.Add(await Board(season, statType, limit, cancellationToken));
            }

            return new SeasonLeaderboards(season, boards.Where(board => board.Entries.Count > 0).ToList());
        });

    public async Task<Option<Leaderboard>> Leaderboard(
        Guid seasonId,
        Guid statTypeId,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var season = await seasons.Find(seasonId, cancellationToken);
        var statType = await statTypes.Find(statTypeId, cancellationToken);

        var found =
            from s in season
            from t in statType
            where s.DisciplineId == t.DisciplineId
            select (Season: s, StatType: t);

        return await found.MapAsync(pair => Board(pair.Season, pair.StatType, limit, cancellationToken));
    }

    private async Task<Leaderboard> Board(
        SeasonListing season,
        StatTypeListing statType,
        int limit,
        CancellationToken cancellationToken)
    {
        var matching = context.ActiveLatest(context.Stats)
            .Where(stat => EF.Property<Guid>(stat, "SeasonId") == season.Id
                && EF.Property<Guid>(stat, "StatTypeId") == statType.Id);

        var ordered = statType.HigherIsBetter
            ? matching.OrderByDescending(stat => stat.Value)
            : matching.OrderBy(stat => stat.Value);

        var rows = await ordered
            .ThenBy(stat => EF.Property<Guid>(stat, VersionedColumns.Key))
            .Take(limit)
            .ToKeyedAsync(cancellationToken);

        return new Leaderboard(season, statType, await Entries(season.Id, statType.Scope, rows, cancellationToken));
    }

    private async Task<IReadOnlyList<LeaderboardEntry>> Entries(
        Guid seasonId,
        StatScope scope,
        IReadOnlyList<Keyed<Stat>> rows,
        CancellationToken cancellationToken)
    {
        var statKeys = rows.Select(row => row.Key).ToArray();
        var statRelations = await context.Stats.LatestOf(context.Stats)
            .Where(stat => statKeys.Contains(EF.Property<Guid>(stat, VersionedColumns.Key)))
            .Select(stat => new StatReference(
                EF.Property<Guid>(stat, VersionedColumns.Key),
                EF.Property<Guid>(stat, "SubjectId"),
                stat.Value))
            .ToListAsync(cancellationToken);
        var subjects = statRelations.Select(row => row.SubjectId).ToList();
        var playersById = scope == StatScope.Player
            ? await _lookups.Players(subjects, cancellationToken)
            : new Dictionary<Guid, Player>();
        var teamsById = scope == StatScope.Team
            ? await _lookups.Teams(subjects, cancellationToken)
            : new Dictionary<Guid, Team>();
        var rosterRows = scope == StatScope.Player
            ? await context.ActiveLatest(context.PlayerSeasons)
                .Where(membership => EF.Property<Guid>(membership, "SeasonId") == seasonId
                    && subjects.Contains(EF.Property<Guid>(membership, "PlayerId")))
                .Select(membership => new MembershipReference(
                    EF.Property<Guid>(membership, "PlayerId"),
                    EF.Property<Guid>(membership, "SeasonId"),
                    EF.Property<Guid>(membership, "TeamId"),
                    EF.Property<Guid?>(membership, "PictureId")))
                .ToListAsync(cancellationToken)
            : [];
        var roster = rosterRows.GroupBy(membership => membership.PlayerId)
            .ToDictionary(group => group.Key, group => group.First());
        var rosterTeams = await _lookups.Teams(roster.Values.Select(membership => membership.TeamId), cancellationToken);
        var teamLogos = await TeamLogos(subjects, cancellationToken);

        return rows
            .Select(row =>
            {
                var relation = statRelations.Single(value => value.Key == row.Key);
                var player = playersById.Find(relation.SubjectId);
                var team = teamsById.Find(relation.SubjectId);
                var membership = roster.TryGetValue(relation.SubjectId, out var found)
                    ? Some(found)
                    : None;
                var rosterTeam = membership.Bind(value => rosterTeams.Find(value.TeamId));

                return new LeaderboardEntry(
                    rows.TakeWhile(other => other.Entity.Value != row.Entity.Value).Count() + 1,
                    relation.SubjectId,
                    scope == StatScope.Player
                        ? player.Map(value => value.FullName).GetOrElse(string.Empty)
                        : team.Map(value => value.Name).GetOrElse(string.Empty),
                    player.Match<string?>(() => null, value => value.FirstName),
                    player.Match<string?>(() => null, value => value.LastName),
                    scope,
                    membership.Map(value => value.TeamId).ToNullable(),
                    rosterTeam.Match<string?>(() => null, value => value.Name),
                    membership.Bind(value => value.PictureId.ToOption())
                        .Match<string?>(() => null, picture => SportFileTypes.PlayerImage(picture)),
                    teamLogos.Find(relation.SubjectId).Bind(logo => logo.Id.ToOption())
                        .Match<string?>(() => null, logo => SportFileTypes.TeamImage(logo)),
                    row.Entity.Value);
            })
            .ToList();
    }

    private async Task<IReadOnlyDictionary<Guid, TeamLogo>> TeamLogos(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken)
    {
        var keys = ids.Distinct().ToArray();
        return await context.Teams.LatestOf(context.Teams)
            .Where(team => keys.Contains(EF.Property<Guid>(team, VersionedColumns.Key)))
            .Select(team => new
            {
                Key = EF.Property<Guid>(team, VersionedColumns.Key),
                LogoId = EF.Property<Guid?>(team, "LogoId")
            })
            .ToDictionaryAsync(team => team.Key, team => new TeamLogo(team.LogoId), cancellationToken);
    }

    private async Task<IReadOnlyList<SeasonRef>> SeasonRefs(IEnumerable<Guid> ids, CancellationToken cancellationToken)
    {
        var found = await _lookups.Seasons(ids, cancellationToken);

        return found
            .Select(season => (Id: season.Key, Season: season.Value))
            .OrderByDescending(item => item.Season.Recency)
            .ThenByDescending(item => item.Season.Name)
            .Select(item => new SeasonRef(item.Id, item.Season.Name, item.Season.StartsOn, item.Season.EndsOn))
            .ToList();
    }

    private static async Task<IReadOnlyList<TListing>> Items<TListing>(
        IListingQueries<TListing> queries,
        SportFilter filter,
        CancellationToken cancellationToken) =>
        (await queries.List(
            new SportListRequest(new ListRequest(new Flipper(1, MaxItems), None, None), DeletionState.Active, filter),
            cancellationToken))
        .Results.Match(() => [], items => items.ToList());
}
