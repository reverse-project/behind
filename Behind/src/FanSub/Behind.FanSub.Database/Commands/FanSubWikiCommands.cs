using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class FanSubWikiCommands(IFanSubContext context)
    : FanSubCommands<WikiPage, WikiPageDraft>(context), IFanSubWikiCommands
{
    public override Task<VersionedSaveResult> Create(
        WikiPageDraft draft, CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    protected override WikiPage Build(WikiPageDraft draft) =>
        new(draft.Title.Trim(), draft.Body, WikiPageStatus.Draft);

    protected override void Stamp(WikiPage entity, WikiPageDraft draft)
    {
        Database.Entry(entity).Property<Guid?>("ReferencedIntellectualPropertyId").CurrentValue =
            draft.IntellectualPropertyId.Match<Guid?>(() => null, id => id);
        Database.Entry(entity).Property<Guid?>("ReferencedWorkId").CurrentValue =
            draft.WorkId.Match<Guid?>(() => null, id => id);
        Database.Entry(entity).Property<string?>("CoreArticleUrl").CurrentValue =
            draft.CoreArticleUrl.Match<string?>(() => null, url => url.Trim());
    }

    protected override async Task<Option<string>> Validate(
        Guid key, WikiPageDraft draft, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(draft.Title) || draft.Title.Trim().Length > WikiPage.MaxTitleLength
            || draft.Body is null || draft.Body.Length > WikiPage.MaxBodyLength
            || draft.CoreArticleUrl.Match(
                () => false,
                url => !IsArticleUrl(url)))
        {
            return Some("Invalid wiki page.");
        }

        using (FanSub.SoftDelete.IncludeDeleted())
        {
            if (await FanSub.InDeletionState(FanSub.WikiPages, DeletionState.Deleted)
                .OfKey(key).AnyAsync(cancellationToken))
            {
                return Some("The wiki page is deleted.");
            }
        }

        if (Database is IContentLocaleStore { ContentLocaleSpecified: true } locales
            && await ActiveLatest(FanSub.WikiPages).OfKey(key).AnyAsync(cancellationToken)
            && await locales.FindContentLocale(nameof(WikiPage), key, cancellationToken)
                != locales.SelectedContentLocale)
        {
            return Some("A wiki page's content locale cannot be changed while editing.");
        }

        var propertyId = draft.IntellectualPropertyId.Match<Guid?>(() => null, id => id);
        var workId = draft.WorkId.Match<Guid?>(() => null, id => id);
        if (propertyId.HasValue && !await ActiveLatest(FanSub.IntellectualProperties)
                .OfKey(propertyId.Value).AnyAsync(cancellationToken))
        {
            return Some(FanSubRejections.UnknownReference);
        }
        if (workId.HasValue && !await ActiveLatest(FanSub.Works).OfKey(workId.Value)
                .Join(ActiveLatest(FanSub.IntellectualProperties),
                    work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                    property => EF.Property<Guid>(property, VersionedColumns.Key),
                    (work, property) => new { Work = work, Property = property })
                .AnyAsync(row => !propertyId.HasValue
                                 || EF.Property<Guid>(row.Property, VersionedColumns.Key) == propertyId.Value,
                    cancellationToken))
        {
            return Some(FanSubRejections.UnknownReference);
        }
        return None;
    }

    private static bool IsArticleUrl(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > WikiPage.MaxArticleUrlLength)
        {
            return false;
        }
        var url = value.Trim();
        if (!url.StartsWith("#/", StringComparison.Ordinal))
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || !string.IsNullOrEmpty(uri.UserInfo))
            {
                return false;
            }
            url = uri.Fragment;
        }
        const string prefix = "#/articles/";
        return url.StartsWith(prefix, StringComparison.Ordinal)
               && Guid.TryParseExact(url[prefix.Length..], "D", out _);
    }

    public async Task<VersionedSaveResult> Publish(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var row = await ActiveLatest(FanSub.WikiPages).OfKey(id)
            .Select(page => new
            {
                Version = EF.Property<long>(page, VersionedColumns.Version),
                page.Title,
                page.Body,
                page.Status,
                PropertyId = EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId"),
                WorkId = EF.Property<Guid?>(page, "ReferencedWorkId"),
                Url = EF.Property<string?>(page, "CoreArticleUrl")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (row.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (row.Status != WikiPageStatus.Draft)
        {
            return new VersionedSaveResult.Rejected("The wiki page is not a draft.");
        }
        var draft = new WikiPageDraft(row.Title, row.Body, row.PropertyId.ToOption(), row.WorkId.ToOption(), row.Url.ToOption());
        var invalid = await Validate(id, draft, cancellationToken);
        if (!invalid.IsNone())
        {
            return new VersionedSaveResult.Rejected(invalid.Match(() => string.Empty, reason => reason));
        }

        const string savepoint = "fansub_wiki_publish";
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        var page = new WikiPage(row.Title, row.Body, WikiPageStatus.Published);
        Database.Set<WikiPage>().Add(page);
        Database.Entry(page).StampVersionedKey(id, expectedVersion + 1);
        Stamp(page, draft);
        try
        {
            await Database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolation.Matches(
                   exception, "PK_FanSubWikiPages", "FanSubWikiPages.Key, FanSubWikiPages.Version"))
        {
            await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
            Database.Entry(page).State = EntityState.Detached;
            return new VersionedSaveResult.VersionConflict();
        }
        await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(id, expectedVersion + 1));
    }

    public Task<VersionedWikiLifecycleResult> Delete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default) =>
        MutateLifecycle(
            id,
            expectedVersion,
            null,
            DeletionState.Active,
            async () => await base.Delete(id, cancellationToken)
                ? VersionedWikiLifecycleResult.Applied
                : VersionedWikiLifecycleResult.NotFound,
            cancellationToken);

    public new Task<VersionedWikiLifecycleResult> DeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default) =>
        MutateLifecycle(
            id,
            expectedVersion,
            expectedLifecycleToken,
            DeletionState.Active,
            async () => await base.Delete(id, cancellationToken)
                ? VersionedWikiLifecycleResult.Applied
                : VersionedWikiLifecycleResult.NotFound,
            cancellationToken);

    public Task<VersionedWikiLifecycleResult> Restore(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default) =>
        MutateLifecycle(
            id,
            expectedVersion,
            null,
            DeletionState.Deleted,
            async () => await base.Restore(id, cancellationToken)
                ? VersionedWikiLifecycleResult.Applied
                : VersionedWikiLifecycleResult.NotFound,
            cancellationToken);

    public new Task<VersionedWikiLifecycleResult> RestoreObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default) =>
        MutateLifecycle(
            id,
            expectedVersion,
            expectedLifecycleToken,
            DeletionState.Deleted,
            async () => await base.Restore(id, cancellationToken)
                ? VersionedWikiLifecycleResult.Applied
                : VersionedWikiLifecycleResult.NotFound,
            cancellationToken);

    public Task<VersionedWikiLifecycleResult> HardDelete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default)
        => HardDelete(id, expectedVersion, null, cancellationToken);

    public new Task<VersionedWikiLifecycleResult> HardDeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default)
        => HardDelete(id, expectedVersion, expectedLifecycleToken, cancellationToken);

    private Task<VersionedWikiLifecycleResult> HardDelete(
        Guid id, long expectedVersion, long? expectedLifecycleToken, CancellationToken cancellationToken)
        =>
        MutateLifecycle(
            id,
            expectedVersion,
            expectedLifecycleToken,
            DeletionState.Deleted,
            async () =>
            {
                var deletion = await base.HardDelete(id, cancellationToken);
                return deletion switch
                {
                    HardDeleteResult.Deleted => VersionedWikiLifecycleResult.Applied,
                    HardDeleteResult.NotFound => VersionedWikiLifecycleResult.NotFound,
                    HardDeleteResult.Rejected => VersionedWikiLifecycleResult.Rejected,
                    _ => VersionedWikiLifecycleResult.Rejected
                };
            },
            cancellationToken);

    private async Task<bool> HasVisibleOwners(
        Guid? propertyId,
        Guid? workId,
        CancellationToken cancellationToken)
    {
        if (propertyId.HasValue && !await ActiveLatest(FanSub.IntellectualProperties)
                .OfKey(propertyId.Value).AnyAsync(cancellationToken))
        {
            return false;
        }

        return !workId.HasValue || await ActiveLatest(FanSub.Works)
            .OfKey(workId.Value)
            .Join(ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, _) => work)
            .AnyAsync(cancellationToken);
    }

    private async Task<VersionedWikiLifecycleResult> MutateLifecycle(
        Guid id,
        long expectedVersion,
        long? expectedLifecycleToken,
        DeletionState state,
        Func<Task<VersionedWikiLifecycleResult>> mutation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var latest = await Rows.OfKey(id)
            .OrderByDescending(page => EF.Property<long>(page, VersionedColumns.Version))
            .Select(page => new
            {
                Version = EF.Property<long>(page, VersionedColumns.Version),
                PropertyId = EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId"),
                WorkId = EF.Property<Guid?>(page, "ReferencedWorkId")
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is null || !await HasVisibleOwners(latest.PropertyId, latest.WorkId, cancellationToken))
        {
            return VersionedWikiLifecycleResult.NotFound;
        }
        if (latest.Version != expectedVersion)
        {
            return VersionedWikiLifecycleResult.VersionConflict;
        }
        if (expectedLifecycleToken.HasValue
            && await FanSub.LifecycleTokenAsync(
                nameof(WikiPage), $"{id}:{latest.Version}", cancellationToken) != expectedLifecycleToken.Value)
        {
            return VersionedWikiLifecycleResult.VersionConflict;
        }
        var isInExpectedDeletionState = await FanSub.InDeletionState(Rows, state)
            .OfKey(id)
            .AnyAsync(
                page => EF.Property<long>(page, VersionedColumns.Version) == latest.Version,
                cancellationToken);
        if (!isInExpectedDeletionState)
        {
            return VersionedWikiLifecycleResult.NotFound;
        }

        var result = await mutation();
        if (result != VersionedWikiLifecycleResult.Applied)
        {
            return result;
        }

        await transaction.CommitAsync(cancellationToken);
        return VersionedWikiLifecycleResult.Applied;
    }
}
