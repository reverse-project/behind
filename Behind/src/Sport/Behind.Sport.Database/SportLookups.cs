using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database;

public sealed class SportLookups(ISportContext context)
{
    public Task<IReadOnlyDictionary<Guid, Discipline>> Disciplines(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default) =>
        Latest(context.Disciplines, ids, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, Position>> Positions(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default) =>
        Latest(context.Positions, ids, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, StatType>> StatTypes(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default) =>
        Latest(context.StatTypes, ids, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, Season>> Seasons(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default) =>
        Latest(context.Seasons, ids, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, Team>> Teams(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default) =>
        Latest(context.Teams, ids, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, Player>> Players(
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default) =>
        Latest(context.Players, ids, cancellationToken);

    public async Task<IReadOnlyDictionary<(Guid Id, StatScope Scope), SubjectLabel>> SubjectNames(
        IEnumerable<(Guid Id, StatScope Scope)> subjects,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var listed = subjects.Distinct().ToList();
        var players = await Players(listed.Where(subject => subject.Scope == StatScope.Player).Select(subject => subject.Id), cancellationToken);
        var teams = await Teams(listed.Where(subject => subject.Scope == StatScope.Team).Select(subject => subject.Id), cancellationToken);

        var labels = players
            .ToDictionary(
                player => (player.Key, StatScope.Player),
                player => new SubjectLabel(player.Value.FullName, Some(player.Value.FirstName), Some(player.Value.LastName)))
            .Concat(teams.ToDictionary(
                team => (team.Key, StatScope.Team),
                team => new SubjectLabel(team.Value.Name, None, None)))
            .ToDictionary(label => label.Key, label => label.Value);
        await transaction.CommitAsync(cancellationToken);

        return labels;
    }

    public async Task<IReadOnlyDictionary<Guid, TEntity>> Latest<TEntity>(
        IQueryable<TEntity> set,
        IEnumerable<Guid> ids,
        CancellationToken cancellationToken = default)
        where TEntity : class
    {
        var keys = ids.Distinct().ToList();

        if (keys.Count == 0)
        {
            return new Dictionary<Guid, TEntity>();
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        using var scope = context.SoftDelete.IncludeDeleted();

        var rows = (await set.OfKeys(keys).ToKeyedAsync(cancellationToken)).Latest().ToList();
        if (rows.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return new Dictionary<Guid, TEntity>();
        }

        var type = typeof(TEntity);
        var disciplineIds = type == typeof(Position) || type == typeof(StatType) || type == typeof(Season)
                            || type == typeof(Team) || type == typeof(Player)
            ? await References(set, keys, "DisciplineId", cancellationToken)
            : new Dictionary<Guid, Guid>();
        var disciplines = await Disciplines(disciplineIds.Values, cancellationToken);
        var positionIds = type == typeof(Player)
            ? await OptionalReferences(set, keys, "PositionId", cancellationToken)
            : new Dictionary<Guid, Guid?>();
        var positions = await Positions(positionIds.Values.OfType<Guid>(), cancellationToken);
        var playerIds = type == typeof(PlayerSeason)
            ? await References(set, keys, "PlayerId", cancellationToken)
            : new Dictionary<Guid, Guid>();
        var seasonIds = type == typeof(PlayerSeason) || type == typeof(Stat)
            ? await References(set, keys, "SeasonId", cancellationToken)
            : new Dictionary<Guid, Guid>();
        var teamIds = type == typeof(PlayerSeason)
            ? await References(set, keys, "TeamId", cancellationToken)
            : new Dictionary<Guid, Guid>();
        var statTypeIds = type == typeof(Stat)
            ? await References(set, keys, "StatTypeId", cancellationToken)
            : new Dictionary<Guid, Guid>();
        var subjectIds = type == typeof(Stat)
            ? await References(set, keys, "SubjectId", cancellationToken)
            : new Dictionary<Guid, Guid>();
        var statTypes = await StatTypes(statTypeIds.Values, cancellationToken);
        var players = await Players(playerIds.Values.Concat(subjectIds
            .Where(item => Required(statTypes, statTypeIds[item.Key]).Scope == StatScope.Player)
            .Select(item => item.Value)), cancellationToken);
        var seasons = await Seasons(seasonIds.Values, cancellationToken);
        var teams = await Teams(teamIds.Values.Concat(subjectIds
            .Where(item => Required(statTypes, statTypeIds[item.Key]).Scope == StatScope.Team)
            .Select(item => item.Value)), cancellationToken);

        var results = rows.ToDictionary(row => row.Key, row =>
        {
            object projected = row.Entity switch
            {
                Position position => position with { Discipline = Required(disciplines, disciplineIds[row.Key]) },
                StatType statType => statType with { Discipline = Required(disciplines, disciplineIds[row.Key]) },
                Season season => season with { Discipline = Required(disciplines, disciplineIds[row.Key]) },
                Team team => team with { Discipline = Required(disciplines, disciplineIds[row.Key]) },
                Player player => player with
                {
                    Discipline = Required(disciplines, disciplineIds[row.Key]),
                    Position = positionIds[row.Key].ToOption().Bind(id => positions.Find(id))
                },
                PlayerSeason membership => membership with
                {
                    Player = Required(players, playerIds[row.Key]),
                    Season = Required(seasons, seasonIds[row.Key]),
                    Team = Required(teams, teamIds[row.Key])
                },
                Stat stat => stat with
                {
                    Season = Required(seasons, seasonIds[row.Key]),
                    StatType = Required(statTypes, statTypeIds[row.Key]),
                    Player = Required(statTypes, statTypeIds[row.Key]).Scope == StatScope.Player
                        ? Some(Required(players, subjectIds[row.Key])) : None,
                    Team = Required(statTypes, statTypeIds[row.Key]).Scope == StatScope.Team
                        ? Some(Required(teams, subjectIds[row.Key])) : None
                },
                _ => row.Entity
            };
            return projected is TEntity result
                ? result
                : throw new InvalidOperationException($"Invalid projection for {type.Name}.");
        });
        await transaction.CommitAsync(cancellationToken);

        return results;
    }

    private static async Task<Dictionary<Guid, Guid>> References<TEntity>(
        IQueryable<TEntity> set,
        IReadOnlyCollection<Guid> keys,
        string property,
        CancellationToken cancellationToken)
        where TEntity : class =>
        await set.OfKeys(keys).LatestOf(set)
            .Select(entity => new
            {
                Key = EF.Property<Guid>(entity, VersionedColumns.Key),
                Id = EF.Property<Guid>(entity, property)
            })
            .ToDictionaryAsync(row => row.Key, row => row.Id, cancellationToken);

    private static async Task<Dictionary<Guid, Guid?>> OptionalReferences<TEntity>(
        IQueryable<TEntity> set,
        IReadOnlyCollection<Guid> keys,
        string property,
        CancellationToken cancellationToken)
        where TEntity : class =>
        await set.OfKeys(keys).LatestOf(set)
            .Select(entity => new
            {
                Key = EF.Property<Guid>(entity, VersionedColumns.Key),
                Id = EF.Property<Guid?>(entity, property)
            })
            .ToDictionaryAsync(row => row.Key, row => row.Id, cancellationToken);

    private static TEntity Required<TEntity>(IReadOnlyDictionary<Guid, TEntity> rows, Guid id)
        where TEntity : class =>
        rows.TryGetValue(id, out var entity)
            ? entity
            : throw new InvalidOperationException($"Missing {typeof(TEntity).Name} {id}.");
}
