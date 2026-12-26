using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public static class ContentLocaleQueryExtensions
{
    extension(AbstractCoreContext context)
    {
        public async Task<Option<string>> FindContentLocale(
            string entityType, Guid entityId, CancellationToken cancellationToken = default) =>
            (await context.ContentLocales.LatestOf(context.ContentLocales)
                .Where(item => item.EntityType == entityType
                               && EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty) == entityId)
                .Select(item => item.Locale).SingleOrDefaultAsync(cancellationToken)).ToOption();

        public async Task StageContentLocale(
            string entityType, Guid entityId, Option<string> locale, CancellationToken cancellationToken = default)
        {
            using var scope = context.SoftDelete.IncludeDeleted();
            var previous = await context.ContentLocales
                .Where(item => item.EntityType == entityType
                               && EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty) == entityId)
                .OrderByDescending(item => EF.Property<long>(item, VersionedColumns.Version))
                .Select(item => new
                {
                    Key = EF.Property<Guid>(item, VersionedColumns.Key),
                    Version = EF.Property<long>(item, VersionedColumns.Version),
                    item.Locale
                }).FirstOrDefaultAsync(cancellationToken);
            var deleted = previous is not null && await context.IsDeletedAsync(nameof(ContentLocale),
                previous.Key.ToString() + ":" + previous.Version, cancellationToken);
            if (previous is not null && previous.Locale.ToOption() == locale && !deleted)
            {
                return;
            }

            var key = previous?.Key ?? Guid.CreateVersion7();
            var version = (previous?.Version ?? 0) + 1;
            var assignment = new ContentLocale(entityType, locale.Match<string?>(() => null, value => value));
            context.ContentLocales.Add(assignment);
            context.Entry(assignment).StampVersionedKey(key, version);
            context.Entry(assignment).Property<Guid>(ContentLocaleConfiguration.EntityIdProperty).CurrentValue = entityId;
        }

        public IQueryable<TEntity> InContentLocale<TEntity>(
            IQueryable<TEntity> source, string entityType, Option<string> locale) where TEntity : class
        {
            var assignments = context.ContentLocales.LatestOf(context.ContentLocales)
                .Where(item => item.EntityType == entityType);
            var keyProperty = context.ContentKeyProperty(typeof(TEntity));
            var localeValue = locale.Match<string?>(() => null, value => value);
            return source.IgnoreQueryFilters([ContentLocaleExtensions.FilterName])
                .Where(row => assignments.Where(item =>
                        EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty) == EF.Property<Guid>(row, keyProperty))
                    .Select(item => item.Locale).FirstOrDefault() == localeValue
                    || localeValue != null && assignments.Where(item =>
                            EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty) == EF.Property<Guid>(row, keyProperty))
                        .Select(item => item.Locale).FirstOrDefault() == null);
        }
    }
}
