using Behind.Common;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubFavourites(IFanSubContext context) : IFanSubFavourites
{
    private IQueryable<FanSubFavourite> Favourites => context.Context.Set<FanSubFavourite>();

    public Task<bool> IsVisible(string kind, Guid targetId, CancellationToken cancellationToken = default)
    {
        var releases = new FanSubCatalogQueries(context).PublicReleaseRows();
        return kind switch
        {
            FanSubFavouriteKinds.IntellectualProperty => IsVisibleProperty(targetId, cancellationToken),
            FanSubFavouriteKinds.Work =>
                releases.AnyAsync(release => release.WorkId == targetId, cancellationToken),
            FanSubFavouriteKinds.WorkUnit =>
                releases.AnyAsync(release => release.WorkUnitId == targetId, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private async Task<bool> IsVisibleProperty(Guid targetId, CancellationToken cancellationToken) =>
        !(await new FanSubCatalogQueries(context).FindPublicIntellectualProperty(targetId, cancellationToken)).IsNone();

    public Task<bool> Has(Guid userId, string kind, Guid targetId, CancellationToken cancellationToken = default) =>
        Favourites.AnyAsync(favourite => favourite.UserId == userId
                                         && favourite.TargetKind == kind
                                         && favourite.TargetId == targetId, cancellationToken);

    public async Task Add(Guid userId, string kind, Guid targetId, CancellationToken cancellationToken = default)
    {
        var provider = context.Context.Database.ProviderName;
        FormattableString command = provider switch
        {
            "Microsoft.EntityFrameworkCore.Sqlite" =>
                $"INSERT OR IGNORE INTO \"FanSubFavourites\" (\"UserId\", \"TargetKind\", \"TargetId\") VALUES ({userId}, {kind}, {targetId})",
            "Npgsql.EntityFrameworkCore.PostgreSQL" =>
                $"INSERT INTO \"FanSubFavourites\" (\"UserId\", \"TargetKind\", \"TargetId\") VALUES ({userId}, {kind}, {targetId}) ON CONFLICT DO NOTHING",
            _ => throw new NotSupportedException($"Database provider '{provider}' does not support FanSub favourites.")
        };
        await context.Context.Database.ExecuteSqlAsync(command, cancellationToken);
    }

    public async Task Remove(Guid userId, string kind, Guid targetId, CancellationToken cancellationToken = default) =>
        await Favourites.Where(favourite => favourite.UserId == userId
                                             && favourite.TargetKind == kind
                                             && favourite.TargetId == targetId)
            .ExecuteDeleteAsync(cancellationToken);

    public async Task<IReadOnlyList<FanSubFavouriteListing>> ListForUser(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var favourites = await Favourites.Where(favourite => favourite.UserId == userId)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (favourites.Any(favourite => !FanSubFavouriteKinds.IsValid(favourite.TargetKind)
                                        || favourite.TargetId == Guid.Empty))
        {
            throw new InvalidOperationException("A stored FanSub favourite has an invalid target.");
        }
        var properties = favourites.Where(favourite => favourite.TargetKind == FanSubFavouriteKinds.IntellectualProperty)
            .Select(favourite => favourite.TargetId).ToArray();
        var works = favourites.Where(favourite => favourite.TargetKind == FanSubFavouriteKinds.Work)
            .Select(favourite => favourite.TargetId).ToArray();
        var units = favourites.Where(favourite => favourite.TargetKind == FanSubFavouriteKinds.WorkUnit)
            .Select(favourite => favourite.TargetId).ToArray();
        if (favourites.Count == 0)
        {
            return [];
        }

        var catalogProperties = properties.Length == 0
            ? []
            : await new FanSubCatalogQueries(context).ListPublicFavouriteProperties(properties, cancellationToken);
        var catalogPropertiesById = catalogProperties.ToDictionary(property => property.Id);
        var releases = await new FanSubCatalogQueries(context).PublicReleaseRows()
            .Where(release => properties.Contains(release.IntellectualPropertyId)
                              || works.Contains(release.WorkId)
                              || units.Contains(release.WorkUnitId))
            .Select(release => new
            {
                ReleaseId = release.Id,
                release.IntellectualPropertyId,
                release.IntellectualPropertyName,
                release.WorkId,
                release.WorkName,
                release.WorkUnitId,
                release.WorkUnitName
            })
            .Distinct()
            .OrderBy(release => release.ReleaseId)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var propertiesById = releases.GroupBy(release => release.IntellectualPropertyId)
            .ToDictionary(group => group.Key, group => group.First());
        var worksById = releases.GroupBy(release => release.WorkId)
            .ToDictionary(group => group.Key, group => group.First());
        var unitsById = releases.GroupBy(release => release.WorkUnitId)
            .ToDictionary(group => group.Key, group => group.First());

        return favourites.Select(favourite =>
            {
                if (favourite.TargetKind == FanSubFavouriteKinds.IntellectualProperty)
                {
                    if (!catalogPropertiesById.TryGetValue(favourite.TargetId, out var property))
                    {
                        return null;
                    }
                    var release = propertiesById.GetValueOrDefault(favourite.TargetId);
                    return new FanSubFavouriteListing(favourite.TargetKind, favourite.TargetId, property.Name,
                        property.Id, property.Name, null, release is null ? None : Some(release.ReleaseId));
                }
                var match = favourite.TargetKind switch
                {
                    FanSubFavouriteKinds.Work => worksById.GetValueOrDefault(favourite.TargetId),
                    FanSubFavouriteKinds.WorkUnit => unitsById.GetValueOrDefault(favourite.TargetId),
                    _ => throw new InvalidOperationException("The favourite target kind is invalid.")
                };
                if (match is null)
                {
                    return null;
                }
                var name = favourite.TargetKind switch
                {
                    FanSubFavouriteKinds.Work => match.WorkName,
                    FanSubFavouriteKinds.WorkUnit => match.WorkUnitName,
                    _ => throw new InvalidOperationException("The favourite target kind is invalid.")
                };
                return new FanSubFavouriteListing(favourite.TargetKind, favourite.TargetId, name,
                    match.IntellectualPropertyId, match.IntellectualPropertyName, match.WorkName, Some(match.ReleaseId));
            })
            .Where(favourite => favourite is not null)
            .Select(favourite => favourite!)
            .OrderBy(favourite => favourite.Kind)
            .ThenBy(favourite => favourite.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(favourite => favourite.Id)
            .ToArray();
    }

    public Task<long> CountForProperty(Guid propertyId, CancellationToken cancellationToken = default) =>
        Favourites.LongCountAsync(favourite => favourite.TargetKind == FanSubFavouriteKinds.IntellectualProperty
                                                && favourite.TargetId == propertyId, cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListPropertyUsers(
        Guid propertyId, int offset, int limit, CancellationToken cancellationToken = default) =>
        await Favourites.Where(favourite => favourite.TargetKind == FanSubFavouriteKinds.IntellectualProperty
                                            && favourite.TargetId == propertyId)
            .OrderBy(favourite => favourite.UserId)
            .Skip(offset)
            .Take(limit)
            .Select(favourite => favourite.UserId)
            .ToListAsync(cancellationToken);
}
