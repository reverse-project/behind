using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database.Queries;

public sealed class PlayerSeasonQueries(ISportContext context) : ListingQueries<PlayerSeason, PlayerSeasonListing>(context)
{
    private sealed class MembershipRow(Guid key, Guid playerId, Guid seasonId, Guid teamId, int? shirtNumber, Guid? pictureId)
    {
        public Guid Key { get; } = key;
        public Guid PlayerId { get; } = playerId;
        public Guid SeasonId { get; } = seasonId;
        public Guid TeamId { get; } = teamId;
        public int? ShirtNumber { get; } = shirtNumber;
        public Guid? PictureId { get; } = pictureId;
    }

    protected override IQueryable<PlayerSeason> Set => Context.PlayerSeasons;

    protected override IOrderedQueryable<PlayerSeason> Order(IQueryable<PlayerSeason> rows)
    {
        var players = Context.ActiveLatest(Context.Players);

        return rows
            .OrderBy(membership => players
                .Where(player => EF.Property<Guid>(player, VersionedColumns.Key) == EF.Property<Guid>(membership, "PlayerId"))
                .Select(player => player.LastName.ToLower())
                .FirstOrDefault())
            .ThenBy(membership => players
                .Where(player => EF.Property<Guid>(player, VersionedColumns.Key) == EF.Property<Guid>(membership, "PlayerId"))
                .Select(player => player.FirstName.ToLower())
                .FirstOrDefault())
            .ThenByDescending(membership => EF.Property<Guid>(membership, VersionedColumns.Key));
    }

    protected override IQueryable<PlayerSeason> Narrow(
        IQueryable<PlayerSeason> rows,
        SportFilter filter,
        Option<string> term)
    {
        var players = Context.ActiveLatest(Context.Players);

        return rows
            .Narrowed(filter.Player, id => membership => EF.Property<Guid>(membership, "PlayerId") == id)
            .Narrowed(filter.Season, id => membership => EF.Property<Guid>(membership, "SeasonId") == id)
            .Narrowed(filter.Team, id => membership => EF.Property<Guid>(membership, "TeamId") == id)
            .Narrowed(
                term,
                text => membership => players.Any(player =>
                    EF.Property<Guid>(player, VersionedColumns.Key) == EF.Property<Guid>(membership, "PlayerId")
                    && ((player.FirstName + " " + player.LastName).ToLower().Contains(text)
                        || (player.LastName + " " + player.FirstName).ToLower().Contains(text))));
    }

    protected override async Task<IReadOnlyList<PlayerSeasonListing>> Present(
        IReadOnlyList<Keyed<PlayerSeason>> rows,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        var keys = rows.Select(row => row.Key).ToArray();
        var relations = await Context.PlayerSeasons.LatestOf(Context.PlayerSeasons)
            .Where(membership => keys.Contains(EF.Property<Guid>(membership, VersionedColumns.Key)))
            .Select(membership => new MembershipRow(
                EF.Property<Guid>(membership, VersionedColumns.Key),
                EF.Property<Guid>(membership, "PlayerId"),
                EF.Property<Guid>(membership, "SeasonId"),
                EF.Property<Guid>(membership, "TeamId"),
                membership.ShirtNumber,
                EF.Property<Guid?>(membership, "PictureId")))
            .ToListAsync(cancellationToken);
        var playerIds = relations.Select(row => row.PlayerId).Distinct().ToArray();
        var playerPositions = await PlayerPositions(playerIds, cancellationToken);
        var players = await Lookups.Players(playerIds, cancellationToken);
        var positions = await Lookups.Positions(playerPositions.Values.Where(id => id.HasValue).Select(id => id!.Value), cancellationToken);
        var seasons = await Lookups.Seasons(relations.Select(row => row.SeasonId), cancellationToken);
        var teams = await Lookups.Teams(relations.Select(row => row.TeamId), cancellationToken);

        return rows
            .Select(row =>
            {
                var relation = relations.Single(value => value.Key == row.Key);
                var player = players.Find(relation.PlayerId);
                var positionId = playerPositions.GetValueOrDefault(relation.PlayerId);

                return new PlayerSeasonListing(
                    row.Key,
                    relation.PlayerId,
                    player.Map(found => found.FullName).GetOrElse(string.Empty),
                    player.Map(found => found.FirstName).GetOrElse(string.Empty),
                    player.Map(found => found.LastName).GetOrElse(string.Empty),
                    positionId,
                    positionId.ToOption()
                        .Bind(positionId => positions.Find(positionId))
                        .Match<string?>(() => null, position => position.Name),
                    relation.SeasonId,
                    seasons.Find(relation.SeasonId).Map(season => season.Name).GetOrElse(string.Empty),
                    relation.TeamId,
                    teams.Find(relation.TeamId).Map(team => team.Name).GetOrElse(string.Empty),
                    relation.ShirtNumber,
                    relation.PictureId,
                    state == DeletionState.Deleted);
            })
            .ToList();
    }

    private async Task<IReadOnlyDictionary<Guid, Guid?>> PlayerPositions(
        IReadOnlyCollection<Guid> playerIds,
        CancellationToken cancellationToken)
    {
        using var scope = Context.SoftDelete.IncludeDeleted();

        return await Context.Players.LatestOf(Context.Players)
            .Where(player => playerIds.Contains(EF.Property<Guid>(player, VersionedColumns.Key)))
            .Select(player => new
            {
                Key = EF.Property<Guid>(player, VersionedColumns.Key),
                PositionId = EF.Property<Guid?>(player, "PositionId")
            })
            .ToDictionaryAsync(row => row.Key, row => row.PositionId, cancellationToken);
    }
}
