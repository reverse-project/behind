using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public static class AccessSettingsKeys
{
    public static readonly Guid SingletonKey = Guid.Parse("80000000-0000-0000-0000-000000000001");
}

internal sealed record AccessSettingsRow(
    bool RestrictionEnabled,
    string RestrictedToRole,
    string RestrictionMessage,
    bool ModeratedSignUp,
    string RestrictionTitle);

internal static class AccessSettingsQueryExtensions
{
    extension(IQueryable<AccessSettings> settings)
    {
        public IQueryable<AccessSettingsRow> ToRows() =>
            settings
                .OrderByDescending(item => EF.Property<long>(item, VersionedColumns.Version))
                .Select(item => new AccessSettingsRow(
                    item.RestrictionEnabled,
                    item.RestrictedToRole,
                    item.RestrictionMessage,
                    item.ModeratedSignUp,
                    item.RestrictionTitle));
    }

    extension(AccessSettingsRow row)
    {
        public AccessSettings ToSettings() =>
            new(
                row.RestrictionEnabled,
                row.RestrictedToRole,
                row.RestrictionMessage,
                row.ModeratedSignUp,
                row.RestrictionTitle);
    }

    extension(AbstractCoreContext context)
    {
        public IQueryable<AccessSettings> LatestAccessSettingsIn(DeletionState state) =>
            context.AccessSettings
                .OfKey(AccessSettingsKeys.SingletonKey)
                .InDeletionState(context, AbstractCoreContext.DeletionRecorded, state)
                .LatestOf(context.AccessSettings);
    }
}
