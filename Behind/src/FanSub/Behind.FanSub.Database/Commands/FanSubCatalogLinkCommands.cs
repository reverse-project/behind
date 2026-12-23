using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class FanSubCatalogLinkCommands(IFanSubContext context) : IFanSubCatalogLinkCommands
{
    private const string Savepoint = "fansub_catalog_link_write";
    private DbContext Database => context.Context;
    private IQueryable<CatalogLink> Rows => context.CatalogLinks;

    public async Task<VersionedSaveResult> Create(
        CatalogLinkOwnerScope ownerScope,
        Guid ownerId,
        CatalogLinkDraft draft,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var command = new CommandDraft(ownerScope, ownerId, draft);
        var invalid = await Validate(Guid.Empty, command, cancellationToken);
        if (!invalid.IsNone())
        {
            return new VersionedSaveResult.Rejected(invalid.Match(() => string.Empty, reason => reason));
        }

        var key = Guid.CreateVersion7();
        return await Persist(key, 0, command, transaction, cancellationToken);
    }

    public async Task<VersionedSaveResult> Update(
        Guid id,
        long expectedVersion,
        CatalogLinkOwnerScope ownerScope,
        Guid ownerId,
        CatalogLinkDraft draft,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var latestVersion = await ActiveLatest().OfKey(id)
            .MaxAsync(link => (long?)EF.Property<long>(link, VersionedColumns.Version), cancellationToken) ?? 0;
        if (latestVersion == 0)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (latestVersion != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        var command = new CommandDraft(ownerScope, ownerId, draft);
        var invalid = await Validate(id, command, cancellationToken);
        if (!invalid.IsNone())
        {
            return new VersionedSaveResult.Rejected(invalid.Match(() => string.Empty, reason => reason));
        }
        return await Persist(id, expectedVersion, command, transaction, cancellationToken);
    }

    public Task<CatalogLinkLifecycleResult> Delete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default) =>
        MutateLifecycle(id, expectedVersion, null, DeletionState.Active,
            async () => await Database.MarkSoftDeletedAsync(Rows.OfKey(id), cancellationToken),
            cancellationToken);

    public Task<CatalogLinkLifecycleResult> DeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default) =>
        MutateLifecycle(id, expectedVersion, expectedLifecycleToken, DeletionState.Active,
            async () => await Database.MarkSoftDeletedAsync(Rows.OfKey(id), cancellationToken),
            cancellationToken);

    public Task<CatalogLinkLifecycleResult> Restore(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default) =>
        MutateLifecycle(id, expectedVersion, null, DeletionState.Deleted,
            async () => await Database.MarkRestoredAsync(Rows.OfKey(id), cancellationToken),
            cancellationToken);

    public Task<CatalogLinkLifecycleResult> RestoreObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default) =>
        MutateLifecycle(id, expectedVersion, expectedLifecycleToken, DeletionState.Deleted,
            async () => await Database.MarkRestoredAsync(Rows.OfKey(id), cancellationToken),
            cancellationToken);

    public async Task<CatalogLinkLifecycleResult> HardDelete(
        Guid id, long expectedVersion, CancellationToken cancellationToken = default)
        => await HardDelete(id, expectedVersion, null, cancellationToken);

    public async Task<CatalogLinkLifecycleResult> HardDeleteObserved(
        Guid id, long expectedVersion, long expectedLifecycleToken, CancellationToken cancellationToken = default)
        => await HardDelete(id, expectedVersion, expectedLifecycleToken, cancellationToken);

    private async Task<CatalogLinkLifecycleResult> HardDelete(
        Guid id,
        long expectedVersion,
        long? expectedLifecycleToken,
        CancellationToken cancellationToken)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        using var includeDeleted = context.SoftDelete.IncludeDeleted();
        var state = await CheckLifecycleVersion(
            id, expectedVersion, expectedLifecycleToken, DeletionState.Deleted, cancellationToken);
        if (state != CatalogLinkLifecycleResult.Applied)
        {
            return state;
        }
        await Database.MarkHardDeletedAsync(Rows.OfKey(id), cancellationToken);
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return CatalogLinkLifecycleResult.Applied;
    }

    private async Task<VersionedSaveResult> Persist(
        Guid key,
        long previousVersion,
        CommandDraft draft,
        DatabaseTransactionScope transaction,
        CancellationToken cancellationToken)
    {
        await transaction.CreateSavepointAsync(Savepoint, cancellationToken);
        var entity = new CatalogLink(draft.Link.Kind, draft.Link.Label.Trim(), draft.Link.Url.Trim());
        await Database.Set<CatalogLink>().AddAsync(entity, cancellationToken);
        Database.Entry(entity).StampVersionedKey(key, previousVersion + 1);
        Database.Entry(entity).Property<int>("OwnerScope").CurrentValue = (int)draft.OwnerScope;
        Database.Entry(entity).Property<Guid>("OwnerId").CurrentValue = draft.OwnerId;
        try
        {
            await Database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (UniqueConstraintViolation.Matches(
                   exception, "PK_FanSubCatalogLinks", "FanSubCatalogLinks.Key, FanSubCatalogLinks.Version"))
        {
            await transaction.RollbackToSavepointAsync(Savepoint, cancellationToken);
            Database.Entry(entity).State = EntityState.Detached;
            if (transaction.OwnsTransaction)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            else
            {
                await transaction.ReleaseSavepointAsync(Savepoint, cancellationToken);
            }
            return new VersionedSaveResult.VersionConflict();
        }

        await transaction.ReleaseSavepointAsync(Savepoint, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(key, previousVersion + 1));
    }

    private async Task<Option<string>> Validate(
        Guid key,
        CommandDraft draft,
        CancellationToken cancellationToken)
    {
        if (draft.Link is null || draft.Link.Label is null || draft.Link.Url is null)
        {
            return Some(FanSubRejections.InvalidCatalogLink);
        }
        var label = draft.Link.Label.Trim();
        var url = draft.Link.Url.Trim();
        if (!Enum.IsDefined(draft.OwnerScope)
            || draft.OwnerId == Guid.Empty
            || !Enum.IsDefined(draft.Link.Kind)
            || string.IsNullOrWhiteSpace(label)
            || label.Length > CatalogLink.MaxLabelLength
            || !IsAbsoluteWebUrl(url))
        {
            return Some(FanSubRejections.InvalidCatalogLink);
        }

        if (key != Guid.Empty)
        {
            var currentOwner = await ActiveLatest().OfKey(key)
                .Select(link => new
                {
                    OwnerId = EF.Property<Guid>(link, "OwnerId"),
                    OwnerScope = EF.Property<int>(link, "OwnerScope")
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (currentOwner is not null
                && (currentOwner.OwnerId != draft.OwnerId || currentOwner.OwnerScope != (int)draft.OwnerScope))
            {
                return Some(FanSubRejections.CatalogLinkOwnerChanged);
            }
        }

        return await context.IsVisibleCatalogLinkOwner(draft.OwnerScope, draft.OwnerId, cancellationToken)
            ? None
            : Some(FanSubRejections.UnknownReference);
    }

    private async Task<CatalogLinkLifecycleResult> MutateLifecycle(
        Guid id,
        long expectedVersion,
        long? expectedLifecycleToken,
        DeletionState state,
        Func<Task<int>> mutation,
        CancellationToken cancellationToken)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        using var includeDeleted = context.SoftDelete.IncludeDeleted();
        var check = await CheckLifecycleVersion(id, expectedVersion, expectedLifecycleToken, state, cancellationToken);
        if (check != CatalogLinkLifecycleResult.Applied)
        {
            return check;
        }
        if (await mutation() == 0)
        {
            return CatalogLinkLifecycleResult.NotFound;
        }
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return CatalogLinkLifecycleResult.Applied;
    }

    private async Task<CatalogLinkLifecycleResult> CheckLifecycleVersion(
        Guid id,
        long expectedVersion,
        long? expectedLifecycleToken,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        var latest = await Rows.OfKey(id)
            .OrderByDescending(link => EF.Property<long>(link, VersionedColumns.Version))
            .Select(link => new
            {
                Version = EF.Property<long>(link, VersionedColumns.Version),
                OwnerId = EF.Property<Guid>(link, "OwnerId"),
                OwnerScope = EF.Property<int>(link, "OwnerScope")
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (latest is null
            || !await context.IsVisibleCatalogLinkOwner(
                (CatalogLinkOwnerScope)latest.OwnerScope, latest.OwnerId, cancellationToken))
        {
            return CatalogLinkLifecycleResult.NotFound;
        }
        if (latest.Version != expectedVersion)
        {
            return CatalogLinkLifecycleResult.VersionConflict;
        }
        if (expectedLifecycleToken.HasValue
            && await context.LifecycleTokenAsync(
                nameof(CatalogLink), $"{id}:{latest.Version}", cancellationToken) != expectedLifecycleToken.Value)
        {
            return CatalogLinkLifecycleResult.VersionConflict;
        }
        return await context.InDeletionState(Rows, state)
            .OfKey(id)
            .AnyAsync(link => EF.Property<long>(link, VersionedColumns.Version) == latest.Version, cancellationToken)
            ? CatalogLinkLifecycleResult.Applied
            : CatalogLinkLifecycleResult.NotFound;
    }

    private IQueryable<CatalogLink> ActiveLatest() =>
        context.InDeletionState(Rows, DeletionState.Active).LatestOf(Rows);

    private static bool IsAbsoluteWebUrl(string value)
    {
        return value is not null
               && value.Length <= CatalogLink.MaxUrlLength
               && FanSubDeliveryAddress.IsWebAddress(value);
    }

    private sealed record CommandDraft(
        CatalogLinkOwnerScope OwnerScope,
        Guid OwnerId,
        CatalogLinkDraft Link);
}
