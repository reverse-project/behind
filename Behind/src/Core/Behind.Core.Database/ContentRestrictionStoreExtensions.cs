using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public static class ContentRestrictionStoreExtensions
{
    extension(AbstractCoreContext context)
    {
        public async Task<Option<int>> StageCopyContentRestriction(
            string entityType, Guid sourceId, Guid targetId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(entityType)
                || context.RestrictedContentTypes.Count(type => type.Name == entityType) != 1)
            {
                throw new ArgumentException("A registered age-restricted entity type is required.", nameof(entityType));
            }

            if (sourceId == Guid.Empty)
            {
                throw new ArgumentException("A source logical ID is required.", nameof(sourceId));
            }

            if (targetId == Guid.Empty || targetId == sourceId)
            {
                throw new ArgumentException("A distinct target logical ID is required.", nameof(targetId));
            }

            if (context.Database.CurrentTransaction is null)
            {
                throw new InvalidOperationException("Restriction copying requires a caller-owned transaction.");
            }

            if (context.ChangeTracker.Entries<ContentRestriction>().Any(entry =>
                    entry.Entity.EntityType == entityType
                    && (entry.Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue == sourceId
                        || entry.Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue == targetId)
                    && (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                        || context.Restores.IsMarked(entry.Entity) || context.HardDeletes.IsMarked(entry.Entity))))
            {
                throw new InvalidOperationException("Save pending source or target restriction changes before copying.");
            }

            var all = context.ContentRestrictions.AsNoTracking().IgnoreQueryFilters();
            if (await all.AnyAsync(item => item.EntityType == entityType
                                           && EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == targetId,
                    cancellationToken))
            {
                throw new InvalidOperationException("The target already has restriction history.");
            }

            var source = await all.LatestOf(all)
                .Where(item => item.EntityType == entityType
                               && EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == sourceId)
                .InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Active)
                .Select(item => new
                {
                    Key = EF.Property<Guid>(item, VersionedColumns.Key),
                    Version = EF.Property<long>(item, VersionedColumns.Version),
                    item.MinimumAge
                })
                .ToListAsync(cancellationToken);
            if (source.Count > 1)
            {
                throw new InvalidOperationException("The source has multiple active direct restrictions.");
            }

            if (source.Count == 0)
            {
                return None;
            }

            var restriction = source[0];
            var age = restriction.MinimumAge;
            if (restriction.Key == Guid.Empty || restriction.Version < VersionedColumns.FirstVersion
                || age is < 0 or > ContentAgePolicy.MaximumAge)
            {
                throw new InvalidOperationException("The source restriction has an invalid identity or minimum age.");
            }

            cancellationToken.ThrowIfCancellationRequested();
            var key = Guid.CreateVersion7();
            var assignment = new ContentRestriction(entityType, age);
            context.ContentRestrictions.Add(assignment);
            context.Entry(assignment).StampVersionedKey(key, VersionedColumns.FirstVersion);
            context.Entry(assignment).Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue = targetId;
            return Some(age);
        }
    }
}
