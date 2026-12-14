using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database;

public static class SportQueryExtensions
{
    extension(ISportContext context)
    {
        public IQueryable<TEntity> ActiveLatest<TEntity>(IQueryable<TEntity> set)
            where TEntity : class =>
            context.InDeletionState(set, DeletionState.Active).LatestOf(set);
    }

    extension<TValue>(IReadOnlyDictionary<Guid, TValue> rows) where TValue : class
    {
        public Option<TValue> Find(Option<Guid> id) =>
            id.Bind(key => rows.TryGetValue(key, out var found) ? Some(found) : None);
    }

    extension(Season season)
    {
        public DateOnly Recency => season.StartsOn ?? season.EndsOn ?? DateOnly.MinValue;
    }

    extension(DateOnly birthDate)
    {
        public int AgeOn(DateOnly today) =>
            today.Year - birthDate.Year - (today < birthDate.AddYears(today.Year - birthDate.Year) ? 1 : 0);
    }
}
