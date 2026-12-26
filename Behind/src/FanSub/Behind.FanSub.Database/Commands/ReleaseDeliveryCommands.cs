using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class ReleaseDeliveryCommands(
    IFanSubContext context,
    IModuleFiles files,
    IFanSubTeamMemberAccountLinkQueries accountLinks)
    : FanSubCommands<ReleaseDeliveryItem, ReleaseDeliveryItem>(context), IFanSubReleaseDeliveryCommands
{
    public async Task<VersionedSaveResult> AddLink(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId,
        string name, string address, CancellationToken cancellationToken = default)
    {
        if (!ValidName(name) || address is null || address.Length > ReleaseDeliveryItem.MaxAddressLength)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }
        var kind = FanSubDeliveryAddress.IsWebAddress(address) ? ReleaseDeliveryKind.WebLink
            : FanSubDeliveryAddress.IsMagnetAddress(address) ? ReleaseDeliveryKind.MagnetLink
            : (ReleaseDeliveryKind?)null;
        if (kind is null)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var validation = await CheckEditor(releaseId, releaseVersion, teamId, accountId, cancellationToken);
        if (validation is not null)
        {
            return validation;
        }
        var saved = await SaveItem(releaseId, releaseVersion,
            new ReleaseDeliveryItem(kind.Value, name.Trim(), null, address), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return saved;
    }

    public async Task<VersionedSaveResult> AddFile(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId,
        string fileName, byte[] content, long maximumBytes, CancellationToken cancellationToken = default)
    {
        if (!ValidName(fileName) || fileName is "." or ".."
            || fileName.Contains('/') || fileName.Contains('\\')
            || content is null || content.Length == 0 || maximumBytes <= 0)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }
        if (content.LongLength > maximumBytes)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseDeliveryTooLarge);
        }

        Guid? fileId = null;
        var committed = false;
        try
        {
            await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
            var validation = await CheckEditor(releaseId, releaseVersion, teamId, accountId, cancellationToken);
            if (validation is not null)
            {
                return validation;
            }
            fileId = await files.Add(new IModuleFiles.Upload(
                FanSubFileTypes.ReleaseDeliveryFiles, fileName, "application/octet-stream", content),
                cancellationToken);
            if (fileId == Guid.Empty)
            {
                throw new InvalidOperationException("The delivery file storage returned an empty file ID.");
            }
            await files.Attach(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, [fileId.Value], cancellationToken);
            if ((await files.GetScoped(
                    FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId.Value, cancellationToken)).IsNone())
            {
                throw new InvalidOperationException("The delivery file is not available in its release file scope.");
            }
            var saved = await SaveItem(releaseId, releaseVersion,
                new ReleaseDeliveryItem(ReleaseDeliveryKind.File, fileName, fileId, null), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            committed = true;
            return saved;
        }
        finally
        {
            if (!committed && fileId is not null)
            {
                await files.DeleteScopedFile(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId.Value,
                    CancellationToken.None);
            }
        }
    }

    public Task<VersionedSaveResult> Delete(
        Guid releaseId, long releaseVersion, Guid itemId, long expectedVersion,
        CancellationToken cancellationToken = default) =>
        DeleteCore(releaseId, releaseVersion, itemId, expectedVersion, null, cancellationToken);

    public Task<VersionedSaveResult> DeleteObserved(
        Guid releaseId,
        long releaseVersion,
        Guid itemId,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        DeleteCore(releaseId, releaseVersion, itemId, expectedVersion, expectedLifecycleToken, cancellationToken);

    private async Task<VersionedSaveResult> DeleteCore(
        Guid releaseId,
        long releaseVersion,
        Guid itemId,
        long expectedVersion,
        long? expectedLifecycleToken,
        CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty || releaseVersion < 1 || itemId == Guid.Empty || expectedVersion < 1)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var current = await CheckDraft(releaseId, releaseVersion, cancellationToken);
        if (current is not null)
        {
            return current;
        }
        var item = await ActiveLatest(FanSub.ReleaseDeliveryItems).OfKey(itemId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
            }).SingleOrDefaultAsync(cancellationToken);
        if (item is null || item.ReleaseId != releaseId || item.ReleaseVersion != releaseVersion)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (item.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (expectedLifecycleToken is not null
            && await FanSub.LifecycleTokenAsync(
                nameof(ReleaseDeliveryItem), $"{itemId}:{item.Version}", cancellationToken) != expectedLifecycleToken)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (await Database.MarkSoftDeletedAsync(Rows.OfKey(itemId), cancellationToken) == 0)
        {
            return new VersionedSaveResult.NotFound();
        }
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(itemId, item.Version));
    }

    public Task<VersionedSaveResult> RestoreObserved(
        Guid releaseId,
        long releaseVersion,
        Guid itemId,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        RestoreCore(releaseId, releaseVersion, itemId, expectedVersion, expectedLifecycleToken, cancellationToken);

    private async Task<VersionedSaveResult> RestoreCore(
        Guid releaseId,
        long releaseVersion,
        Guid itemId,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty || releaseVersion < 1 || itemId == Guid.Empty || expectedVersion < 1)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var current = await CheckDraft(releaseId, releaseVersion, cancellationToken);
        if (current is not null)
        {
            return current;
        }
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        var item = await FanSub.InDeletionState(FanSub.ReleaseDeliveryItems, DeletionState.Deleted)
            .LatestOf(FanSub.ReleaseDeliveryItems).OfKey(itemId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion"),
                row.FileId
            }).SingleOrDefaultAsync(cancellationToken);
        if (item is null || item.ReleaseId != releaseId || item.ReleaseVersion != releaseVersion)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (item.Version != expectedVersion
            || await FanSub.LifecycleTokenAsync(
                nameof(ReleaseDeliveryItem), $"{itemId}:{item.Version}", cancellationToken) != expectedLifecycleToken)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (item.FileId is { } fileId
            && (await files.GetScoped(
                FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, cancellationToken)).IsNone())
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }
        if (await Database.MarkRestoredAsync(Rows.OfKey(itemId), cancellationToken) == 0)
        {
            return new VersionedSaveResult.NotFound();
        }
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(itemId, item.Version));
    }

    public Task<HardDeleteResult> HardDeleteItem(
        Guid releaseId, Guid itemId, CancellationToken cancellationToken = default) =>
        HardDeleteItemCore(releaseId, itemId, null, null, cancellationToken);

    public Task<HardDeleteResult> HardDeleteItemObserved(
        Guid releaseId,
        Guid itemId,
        long expectedVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        HardDeleteItemCore(releaseId, itemId, expectedVersion, expectedLifecycleToken, cancellationToken);

    private async Task<HardDeleteResult> HardDeleteItemCore(
        Guid releaseId,
        Guid itemId,
        long? expectedVersion,
        long? expectedLifecycleToken,
        CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty || itemId == Guid.Empty)
        {
            return HardDeleteResult.NotFound;
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        var item = await FanSub.InDeletionState(FanSub.ReleaseDeliveryItems, DeletionState.Deleted)
            .LatestOf(FanSub.ReleaseDeliveryItems).OfKey(itemId)
            .Select(row => new
            {
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion"),
                Version = EF.Property<long>(row, VersionedColumns.Version),
                row.FileId
            }).SingleOrDefaultAsync(cancellationToken);
        if (item is null || item.ReleaseId != releaseId)
        {
            return HardDeleteResult.NotFound;
        }
        if (expectedVersion is not null && item.Version != expectedVersion)
        {
            return HardDeleteResult.Rejected;
        }
        if (expectedLifecycleToken is not null
            && await FanSub.LifecycleTokenAsync(
                nameof(ReleaseDeliveryItem), $"{itemId}:{item.Version}", cancellationToken) != expectedLifecycleToken)
        {
            return HardDeleteResult.Rejected;
        }
        if (await FindVisibleWork(releaseId, cancellationToken) is null)
        {
            return HardDeleteResult.NotFound;
        }
        if (await FanSub.FanSubReleaseSubmissions.IgnoreQueryFilters().AnyAsync(
                row => EF.Property<Guid>(row, "ReleaseId") == releaseId
                       && EF.Property<long>(row, "ReleaseVersion") == item.ReleaseVersion, cancellationToken)
            || await FanSub.Releases.IgnoreQueryFilters().AnyAsync(
                row => EF.Property<Guid>(row, VersionedColumns.Key) == releaseId
                       && EF.Property<long>(row, VersionedColumns.Version) == item.ReleaseVersion
                       && row.Status == ReleaseStatus.Published, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }
        try
        {
            var result = await base.HardDelete(itemId, cancellationToken);
            if (result != HardDeleteResult.Deleted)
            {
                return result;
            }
            if (item.FileId is { } fileId
                && !await FanSub.ReleaseDeliveryItems.IgnoreQueryFilters()
                    .AnyAsync(row => row.FileId == fileId, cancellationToken)
                && !await files.DeleteScopedFile(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, cancellationToken))
            {
                throw new InvalidOperationException("The deleted delivery file is not in its release file scope.");
            }
            await transaction.CommitAsync(cancellationToken);
            return HardDeleteResult.Deleted;
        }
        catch
        {
            Database.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<VersionedSaveResult?> CheckEditor(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId, CancellationToken cancellationToken)
    {
        if (teamId == Guid.Empty || accountId == Guid.Empty)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }
        var draft = await CheckDraft(releaseId, releaseVersion, cancellationToken);
        if (draft is not null)
        {
            return draft;
        }
        var workId = await FindVisibleWork(releaseId, cancellationToken);
        var membership = await ActiveLatest(FanSub.ReleaseTeamMemberships)
            .Where(row => EF.Property<Guid>(row, "ReleaseId") == releaseId
                          && EF.Property<long>(row, "ReleaseVersion") == releaseVersion
                          && EF.Property<Guid>(row, "TeamId") == teamId)
            .Select(row => new { Version = EF.Property<long>(row, "TeamVersion") })
            .SingleOrDefaultAsync(cancellationToken);
        if (workId is null || membership is null || !await IsActive(FanSub.FanSubTeams, teamId, cancellationToken)
            || !await accountLinks.IsWorkUploaderAccountAllowed(
                workId.Value, teamId, membership.Version, accountId, cancellationToken))
        {
            return new VersionedSaveResult.NotFound();
        }
        return null;
    }

    private async Task<VersionedSaveResult?> CheckDraft(
        Guid releaseId, long releaseVersion, CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty || releaseVersion < 1)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
        }
        var release = await ActiveLatest(FanSub.Releases).OfKey(releaseId)
            .Select(row => new { Version = EF.Property<long>(row, VersionedColumns.Version), row.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (release is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (release.Version != releaseVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (release.Status != ReleaseStatus.Draft || await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }
        if (await FindVisibleWork(releaseId, cancellationToken) is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        return null;
    }

    private Task<Guid?> FindVisibleWork(Guid releaseId, CancellationToken cancellationToken) =>
        ActiveLatest(FanSub.Releases).OfKey(releaseId)
            .Join(ActiveLatest(FanSub.WorkUnits),
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (_, unit) => unit)
            .Join(ActiveLatest(FanSub.Works),
                unit => EF.Property<Guid>(unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (_, work) => work)
            .Join(ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, _) => EF.Property<Guid?>(work, VersionedColumns.Key))
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<VersionedSaveResult> SaveItem(
        Guid releaseId, long releaseVersion, ReleaseDeliveryItem item, CancellationToken cancellationToken)
    {
        var id = Guid.CreateVersion7();
        Database.Add(item);
        Database.Entry(item).StampVersionedKey(id, 1);
        Database.Entry(item).Property<Guid>("ReleaseId").CurrentValue = releaseId;
        Database.Entry(item).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
        if (Database is IContentLocaleStore { ContentLocaleSpecified: true } locales)
        {
            await locales.StageContentLocale(nameof(ReleaseDeliveryItem), id, locales.SelectedContentLocale, cancellationToken);
        }
        await Database.SaveChangesAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(id, 1));
    }

    private static bool ValidName(string? name) =>
        !string.IsNullOrWhiteSpace(name) && name.Length <= ReleaseDeliveryItem.MaxNameLength
        && !name.Any(char.IsControl);

    protected override Task<Option<string>> Validate(
        Guid key, ReleaseDeliveryItem draft, CancellationToken cancellationToken) =>
        Task.FromResult<Option<string>>(Some(FanSubRejections.InvalidReleaseDelivery));

    protected override Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    protected override Task<bool> CanRestore(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(false);

    public override Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default) =>
        Task.FromResult(HardDeleteResult.Rejected);

    protected override ReleaseDeliveryItem Build(ReleaseDeliveryItem draft) => draft;
}
