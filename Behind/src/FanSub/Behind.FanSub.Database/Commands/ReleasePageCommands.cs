using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class ReleasePageCommands(
    IFanSubContext context,
    IModuleFiles files,
    IFanSubTeamMemberAccountLinkQueries accountLinks)
    : FanSubCommands<ReleasePage, ReleasePageDraft>(context), IFanSubReleasePageCommands, IVersionedCommands<ReleasePageDraft>
{
    public override Task<VersionedSaveResult> Create(ReleasePageDraft draft, CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    public new Task<bool> Ensure(Guid key, ReleasePageDraft draft, CancellationToken cancellationToken = default) =>
        EnsureWithinSerializableTransaction(key, draft, cancellationToken);

    Task<bool> IVersionedCommands<ReleasePageDraft>.Ensure(
        Guid key, ReleasePageDraft draft, CancellationToken cancellationToken) =>
        Ensure(key, draft, cancellationToken);

    public async Task<ReleasePageUploadResult> Upload(
        Guid releaseId,
        long releaseVersion,
        Guid teamId,
        Guid uploaderAccountId,
        string fileName,
        byte[] image,
        long maximumBytes,
        long maximumPixels,
        CancellationToken cancellationToken = default)
    {
        if (releaseId == Guid.Empty
            || releaseVersion < 1
            || teamId == Guid.Empty
            || uploaderAccountId == Guid.Empty
            || string.IsNullOrWhiteSpace(fileName)
            || fileName.Length > IModuleFiles.MaxFileNameLength
            || fileName is "." or ".."
            || fileName.Contains('/') || fileName.Contains('\\')
            || fileName.Any(char.IsControl)
            || maximumBytes <= 0
            || maximumPixels <= 0
            || image.Length == 0)
        {
            return Failed(FanSubRejections.InvalidReleasePage);
        }

        if (image.Length > maximumBytes)
        {
            return Failed(FanSubRejections.ReleasePageTooLarge);
        }

        var detectedContentType = image.DetectImageContentType().Match(
            () => (string?)null,
            contentType => contentType);
        if (detectedContentType is null || image.ToThumbnail(int.MaxValue, maximumPixels).IsNone())
        {
            return Failed(FanSubRejections.InvalidReleasePageImage);
        }

        Guid? uploadedImageId = null;
        var keepFile = false;
        try
        {
            await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);

            var release = await ActiveLatest(FanSub.Releases)
                .OfKey(releaseId)
                .Select(row => new
                {
                    Version = EF.Property<long>(row, VersionedColumns.Version),
                    row.Status
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (release is null)
            {
                return new ReleasePageUploadResult.Failed(new VersionedSaveResult.NotFound());
            }

            if (release.Version != releaseVersion)
            {
                return new ReleasePageUploadResult.Failed(new VersionedSaveResult.VersionConflict());
            }

            if (release.Status != ReleaseStatus.Draft
                || await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
            {
                return Failed(FanSubRejections.ReleaseFrozen);
            }

            var workId = await FindActiveWorkIdForRelease(releaseId, cancellationToken);
            if (workId is null)
            {
                return new ReleasePageUploadResult.Failed(new VersionedSaveResult.NotFound());
            }
            if (!await ReleaseSupportsPages(releaseId, cancellationToken))
            {
                return Failed(FanSubRejections.ReleasePagesNotSupported);
            }

            var membership = await ActiveLatest(FanSub.ReleaseTeamMemberships)
                .Where(row => EF.Property<Guid>(row, "ReleaseId") == releaseId
                              && EF.Property<long>(row, "ReleaseVersion") == releaseVersion
                              && EF.Property<Guid>(row, "TeamId") == teamId)
                .Select(row => new
                {
                    TeamVersion = EF.Property<long>(row, "TeamVersion")
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (membership is null || !await IsActive(FanSub.FanSubTeams, teamId, cancellationToken))
            {
                return new ReleasePageUploadResult.Failed(new VersionedSaveResult.NotFound());
            }

            if (!await accountLinks.IsWorkUploaderAccountAllowed(
                    workId.Value,
                    teamId,
                    membership.TeamVersion,
                    uploaderAccountId,
                    cancellationToken))
            {
                return new ReleasePageUploadResult.Failed(new VersionedSaveResult.NotFound());
            }

            var existingPages = await ActiveLatest(FanSub.ReleasePages)
                .Where(page => EF.Property<Guid>(page, "ReleaseId") == releaseId
                               && EF.Property<long>(page, "ReleaseVersion") == releaseVersion)
                .Select(page => new { page.FileName, page.Position })
                .ToListAsync(cancellationToken);
            if (existingPages.Any(page => string.Equals(page.FileName, fileName, StringComparison.OrdinalIgnoreCase)))
            {
                return Failed(FanSubRejections.DuplicateReleasePageFileName);
            }

            var position = existingPages.Count == 0 ? 0 : existingPages.Max(page => page.Position) + 1;
            var imageId = await files.Add(
                new IModuleFiles.Upload(
                    FanSubFileTypes.ReleasePages,
                    fileName,
                    detectedContentType,
                    image),
                cancellationToken);
            uploadedImageId = imageId;
            await files.Attach(FanSubFileTypes.ReleasePages, releaseId, [imageId], cancellationToken);
            if ((await files.GetScoped(
                    FanSubFileTypes.ReleasePages,
                    releaseId,
                    imageId,
                    cancellationToken)).IsNone())
            {
                throw new InvalidOperationException("The uploaded release page is not available in its release file scope.");
            }

            var result = await base.Create(
                new ReleasePageDraft(releaseId, releaseVersion, imageId, fileName, position),
                cancellationToken);
            if (result is not VersionedSaveResult.Saved saved)
            {
                return new ReleasePageUploadResult.Failed(result);
            }

            var listing = new ReleasePageListing(
                saved.Id.Key,
                saved.Id.Version,
                releaseId,
                releaseVersion,
                imageId,
                fileName,
                position);
            await transaction.CommitAsync(cancellationToken);
            keepFile = true;

            return new ReleasePageUploadResult.Saved(listing);
        }
        finally
        {
            if (!keepFile && uploadedImageId is { } imageId)
            {
                await files.DeleteScopedFile(
                    FanSubFileTypes.ReleasePages,
                    releaseId,
                    imageId,
                    CancellationToken.None);
            }
        }
    }

    public async Task<ReleasePageImportResult> Import(
        Guid releaseId,
        long releaseVersion,
        Guid teamId,
        Guid uploaderAccountId,
        IReadOnlyList<ReleasePageImportFile> pages,
        long maximumPageBytes,
        long maximumExpandedBytes,
        int maximumPages,
        long maximumPixels,
        CancellationToken cancellationToken = default)
    {
        if (releaseId == Guid.Empty
            || releaseVersion < 1
            || teamId == Guid.Empty
            || uploaderAccountId == Guid.Empty
            || pages is null
            || pages.Count == 0
            || maximumPageBytes <= 0
            || maximumExpandedBytes <= 0
            || maximumPages <= 0
            || maximumPixels <= 0
            || pages.Count > maximumPages)
        {
            return FailedImport(FanSubRejections.InvalidReleasePageImport);
        }

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;
        var contentTypes = new string[pages.Count];
        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            if (page is null
                || !IsValidFileName(page.FileName)
                || !names.Add(page.FileName)
                || page.Content is null
                || page.Content.Length == 0)
            {
                return FailedImport(FanSubRejections.InvalidReleasePageImport);
            }

            if (page.Content.LongLength > maximumPageBytes)
            {
                return FailedImport(FanSubRejections.ReleasePageTooLarge);
            }

            totalBytes += page.Content.LongLength;
            if (totalBytes > maximumExpandedBytes)
            {
                return FailedImport(FanSubRejections.ReleasePageTooLarge);
            }

            var contentType = page.Content.DetectImageContentType().Match(
                () => (string?)null,
                value => value);
            if (contentType is null || page.Content.ToThumbnail(int.MaxValue, maximumPixels).IsNone())
            {
                return FailedImport(FanSubRejections.InvalidReleasePageImage);
            }

            contentTypes[index] = contentType;
        }

        var uploadedImageIds = new List<Guid>(pages.Count);
        var importedPages = new List<ReleasePageListing>(pages.Count);
        var keepFiles = false;
        try
        {
            await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);

            var release = await ActiveLatest(FanSub.Releases)
                .OfKey(releaseId)
                .Select(row => new
                {
                    Version = EF.Property<long>(row, VersionedColumns.Version),
                    row.Status
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (release is null)
            {
                return FailedImport(new VersionedSaveResult.NotFound());
            }

            if (release.Version != releaseVersion)
            {
                return FailedImport(new VersionedSaveResult.VersionConflict());
            }

            if (release.Status != ReleaseStatus.Draft
                || await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
            {
                return FailedImport(new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen));
            }

            var workId = await FindActiveWorkIdForRelease(releaseId, cancellationToken);
            if (workId is null)
            {
                return FailedImport(new VersionedSaveResult.NotFound());
            }
            if (!await ReleaseSupportsPages(releaseId, cancellationToken))
            {
                return FailedImport(FanSubRejections.ReleasePagesNotSupported);
            }

            var existingPages = await ActiveLatest(FanSub.ReleasePages)
                .Where(page => EF.Property<Guid>(page, "ReleaseId") == releaseId
                               && EF.Property<long>(page, "ReleaseVersion") == releaseVersion)
                .AnyAsync(cancellationToken);
            if (existingPages)
            {
                return FailedImport(new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePageImport));
            }

            var membership = await ActiveLatest(FanSub.ReleaseTeamMemberships)
                .Where(row => EF.Property<Guid>(row, "ReleaseId") == releaseId
                              && EF.Property<long>(row, "ReleaseVersion") == releaseVersion
                              && EF.Property<Guid>(row, "TeamId") == teamId)
                .Select(row => new { TeamVersion = EF.Property<long>(row, "TeamVersion") })
                .SingleOrDefaultAsync(cancellationToken);
            if (membership is null || !await IsActive(FanSub.FanSubTeams, teamId, cancellationToken))
            {
                return FailedImport(new VersionedSaveResult.NotFound());
            }

            if (!await accountLinks.IsWorkUploaderAccountAllowed(
                    workId.Value,
                    teamId,
                    membership.TeamVersion,
                    uploaderAccountId,
                    cancellationToken))
            {
                return FailedImport(new VersionedSaveResult.NotFound());
            }

            for (var index = 0; index < pages.Count; index++)
            {
                var page = pages[index];
                var imageId = await files.Add(
                    new IModuleFiles.Upload(
                        FanSubFileTypes.ReleasePages,
                        page.FileName,
                        contentTypes[index],
                        page.Content),
                    cancellationToken);
                uploadedImageIds.Add(imageId);
                await files.Attach(FanSubFileTypes.ReleasePages, releaseId, [imageId], cancellationToken);
                if ((await files.GetScoped(
                        FanSubFileTypes.ReleasePages,
                        releaseId,
                        imageId,
                        cancellationToken)).IsNone())
                {
                    return FailedImport(new VersionedSaveResult.Rejected(FanSubRejections.UnknownReleasePageImage));
                }

                var saved = await base.Create(
                    new ReleasePageDraft(releaseId, releaseVersion, imageId, page.FileName, index),
                    cancellationToken);
                if (saved is not VersionedSaveResult.Saved savedPage)
                {
                    return FailedImport(saved);
                }

                importedPages.Add(new ReleasePageListing(
                    savedPage.Id.Key,
                    savedPage.Id.Version,
                    releaseId,
                    releaseVersion,
                    imageId,
                    page.FileName,
                    index));
            }

            await transaction.CommitAsync(cancellationToken);
            keepFiles = true;
            return new ReleasePageImportResult.Saved(importedPages);
        }
        finally
        {
            if (!keepFiles)
            {
                foreach (var imageId in uploadedImageIds)
                {
                    await files.DeleteScopedFile(
                        FanSubFileTypes.ReleasePages,
                        releaseId,
                        imageId,
                        CancellationToken.None);
                }
            }
        }
    }

    public Task<VersionedSaveResult> Reorder(
        Guid releaseId,
        long releaseVersion,
        IReadOnlyList<ReleasePageOrderItem> requestedPages,
        CancellationToken cancellationToken = default) =>
        ReorderCore(
            releaseId,
            releaseVersion,
            requestedPages?.Select(page => (page.Id, (long?)page.ExpectedVersion)).ToArray(),
            checkPageVersions: true,
            cancellationToken);

    public Task<VersionedSaveResult> ReorderLegacy(
        Guid releaseId,
        long releaseVersion,
        IReadOnlyList<Guid> pageIds,
        CancellationToken cancellationToken = default) =>
        ReorderCore(
            releaseId,
            releaseVersion,
            pageIds?.Select(pageId => (pageId, (long?)null)).ToArray(),
            checkPageVersions: false,
            cancellationToken);

    private async Task<VersionedSaveResult> ReorderCore(
        Guid releaseId,
        long releaseVersion,
        IReadOnlyList<(Guid Id, long? ExpectedVersion)>? requestedPages,
        bool checkPageVersions,
        CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty
            || releaseVersion < 1
            || requestedPages is null
            || requestedPages.Any(page =>
                page.Id == Guid.Empty
                || (checkPageVersions && page.ExpectedVersion is not > 0))
            || requestedPages.Select(page => page.Id).Distinct().Count() != requestedPages.Count)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePageOrder);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var release = await ActiveLatest(FanSub.Releases)
            .OfKey(releaseId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (release is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (release.Version != releaseVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        if (release.Status != ReleaseStatus.Draft
            || await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }

        if (!await ReleaseSupportsPages(releaseId, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleasePagesNotSupported);
        }

        var pages = await ActiveLatest(FanSub.ReleasePages)
            .Where(page => EF.Property<Guid>(page, "ReleaseId") == releaseId
                           && EF.Property<long>(page, "ReleaseVersion") == releaseVersion)
            .Select(page => new
            {
                Id = EF.Property<Guid>(page, VersionedColumns.Key),
                Version = EF.Property<long>(page, VersionedColumns.Version),
                page.ImageId,
                page.FileName,
                page.Position
            })
            .ToListAsync(cancellationToken);

        var requestedById = requestedPages.ToDictionary(page => page.Id);
        var pageById = pages.ToDictionary(page => page.Id);
        if (requestedPages.Count != pages.Count || requestedPages.Any(page => !pageById.ContainsKey(page.Id)))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePageOrder);
        }
        if (checkPageVersions && pages.Any(page => requestedById[page.Id].ExpectedVersion != page.Version))
        {
            return new VersionedSaveResult.VersionConflict();
        }

        foreach (var page in pages)
        {
            if ((await files.GetScoped(
                    FanSubFileTypes.ReleasePages,
                    releaseId,
                    page.ImageId,
                    cancellationToken)).IsNone())
            {
                return new VersionedSaveResult.Rejected(FanSubRejections.UnknownReleasePageImage);
            }
        }

        var changed = false;
        for (var position = 0; position < requestedPages.Count; position++)
        {
            var page = pageById[requestedPages[position].Id];
            if (page.Position == position)
            {
                continue;
            }

            var updated = new ReleasePage(page.ImageId, page.FileName, position);
            Database.Set<ReleasePage>().Add(updated);
            Database.Entry(updated).StampVersionedKey(page.Id, page.Version + 1);
            Database.Entry(updated).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            Database.Entry(updated).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
            if (Database is IContentLocaleStore { ContentLocaleSpecified: true } locales)
            {
                await locales.StageContentLocale(
                    nameof(ReleasePage),
                    page.Id,
                    locales.SelectedContentLocale,
                    cancellationToken);
            }

            changed = true;
        }

        if (changed)
        {
            try
            {
                await Database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                Database.ChangeTracker.Clear();
                return new VersionedSaveResult.VersionConflict();
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(releaseId, releaseVersion));
    }

    public Task<VersionedSaveResult> DeleteDraftPage(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        CancellationToken cancellationToken = default) =>
        DeleteDraftPageCore(releaseId, releaseVersion, pageId, expectedPageVersion, null, cancellationToken);

    public Task<VersionedSaveResult> DeleteDraftPageObserved(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        DeleteDraftPageCore(
            releaseId, releaseVersion, pageId, expectedPageVersion, expectedLifecycleToken, cancellationToken);

    public Task<VersionedSaveResult> DeleteDraftPageLegacy(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        CancellationToken cancellationToken = default) =>
        DeleteDraftPageCore(releaseId, releaseVersion, pageId, expectedPageVersion: null, null, cancellationToken);

    private async Task<VersionedSaveResult> DeleteDraftPageCore(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long? expectedPageVersion,
        long? expectedLifecycleToken,
        CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty
            || releaseVersion < 1
            || pageId == Guid.Empty
            || (expectedPageVersion is not null && expectedPageVersion < 1))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePage);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var release = await ActiveLatest(FanSub.Releases)
            .OfKey(releaseId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (release is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (release.Version != releaseVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (release.Status != ReleaseStatus.Draft
            || await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }

        if (!await ReleaseSupportsPages(releaseId, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleasePagesNotSupported);
        }

        var page = await ActiveLatest(FanSub.ReleasePages)
            .OfKey(pageId)
            .Select(row => new
            {
                Id = EF.Property<Guid>(row, VersionedColumns.Key),
                Version = EF.Property<long>(row, VersionedColumns.Version),
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (page is null || page.ReleaseId != releaseId || page.ReleaseVersion != releaseVersion)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (expectedPageVersion is not null && page.Version != expectedPageVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (expectedLifecycleToken is not null
            && await FanSub.LifecycleTokenAsync(
                nameof(ReleasePage), $"{pageId}:{page.Version}", cancellationToken) != expectedLifecycleToken)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        var deleted = await Database.MarkSoftDeletedAsync(Rows.OfKey(pageId), cancellationToken);
        if (deleted == 0)
        {
            return new VersionedSaveResult.NotFound();
        }
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(pageId, page.Version));
    }

    public Task<VersionedSaveResult> RestoreDraftPage(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        CancellationToken cancellationToken = default) =>
        RestoreDraftPageCore(releaseId, releaseVersion, pageId, null, null, cancellationToken);

    public Task<VersionedSaveResult> RestoreDraftPageObserved(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        RestoreDraftPageCore(
            releaseId, releaseVersion, pageId, expectedPageVersion, expectedLifecycleToken, cancellationToken);

    private async Task<VersionedSaveResult> RestoreDraftPageCore(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long? expectedPageVersion,
        long? expectedLifecycleToken,
        CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty || releaseVersion < 1 || pageId == Guid.Empty)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePage);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var release = await ActiveLatest(FanSub.Releases)
            .OfKey(releaseId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (release is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (release.Version != releaseVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (release.Status != ReleaseStatus.Draft
            || await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }

        if (!await ReleaseSupportsPages(releaseId, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleasePagesNotSupported);
        }

        using var scope = FanSub.SoftDelete.IncludeDeleted();
        var page = await FanSub.InDeletionState(FanSub.ReleasePages, DeletionState.Deleted)
            .LatestOf(FanSub.ReleasePages)
            .OfKey(pageId)
            .Select(row => new
            {
                Id = EF.Property<Guid>(row, VersionedColumns.Key),
                Version = EF.Property<long>(row, VersionedColumns.Version),
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion"),
                row.ImageId,
                row.FileName
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (page is null || page.ReleaseId != releaseId || page.ReleaseVersion != releaseVersion)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (expectedPageVersion is not null && page.Version != expectedPageVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (expectedLifecycleToken is not null
            && await FanSub.LifecycleTokenAsync(
                nameof(ReleasePage), $"{pageId}:{page.Version}", cancellationToken) != expectedLifecycleToken)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        var duplicateFileName = await ActiveLatest(FanSub.ReleasePages)
            .AnyAsync(row => EF.Property<Guid>(row, "ReleaseId") == releaseId
                             && EF.Property<long>(row, "ReleaseVersion") == releaseVersion
                             && row.FileName.ToLower() == page.FileName.ToLower()
                             && EF.Property<Guid>(row, VersionedColumns.Key) != pageId,
                cancellationToken);
        if (duplicateFileName)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.DuplicateReleasePageFileName);
        }

        if ((await files.GetScoped(
                FanSubFileTypes.ReleasePages,
                releaseId,
                page.ImageId,
                cancellationToken)).IsNone())
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.UnknownReleasePageImage);
        }

        var restored = await Database.MarkRestoredAsync(Rows.OfKey(pageId), cancellationToken);
        if (restored == 0)
        {
            return new VersionedSaveResult.NotFound();
        }
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(pageId, page.Version));
    }

    public Task<HardDeleteResult> HardDeletePage(
        Guid releaseId,
        Guid pageId,
        CancellationToken cancellationToken = default) =>
        HardDeletePageCore(releaseId, null, pageId, null, null, cancellationToken);

    public Task<HardDeleteResult> HardDeletePageObserved(
        Guid releaseId,
        long releaseVersion,
        Guid pageId,
        long expectedPageVersion,
        long expectedLifecycleToken,
        CancellationToken cancellationToken = default) =>
        HardDeletePageCore(
            releaseId, releaseVersion, pageId, expectedPageVersion, expectedLifecycleToken, cancellationToken);

    private async Task<HardDeleteResult> HardDeletePageCore(
        Guid releaseId,
        long? expectedReleaseVersion,
        Guid pageId,
        long? expectedPageVersion,
        long? expectedLifecycleToken,
        CancellationToken cancellationToken)
    {
        if (releaseId == Guid.Empty || pageId == Guid.Empty)
        {
            return HardDeleteResult.NotFound;
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        var page = await FanSub.InDeletionState(FanSub.ReleasePages, DeletionState.Deleted)
            .LatestOf(FanSub.ReleasePages)
            .OfKey(pageId)
            .Select(row => new
            {
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion"),
                Version = EF.Property<long>(row, VersionedColumns.Version),
                row.ImageId
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (page is null || page.ReleaseId != releaseId)
        {
            return HardDeleteResult.NotFound;
        }
        if (await FindActiveWorkIdForRelease(releaseId, cancellationToken) is null)
        {
            return HardDeleteResult.NotFound;
        }
        if ((expectedReleaseVersion is not null && page.ReleaseVersion != expectedReleaseVersion)
            || (expectedPageVersion is not null && page.Version != expectedPageVersion))
        {
            return HardDeleteResult.Rejected;
        }
        if (expectedLifecycleToken is not null
            && await FanSub.LifecycleTokenAsync(
                nameof(ReleasePage), $"{pageId}:{page.Version}", cancellationToken) != expectedLifecycleToken)
        {
            return HardDeleteResult.Rejected;
        }

        var hasArchive = await FanSub.ReleaseArchiveRecords
            .IgnoreQueryFilters()
            .AnyAsync(record =>
                EF.Property<Guid>(record, VersionedColumns.Key) == releaseId
                && EF.Property<long>(record, VersionedColumns.Version) == page.ReleaseVersion,
                cancellationToken);
        if (hasArchive)
        {
            return HardDeleteResult.Rejected;
        }
        if (await HasReleaseSubmission(releaseId, page.ReleaseVersion, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }

        try
        {
            var result = await base.HardDelete(pageId, cancellationToken);
            if (result != HardDeleteResult.Deleted)
            {
                return result;
            }

            var imageIsReferenced = await FanSub.ReleasePages
                .IgnoreQueryFilters()
                .AnyAsync(row => row.ImageId == page.ImageId, cancellationToken);
            if (!imageIsReferenced
                && !await files.DeleteScopedFile(
                    FanSubFileTypes.ReleasePages,
                    releaseId,
                    page.ImageId,
                    cancellationToken))
            {
                throw new InvalidOperationException("The deleted release page image is not in its release file scope.");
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

    protected override ReleasePage Build(ReleasePageDraft draft) =>
        new(draft.ImageId, draft.FileName, draft.Position);

    protected override void Stamp(ReleasePage entity, ReleasePageDraft draft)
    {
        Database.Entry(entity).Property<Guid>("ReleaseId").CurrentValue = draft.ReleaseId;
        Database.Entry(entity).Property<long>("ReleaseVersion").CurrentValue = draft.ReleaseVersion;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        ReleasePageDraft draft,
        CancellationToken cancellationToken)
    {
        await RequireSerializableTransaction(cancellationToken);
        if (draft.ReleaseId == Guid.Empty
            || draft.ReleaseVersion < 1
            || draft.ImageId == Guid.Empty
            || string.IsNullOrWhiteSpace(draft.FileName)
            || draft.FileName.Length > IModuleFiles.MaxFileNameLength
            || draft.FileName is "." or ".."
            || draft.FileName.Contains('/') || draft.FileName.Contains('\\')
            || draft.FileName.Any(char.IsControl)
            || draft.Position < 0)
        {
            return Some(FanSubRejections.InvalidReleasePage);
        }

        if (!await IsCurrentDraftReleaseVersion(draft.ReleaseId, draft.ReleaseVersion, cancellationToken)
            || await HasReleaseSubmission(draft.ReleaseId, draft.ReleaseVersion, cancellationToken))
        {
            return Some(FanSubRejections.ReleaseFrozen);
        }

        if (!await ReleaseSupportsPages(draft.ReleaseId, cancellationToken))
        {
            return Some(FanSubRejections.ReleasePagesNotSupported);
        }

        if ((await files.GetScoped(
                FanSubFileTypes.ReleasePages,
                draft.ReleaseId,
                draft.ImageId,
                cancellationToken)).IsNone())
        {
            return Some(FanSubRejections.UnknownReleasePageImage);
        }

        var duplicatePosition = await ActiveLatest(FanSub.ReleasePages)
            .AnyAsync(page => EF.Property<Guid>(page, "ReleaseId") == draft.ReleaseId
                              && EF.Property<long>(page, "ReleaseVersion") == draft.ReleaseVersion
                              && page.Position == draft.Position
                              && EF.Property<Guid>(page, VersionedColumns.Key) != key,
                cancellationToken);
        if (duplicatePosition)
        {
            return Some(FanSubRejections.DuplicateReleasePagePosition);
        }

        return Reject(
            await ActiveLatest(FanSub.ReleasePages)
                .AnyAsync(page => EF.Property<Guid>(page, "ReleaseId") == draft.ReleaseId
                                  && EF.Property<long>(page, "ReleaseVersion") == draft.ReleaseVersion
                                  && page.FileName.ToLower() == draft.FileName.ToLower()
                                  && EF.Property<Guid>(page, VersionedColumns.Key) != key,
                    cancellationToken),
            FanSubRejections.DuplicateReleasePageFileName);
    }

    private static ReleasePageUploadResult Failed(string reason) =>
        new ReleasePageUploadResult.Failed(new VersionedSaveResult.Rejected(reason));

    private static ReleasePageImportResult FailedImport(string reason) =>
        FailedImport(new VersionedSaveResult.Rejected(reason));

    private static ReleasePageImportResult FailedImport(VersionedSaveResult result) =>
        new ReleasePageImportResult.Failed(result);

    private Task<Guid?> FindActiveWorkIdForRelease(Guid releaseId, CancellationToken cancellationToken) =>
        ActiveLatest(FanSub.Releases)
            .OfKey(releaseId)
            .Join(
                ActiveLatest(FanSub.WorkUnits),
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (_, unit) => unit)
            .Join(
                ActiveLatest(FanSub.Works),
                unit => EF.Property<Guid>(unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (_, work) => work)
            .Join(
                ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, _) => EF.Property<Guid?>(work, VersionedColumns.Key))
            .SingleOrDefaultAsync(cancellationToken);

    private static bool IsValidFileName(string fileName) =>
        !string.IsNullOrWhiteSpace(fileName)
        && fileName.Length <= IModuleFiles.MaxFileNameLength
        && fileName is not "." and not ".."
        && !fileName.Contains('/')
        && !fileName.Contains('\\')
        && !fileName.Any(char.IsControl);
}
