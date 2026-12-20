using System.Linq.Expressions;
using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database.Queries;

public sealed class PositionQueries(ISportContext context) : ListingQueries<Position, PositionListing>(context)
{
    protected override IQueryable<Position> Set => Context.Positions;

    protected override Option<Expression<Func<Position, string>>> Label => LabelledBy(position => position.Name);

    protected override IOrderedQueryable<Position> Order(IQueryable<Position> rows) =>
        rows.OrderBy(position => position.SortOrder)
            .ThenBy(position => position.Name.ToLower())
            .ThenBy(position => EF.Property<Guid>(position, VersionedColumns.Key));

    protected override IQueryable<Position> Narrow(IQueryable<Position> rows, SportFilter filter, Option<string> term) =>
        rows.Narrowed(filter.Discipline, id => position => EF.Property<Guid>(position, "DisciplineId") == id)
            .Narrowed(
                term,
                text => position => position.Name.ToLower().Contains(text)
                                    || position.Abbreviation.ToLower().Contains(text));

    protected override async Task<IReadOnlyList<PositionListing>> Present(
        IReadOnlyList<Keyed<Position>> rows,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        var keys = rows.Select(row => row.Key).ToArray();
        var relations = await Context.Positions.LatestOf(Context.Positions)
            .Where(position => keys.Contains(EF.Property<Guid>(position, VersionedColumns.Key)))
            .Select(position => new
            {
                Key = EF.Property<Guid>(position, VersionedColumns.Key),
                DisciplineId = EF.Property<Guid>(position, "DisciplineId")
            })
            .ToDictionaryAsync(row => row.Key, row => row.DisciplineId, cancellationToken);
        var disciplines = await Lookups.Disciplines(relations.Values, cancellationToken);

        return rows
            .Select(row => new PositionListing(
                row.Key,
                relations[row.Key],
                disciplines.Find(relations[row.Key]).Map(discipline => discipline.Name).GetOrElse(string.Empty),
                row.Entity.Name,
                row.Entity.Abbreviation,
                row.Entity.SortOrder,
                state == DeletionState.Deleted))
            .ToList();
    }
}
