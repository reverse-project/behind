using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Behind.Core.WebApi;

public sealed class NotificationUserScope : IDisposable
{
    private readonly AbstractCoreContext _context;
    private readonly Guid[] _hiddenContent;
    private readonly string[] _hiddenLocales;
    private readonly bool _includeAllLocales;

    private NotificationUserScope(AbstractCoreContext context)
    {
        _context = context;
        _hiddenContent = context.HiddenContentIds;
        _hiddenLocales = context.HiddenLocaleContentKeys;
        _includeAllLocales = context.IncludeAllContentLocales;
    }

    public static async Task<NotificationUserScope> Create(
        AbstractCoreContext context, Guid userId, IUserSettingQueries userSettings,
        IConfiguration configuration, TimeProvider clock, CancellationToken cancellationToken)
    {
        var scope = new NotificationUserScope(context);
        try
        {
            context.HiddenContentIds = [];
            context.HiddenLocaleContentKeys = [];
            context.IncludeAllContentLocales = true;
            if (configuration.GetSection(ContentRestrictionsConfiguration.SectionName)
                    .Get<ContentRestrictionsConfiguration>()?.Enabled == true)
            {
                var birthday = (await context.Users.Where(user => EF.Property<Guid>(user, "Id") == userId)
                    .Select(user => user.Birthday).SingleOrDefaultAsync(cancellationToken)).ToOption();
                var age = ContentAgePolicy.Age(birthday, DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime));
                var hidden = await context.ContentRestrictions.LatestOf(context.ContentRestrictions)
                    .Where(item => item.MinimumAge > 0 && item.MinimumAge > age)
                    .Select(item => EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty))
                    .Distinct().ToArrayAsync(cancellationToken);
                context.HiddenContentIds = await context.InheritContentRestrictions(hidden, cancellationToken);
            }

            var preferences = await userSettings.GetAll(userId, cancellationToken);
            var locale = preferences.GetValueOrDefault(UserSettingKeys.Locale);
            var assignments = await context.ContentLocales.LatestOf(context.ContentLocales)
                .Select(item => new ContentLocaleItem(
                    item.EntityType, EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty), item.Locale))
                .ToListAsync(cancellationToken);
            context.HiddenLocaleContentKeys = await context.HiddenForContentLocale(assignments, locale, cancellationToken);
            context.IncludeAllContentLocales = false;
            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _context.HiddenContentIds = _hiddenContent;
        _context.HiddenLocaleContentKeys = _hiddenLocales;
        _context.IncludeAllContentLocales = _includeAllLocales;
    }
}
