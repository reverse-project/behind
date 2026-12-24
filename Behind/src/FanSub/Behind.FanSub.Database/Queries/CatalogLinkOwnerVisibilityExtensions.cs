using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.Database.Queries;

public static class CatalogLinkOwnerVisibilityExtensions
{
    extension(IFanSubContext context)
    {
        public async Task<bool> IsVisibleCatalogLinkOwner(
            CatalogLinkOwnerScope ownerScope,
            Guid ownerId,
            CancellationToken cancellationToken = default)
        {
            var properties = context.InDeletionState(context.IntellectualProperties, DeletionState.Active)
                .LatestOf(context.IntellectualProperties);
            switch (ownerScope)
            {
                case CatalogLinkOwnerScope.IntellectualProperty:
                {
                    var property = await properties.OfKey(ownerId)
                        .Select(row => EF.Property<Guid>(row, VersionedColumns.Key))
                        .SingleOrDefaultAsync(cancellationToken);
                    return property != Guid.Empty && IsVisible(nameof(IntellectualProperty), property, context);
                }
                case CatalogLinkOwnerScope.Work:
                {
                    var owner = await context.InDeletionState(context.Works, DeletionState.Active)
                        .LatestOf(context.Works)
                        .OfKey(ownerId)
                        .Join(properties,
                            work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                            property => EF.Property<Guid>(property, VersionedColumns.Key),
                            (work, property) => new
                            {
                                WorkId = EF.Property<Guid>(work, VersionedColumns.Key),
                                IntellectualPropertyId = EF.Property<Guid>(property, VersionedColumns.Key)
                            })
                        .SingleOrDefaultAsync(cancellationToken);
                    return owner is not null
                           && IsVisible(nameof(Work), owner.WorkId, context)
                           && IsVisible(nameof(IntellectualProperty), owner.IntellectualPropertyId, context);
                }
                case CatalogLinkOwnerScope.WorkUnit:
                {
                    var owner = await context.InDeletionState(context.WorkUnits, DeletionState.Active)
                        .LatestOf(context.WorkUnits)
                        .OfKey(ownerId)
                        .Join(context.InDeletionState(context.Works, DeletionState.Active)
                                .LatestOf(context.Works),
                            unit => EF.Property<Guid>(unit, "WorkId"),
                            work => EF.Property<Guid>(work, VersionedColumns.Key),
                            (unit, work) => new
                            {
                                UnitId = EF.Property<Guid>(unit, VersionedColumns.Key),
                                WorkId = EF.Property<Guid>(work, VersionedColumns.Key),
                                IntellectualPropertyId = EF.Property<Guid>(work, "IntellectualPropertyId")
                            })
                        .Join(properties,
                            row => row.IntellectualPropertyId,
                            property => EF.Property<Guid>(property, VersionedColumns.Key),
                            (row, property) => new
                            {
                                row.UnitId,
                                row.WorkId,
                                IntellectualPropertyId = EF.Property<Guid>(property, VersionedColumns.Key)
                            })
                        .SingleOrDefaultAsync(cancellationToken);
                    return owner is not null
                           && IsVisible(nameof(WorkUnit), owner.UnitId, context)
                           && IsVisible(nameof(Work), owner.WorkId, context)
                           && IsVisible(nameof(IntellectualProperty), owner.IntellectualPropertyId, context);
                }
                case CatalogLinkOwnerScope.WorkGroup:
                {
                    var owner = await context.InDeletionState(context.WorkGroups, DeletionState.Active)
                        .LatestOf(context.WorkGroups)
                        .OfKey(ownerId)
                        .Join(context.InDeletionState(context.Works, DeletionState.Active).LatestOf(context.Works)
                                .Where(work => work.Kind == WorkKind.Manga || work.Kind == WorkKind.AnimeSeries
                                               || work.Kind == WorkKind.LightNovel || work.Kind == WorkKind.VisualNovel),
                            group => EF.Property<Guid>(group, "WorkId"),
                            work => EF.Property<Guid>(work, VersionedColumns.Key),
                            (group, work) => new
                            {
                                GroupId = EF.Property<Guid>(group, VersionedColumns.Key),
                                WorkId = EF.Property<Guid>(work, VersionedColumns.Key),
                                IntellectualPropertyId = EF.Property<Guid>(work, "IntellectualPropertyId")
                            })
                        .Join(properties,
                            row => row.IntellectualPropertyId,
                            property => EF.Property<Guid>(property, VersionedColumns.Key),
                            (row, property) => new
                            {
                                row.GroupId,
                                row.WorkId,
                                IntellectualPropertyId = EF.Property<Guid>(property, VersionedColumns.Key)
                            })
                        .SingleOrDefaultAsync(cancellationToken);
                    return owner is not null
                           && IsVisible(nameof(WorkGroup), owner.GroupId, context)
                           && IsVisible(nameof(Work), owner.WorkId, context)
                           && IsVisible(nameof(IntellectualProperty), owner.IntellectualPropertyId, context);
                }
                default:
                    return false;
            }
        }
    }

    private static bool IsVisible(string entityType, Guid id, IFanSubContext context)
    {
        return (context is not IContentRestrictionContext restrictions
                || !restrictions.HiddenContentIds.Contains(id))
               && (context is not IContentLocaleContext locales
                   || !locales.HiddenLocaleContentKeys.Contains(
                       $"{entityType}:{id.ToString().ToLowerInvariant()}"));
    }
}
