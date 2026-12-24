using System.Collections.Immutable;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Aggregates;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public static class FanSubRejections
{
    public const string InvalidGenreName = "Genre name is required and must be 100 characters or fewer.";
    public const string InvalidCatalogAlias = "Catalog alias is required and must be 200 characters or fewer.";
    public const string CatalogAliasOwnerChanged = "A catalog alias cannot be moved to another owner.";
    public const string InvalidCatalogLink = "Catalog link kind, label, or HTTP(S) URL is invalid.";
    public const string CatalogLinkOwnerChanged = "A catalog link cannot be moved to another owner.";
    public const string DuplicateCatalogAlias = "This owner already has an alias with this name.";
    public const string DuplicateGenre = "A genre with this name already exists.";
    public const string UnknownReference = "The work, intellectual property, or genre does not exist.";
    public const string DuplicateAssignment = "This genre is already assigned to the owner.";
    public const string InvalidName = "Name is required and must be 200 characters or fewer.";
    public const string InvalidDescription = "Description must be 8,000 characters or fewer.";
    public const string UnknownIntellectualPropertyHeaderImage =
        "The selected header image is not available in this intellectual property's file scope.";
    public const string UnknownCatalogCoverImage =
        "The selected cover is not available in this catalog item's file scope.";
    public const string InvalidWorkUnit = "Work-unit name is required, and position must be non-negative.";
    public const string InvalidFiller = "Filler can only be set for anime-series episodes.";
    public const string InvalidWorkKind = "The work kind is invalid.";
    public const string InvalidRelationshipKind = "The relationship kind is invalid.";
    public const string DuplicateWorkUnit = "This work already has a work unit at this position.";
    public const string InvalidWorkGroup = "The group or its owning work is invalid.";
    public const string DuplicateWorkGroup = "This work already has a group at this position.";
    public const string DuplicateRelationship = "This relationship already exists.";
    public const string InvalidRelationship = "A work cannot relate to itself.";
    public const string InvalidLocale = "Locale is required and must be 16 characters or fewer.";
    public const string InvalidWorkProgress = "Work status or translation progress is invalid.";
    public const string InvalidReleaseDescription = "Release description must be 8,000 characters or fewer.";
    public const string InvalidReleasePage = "The release page upload is invalid.";
    public const string InvalidReleaseDelivery = "The release delivery item is invalid.";
    public const string ReleaseDeliveryRequired = "The release requires at least one delivery file or link.";
    public const string ReleaseDeliveryTooLarge = "The release delivery file exceeds the configured size limit.";
    public const string ReleasePagesNotSupported = "Image pages are only supported for manga and visual novels.";
    public const string WorkHasReleasePages = "A work or work part with release pages cannot be moved to a work kind without page support.";
    public const string ReleasePageTooLarge = "The release page image exceeds the configured size limit.";
    public const string InvalidReleasePageImport = "The release page archive is invalid.";
    public const string InvalidReleasePageOrder = "The release page order must contain every draft page exactly once.";
    public const string InvalidReleasePageImage = "The release page must be a supported, decodable image.";
    public const string UnknownReleasePageImage = "The release page image is not available in the release file scope.";
    public const string DuplicateReleasePagePosition = "The release already has a page at this position.";
    public const string DuplicateReleasePageFileName = "The release already has a page with this file name.";
    public const string InvalidChecklistItem = "Checklist text is required and must be 500 characters or fewer.";
    public const string ChecklistItemCannotMove = "A checklist item cannot move to another release version.";
    public const string InvalidCredit = "Credit person name and position are required.";
    public const string ReleaseFrozen = "This release is no longer the current draft.";
    public const string UnknownRelease = "The release or visible owner chain does not exist.";
    public const string DuplicateRelease = "This work unit already has a release for this locale.";
    public const string InvalidTeamProfile = "Team name, short code, member list, or website is invalid.";
    public const string DuplicateTeamShortCode = "A team with this short code already exists.";
    public const string UnknownTeamLogo = "The selected team logo does not exist.";
    public const string InvalidTeamMembership = "The team membership is invalid or cannot be moved.";
    public const string DuplicateTeamMembership = "This team is already assigned to this release.";
    public const string DuplicateWorkTeamAssignment = "This team is already assigned to this work.";
    public const string InvalidWorkTeamAssignment = "The work-team assignment is invalid.";
    public const string InvalidRegistrationAccount = "A submitting account is required.";
    public const string InvalidRegistrationRequest = "The team registration request is invalid.";
    public const string UnknownTeamProfileVersion = "The submitted team profile version does not exist.";
    public const string DuplicateRegistrationRequest = "This team profile version already has a registration request.";
    public const string InvalidRegistrationDecision = "The registration decision is invalid.";
    public const string RegistrationAlreadyReviewed = "This registration request has already been reviewed.";
    public const string InvalidTeamMemberAccountLink = "The team member account link is invalid.";
    public const string UnknownTeamMember = "The roster entry does not exist in this team profile version.";
    public const string DuplicateTeamMemberAccountLink = "The roster entry or account is already linked.";
    public const string InvalidTeamMemberAccountLinkDecision = "The team member account link decision is invalid.";
    public const string TeamMemberAccountLinkAlreadyReviewed = "This team member account link has already been reviewed.";
    public const string InvalidReleaseSubmission = "The release submission is invalid.";
    public const string UnknownSubmitterTeam = "The submitting team is not an active release participant.";
    public const string TeamNotEligibleForSubmission = "The team is not eligible to submit translations.";
    public const string DuplicateReleaseSubmission = "This release version already has a submission.";
    public const string InvalidReleaseSubmissionDecision = "The release submission decision is invalid.";
    public const string ReleaseSubmissionAlreadyReviewed = "This release submission has already been reviewed.";
    public const string ReleaseSubmissionStale = "The submitted release version is no longer the current draft.";
    public const string ReleaseVersionSubmitted = "This release version has already been submitted for review.";
    public const string ReleaseSubmissionNotApproved = "An approved submission for this exact release version is required.";
    public const string ReleaseArchiveTooLarge = "The release archive exceeds the configured size limit.";
    public const string InvalidReleaseArchive = "The release archive could not be created from the current pages.";
}

public abstract class FanSubCommands<TEntity, TDraft>(IFanSubContext context)
    : VersionedCommands<TEntity, TDraft>(context)
    where TEntity : class
{
    protected IFanSubContext FanSub { get; } = context;

    protected IQueryable<TRecord> ActiveLatest<TRecord>(IQueryable<TRecord> records)
        where TRecord : class =>
        FanSub.InDeletionState(records, DeletionState.Active).LatestOf(records);

    protected Task<bool> IsActive<TRecord>(
        IQueryable<TRecord> records,
        Guid key,
        CancellationToken cancellationToken)
        where TRecord : class =>
        ActiveLatest(records).OfKey(key).AnyAsync(cancellationToken);

    protected Task<bool> IsCurrentDraftReleaseVersion(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken) =>
        ActiveLatest(FanSub.Releases).AnyAsync(
            release => EF.Property<Guid>(release, VersionedColumns.Key) == releaseId
                       && EF.Property<long>(release, VersionedColumns.Version) == releaseVersion
                       && release.Status == ReleaseStatus.Draft,
            cancellationToken);

    protected Task<bool> HasReleaseSubmission(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken) =>
        ActiveLatest(FanSub.FanSubReleaseSubmissions).AnyAsync(
            submission => EF.Property<Guid>(submission, "ReleaseId") == releaseId
                          && EF.Property<long>(submission, "ReleaseVersion") == releaseVersion,
            cancellationToken);

    protected Task<bool> ReleaseSupportsPages(Guid releaseId, CancellationToken cancellationToken) =>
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
                (work, _) => work)
            .AnyAsync(work => work.Kind == WorkKind.Manga || work.Kind == WorkKind.VisualNovel,
                cancellationToken);

    protected Task<bool> WorkUnitHasPageHistory(Guid unitId, CancellationToken cancellationToken) =>
        FanSub.Releases.IgnoreQueryFilters()
            .Where(release => EF.Property<Guid>(release, "WorkUnitId") == unitId)
            .AnyAsync(release => FanSub.ReleasePages.IgnoreQueryFilters().Any(
                page => EF.Property<Guid>(page, "ReleaseId") == EF.Property<Guid>(release, VersionedColumns.Key)),
                cancellationToken);

    protected async Task<VersionedSaveResult> CreateWithinSerializableTransaction(
        TDraft draft,
        CancellationToken cancellationToken)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var result = await base.Create(draft, cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    protected async Task<bool> EnsureWithinSerializableTransaction(
        Guid key,
        TDraft draft,
        CancellationToken cancellationToken)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var saved = await base.Ensure(key, draft, cancellationToken);
        if (saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return saved;
    }

    protected async Task RequireSerializableTransaction(CancellationToken cancellationToken)
    {
        if (Database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("This operation requires a serializable transaction.");
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
    }

    protected async Task<bool> RestoreWithinSerializableTransaction(
        Guid key,
        CancellationToken cancellationToken)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var restored = await base.Restore(key, cancellationToken);
        if (restored)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return restored;
    }

    protected async Task<HardDeleteResult> HardDeleteWithinSerializableTransaction(
        Guid key,
        CancellationToken cancellationToken,
        IModuleFiles? files = null,
        params string[] fileTypes)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        const string savepoint = "fansub_owner_hard_delete";
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        HardDeleteResult result;
        try
        {
            result = await base.HardDelete(key, cancellationToken);
            if (result == HardDeleteResult.Deleted && files is not null)
            {
                foreach (var fileType in fileTypes)
                {
                    await files.DeleteScoped(fileType, key, cancellationToken);
                }
            }
        }
        catch
        {
            await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
            await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
            throw;
        }
        if (result != HardDeleteResult.Deleted)
        {
            await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
        }
        await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
        if (result == HardDeleteResult.Deleted)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    protected Task<bool> HasCatalogLinkHistory(
        CatalogLinkOwnerScope ownerScope,
        Guid key,
        CancellationToken cancellationToken) =>
        FanSub.CatalogLinks.IgnoreQueryFilters().AnyAsync(
            link => EF.Property<int>(link, "OwnerScope") == (int)ownerScope
                    && EF.Property<Guid>(link, "OwnerId") == key,
            cancellationToken);

    protected static Option<string> Reject(bool rejected, string reason) =>
        rejected ? Some(reason) : None;
}

public sealed class GenreCommands(IFanSubContext context)
    : FanSubCommands<Genre, GenreDraft>(context)
{
    protected override Genre Build(GenreDraft draft) => new(draft.Name.Trim());

    protected override async Task<Option<string>> Validate(
        Guid key,
        GenreDraft draft,
        CancellationToken cancellationToken)
    {
        var name = draft.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > Genre.MaxNameLength)
        {
            return Some(FanSubRejections.InvalidGenreName);
        }

        var duplicate = await ActiveLatest(FanSub.Genres)
            .AnyAsync(
                genre => genre.Name.ToLower() == name.ToLower()
                         && EF.Property<Guid>(genre, VersionedColumns.Key) != key,
                cancellationToken);

        return Reject(duplicate, FanSubRejections.DuplicateGenre);
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted();

        return await FanSub.IntellectualPropertyGenres
                   .AnyAsync(row => EF.Property<Guid>(row, "GenreId") == key, cancellationToken)
               || await FanSub.WorkGenres
                   .AnyAsync(row => EF.Property<Guid>(row, "GenreId") == key, cancellationToken);
    }
}

public sealed class CatalogAliasCommands(IFanSubContext context)
    : FanSubCommands<CatalogAlias, CatalogAliasDraft>(context)
{
    protected override CatalogAlias Build(CatalogAliasDraft draft) => new(draft.Name.Trim());

    protected override void Stamp(CatalogAlias entity, CatalogAliasDraft draft)
    {
        Database.Entry(entity).Property<Guid>("OwnerId").CurrentValue = draft.OwnerId;
        Database.Entry(entity).Property<string>("OwnerScope").CurrentValue = draft.OwnerScope.ToString();
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        CatalogAliasDraft draft,
        CancellationToken cancellationToken)
    {
        var name = draft.Name.Trim();
        if (string.IsNullOrWhiteSpace(name)
            || name.Length > CatalogAlias.MaxNameLength
            || !Enum.IsDefined(draft.OwnerScope))
        {
            return Some(FanSubRejections.InvalidCatalogAlias);
        }

        var currentOwner = await ActiveLatest(FanSub.CatalogAliases)
            .OfKey(key)
            .Select(alias => new
            {
                OwnerId = EF.Property<Guid>(alias, "OwnerId"),
                OwnerScope = EF.Property<string>(alias, "OwnerScope")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (currentOwner is not null
            && (currentOwner.OwnerId != draft.OwnerId
                || currentOwner.OwnerScope != draft.OwnerScope.ToString()))
        {
            return Some(FanSubRejections.CatalogAliasOwnerChanged);
        }

        if (!await IsVisibleOwner(draft.OwnerScope, draft.OwnerId, cancellationToken))
        {
            return Some(FanSubRejections.UnknownReference);
        }

        var duplicate = await ActiveLatest(FanSub.CatalogAliases)
            .AnyAsync(
                alias => EF.Property<Guid>(alias, "OwnerId") == draft.OwnerId
                         && EF.Property<string>(alias, "OwnerScope") == draft.OwnerScope.ToString()
                         && alias.Name.ToLower() == name.ToLower()
                         && EF.Property<Guid>(alias, VersionedColumns.Key) != key,
                cancellationToken);

        return Reject(duplicate, FanSubRejections.DuplicateCatalogAlias);
    }

    private async Task<bool> IsVisibleOwner(
        CatalogAliasOwnerScope ownerScope,
        Guid ownerId,
        CancellationToken cancellationToken) =>
        ownerScope switch
        {
            CatalogAliasOwnerScope.IntellectualProperty =>
                await ActiveLatest(FanSub.IntellectualProperties)
                    .OfKey(ownerId)
                    .AnyAsync(cancellationToken),
            CatalogAliasOwnerScope.Work =>
                await ActiveLatest(FanSub.Works)
                    .OfKey(ownerId)
                    .Join(
                        ActiveLatest(FanSub.IntellectualProperties),
                        work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                        property => EF.Property<Guid>(property, VersionedColumns.Key),
                        (work, _) => work)
                    .AnyAsync(cancellationToken),
            _ => false
        };
}

public sealed class IntellectualPropertyGenreCommands(IFanSubContext context)
    : FanSubCommands<IntellectualPropertyGenre, IntellectualPropertyGenreDraft>(context)
{
    public override Task<VersionedSaveResult> Create(
        IntellectualPropertyGenreDraft draft, CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    protected override IntellectualPropertyGenre Build(IntellectualPropertyGenreDraft draft) => new();

    protected override void Stamp(IntellectualPropertyGenre entity, IntellectualPropertyGenreDraft draft)
    {
        Database.Entry(entity).Property<Guid>("IntellectualPropertyId").CurrentValue = draft.IntellectualPropertyId;
        Database.Entry(entity).Property<Guid>("GenreId").CurrentValue = draft.GenreId;
    }

    protected override async Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        await HasVisibleAssignment(key, DeletionState.Active, cancellationToken);

    protected override async Task<bool> CanRestore(Guid key, CancellationToken cancellationToken)
    {
        if (!await HasVisibleAssignment(key, DeletionState.Deleted, cancellationToken))
        {
            return false;
        }

        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var assignment = await FanSub.InDeletionState(FanSub.IntellectualPropertyGenres, DeletionState.Deleted)
            .LatestOf(FanSub.IntellectualPropertyGenres)
            .OfKey(key)
            .Select(row => new
            {
                IntellectualPropertyId = EF.Property<Guid>(row, "IntellectualPropertyId"),
                GenreId = EF.Property<Guid>(row, "GenreId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (assignment is null)
        {
            return false;
        }

        return !await ActiveLatest(FanSub.IntellectualPropertyGenres)
            .AnyAsync(row =>
                EF.Property<Guid>(row, VersionedColumns.Key) != key
                && EF.Property<Guid>(row, "IntellectualPropertyId") == assignment.IntellectualPropertyId
                && EF.Property<Guid>(row, "GenreId") == assignment.GenreId,
                cancellationToken);
    }

    public override async Task<HardDeleteResult> HardDelete(
        Guid key,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        if (!await HasVisibleAssignment(key, DeletionState.Deleted, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }
        var result = await base.HardDelete(key, cancellationToken);
        if (result == HardDeleteResult.Deleted)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    private async Task<bool> HasVisibleAssignment(
        Guid key,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var assignment = await FanSub.InDeletionState(FanSub.IntellectualPropertyGenres, state)
            .LatestOf(FanSub.IntellectualPropertyGenres)
            .OfKey(key)
            .Select(row => new
            {
                IntellectualPropertyId = EF.Property<Guid>(row, "IntellectualPropertyId"),
                GenreId = EF.Property<Guid>(row, "GenreId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        return assignment is not null
            && await IsActive(FanSub.IntellectualProperties, assignment.IntellectualPropertyId, cancellationToken)
            && await IsActive(FanSub.Genres, assignment.GenreId, cancellationToken);
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        IntellectualPropertyGenreDraft draft,
        CancellationToken cancellationToken)
    {
        if (!await IsActive(FanSub.IntellectualProperties, draft.IntellectualPropertyId, cancellationToken)
            || !await IsActive(FanSub.Genres, draft.GenreId, cancellationToken))
        {
            return Some(FanSubRejections.UnknownReference);
        }

        var duplicate = await ActiveLatest(FanSub.IntellectualPropertyGenres)
            .AnyAsync(
                row => EF.Property<Guid>(row, "IntellectualPropertyId") == draft.IntellectualPropertyId
                       && EF.Property<Guid>(row, "GenreId") == draft.GenreId
                       && EF.Property<Guid>(row, VersionedColumns.Key) != key,
                cancellationToken);

        return Reject(duplicate, FanSubRejections.DuplicateAssignment);
    }
}

public sealed class WorkGenreCommands(IFanSubContext context)
    : FanSubCommands<WorkGenre, WorkGenreDraft>(context)
{
    public override Task<VersionedSaveResult> Create(
        WorkGenreDraft draft, CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    protected override WorkGenre Build(WorkGenreDraft draft) => new();

    protected override void Stamp(WorkGenre entity, WorkGenreDraft draft)
    {
        Database.Entry(entity).Property<Guid>("WorkId").CurrentValue = draft.WorkId;
        Database.Entry(entity).Property<Guid>("GenreId").CurrentValue = draft.GenreId;
    }

    protected override async Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        await HasVisibleAssignment(key, DeletionState.Active, cancellationToken);

    protected override async Task<bool> CanRestore(Guid key, CancellationToken cancellationToken)
    {
        if (!await HasVisibleAssignment(key, DeletionState.Deleted, cancellationToken))
        {
            return false;
        }

        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var assignment = await FanSub.InDeletionState(FanSub.WorkGenres, DeletionState.Deleted)
            .LatestOf(FanSub.WorkGenres)
            .OfKey(key)
            .Select(row => new
            {
                WorkId = EF.Property<Guid>(row, "WorkId"),
                GenreId = EF.Property<Guid>(row, "GenreId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (assignment is null)
        {
            return false;
        }

        return !await ActiveLatest(FanSub.WorkGenres)
            .AnyAsync(row =>
                EF.Property<Guid>(row, VersionedColumns.Key) != key
                && EF.Property<Guid>(row, "WorkId") == assignment.WorkId
                && EF.Property<Guid>(row, "GenreId") == assignment.GenreId,
                cancellationToken);
    }

    public override async Task<HardDeleteResult> HardDelete(
        Guid key,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        if (!await HasVisibleAssignment(key, DeletionState.Deleted, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }
        var result = await base.HardDelete(key, cancellationToken);
        if (result == HardDeleteResult.Deleted)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    private async Task<bool> HasVisibleAssignment(
        Guid key,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var assignment = await FanSub.InDeletionState(FanSub.WorkGenres, state)
            .LatestOf(FanSub.WorkGenres)
            .OfKey(key)
            .Select(row => new
            {
                WorkId = EF.Property<Guid>(row, "WorkId"),
                GenreId = EF.Property<Guid>(row, "GenreId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (assignment is null)
        {
            return false;
        }

        var propertyId = await ActiveLatest(FanSub.Works)
            .OfKey(assignment.WorkId)
            .Select(work => (Guid?)EF.Property<Guid>(work, "IntellectualPropertyId"))
            .SingleOrDefaultAsync(cancellationToken);
        return propertyId is { } ownerId
            && await IsActive(FanSub.IntellectualProperties, ownerId, cancellationToken)
            && await IsActive(FanSub.Genres, assignment.GenreId, cancellationToken);
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        WorkGenreDraft draft,
        CancellationToken cancellationToken)
    {
        var workPropertyId = await ActiveLatest(FanSub.Works)
            .OfKey(draft.WorkId)
            .Select(work => Some(EF.Property<Guid>(work, "IntellectualPropertyId")))
            .SingleOrDefaultAsync(cancellationToken);

        var workPropertyIsActive = await workPropertyId.Match(
            () => Task.FromResult(false),
            propertyId => IsActive(FanSub.IntellectualProperties, propertyId, cancellationToken));
        if (!workPropertyIsActive
            || !await IsActive(FanSub.Genres, draft.GenreId, cancellationToken))
        {
            return Some(FanSubRejections.UnknownReference);
        }

        var duplicate = await ActiveLatest(FanSub.WorkGenres)
            .AnyAsync(
                row => EF.Property<Guid>(row, "WorkId") == draft.WorkId
                       && EF.Property<Guid>(row, "GenreId") == draft.GenreId
                       && EF.Property<Guid>(row, VersionedColumns.Key) != key,
                cancellationToken);

        return Reject(duplicate, FanSubRejections.DuplicateAssignment);
    }
}

public sealed class IntellectualPropertyCommands(IFanSubContext context, IModuleFiles files)
    : FanSubCommands<IntellectualProperty, IntellectualPropertyDraft>(context)
{
    public override Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default) =>
        HardDeleteWithinSerializableTransaction(
            key,
            cancellationToken,
            files,
            FanSubFileTypes.IntellectualPropertyHeaderImages,
            FanSubFileTypes.IntellectualPropertyCovers);

    protected override IntellectualProperty Build(IntellectualPropertyDraft draft) =>
        new(draft.Name.Trim(), draft.Description);

    protected override void Stamp(IntellectualProperty entity, IntellectualPropertyDraft draft)
    {
        Database.Entry(entity)
            .Property<Guid?>(IntellectualPropertyConfiguration.HeaderImageIdProperty)
            .CurrentValue = draft.HeaderImageId.ToNullable();
        Database.Entry(entity)
            .Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty)
            .CurrentValue = draft.CoverImageId.ToNullable();
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        IntellectualPropertyDraft draft,
        CancellationToken cancellationToken)
    {
        var name = draft.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > IntellectualProperty.MaxNameLength)
        {
            return Some(FanSubRejections.InvalidName);
        }

        var imageIsUnavailable = await draft.HeaderImageId.Match<Task<bool>>(
            () => Task.FromResult(false),
            async imageId => (await files.GetScoped(
                FanSubFileTypes.IntellectualPropertyHeaderImages,
                key,
                imageId,
                cancellationToken)).IsNone());
        if (imageIsUnavailable)
        {
            return Some(FanSubRejections.UnknownIntellectualPropertyHeaderImage);
        }

        var coverIsUnavailable = await draft.CoverImageId.Match<Task<bool>>(
            () => Task.FromResult(false),
            async imageId => (await files.GetScoped(
                FanSubFileTypes.IntellectualPropertyCovers,
                key,
                imageId,
                cancellationToken)).IsNone());
        if (coverIsUnavailable)
        {
            return Some(FanSubRejections.UnknownCatalogCoverImage);
        }

        return Reject(
            draft.Description is null || draft.Description.Length > IntellectualProperty.MaxDescriptionLength,
            FanSubRejections.InvalidDescription);
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        return await HasCatalogLinkHistory(CatalogLinkOwnerScope.IntellectualProperty, key, cancellationToken)
               || await FanSub.WikiPages.IgnoreQueryFilters().AnyAsync(
                   page => EF.Property<Guid?>(page, "ReferencedIntellectualPropertyId") == key, cancellationToken)
               || await FanSub.Works.AnyAsync(
            work => EF.Property<Guid>(work, "IntellectualPropertyId") == key,
            cancellationToken);
    }
}

public sealed class WorkCommands(IFanSubContext context, IModuleFiles files)
    : FanSubCommands<Work, WorkDraft>(context)
{
    public override Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default) =>
        HardDeleteWithinSerializableTransaction(key, cancellationToken, files, FanSubFileTypes.WorkCovers);

    protected override Work Build(WorkDraft draft) =>
        new(draft.Name.Trim(), draft.Description, draft.Kind)
        {
            Status = draft.Status,
            TranslationProgress = draft.TranslationProgress.IsDefault ? [] : draft.TranslationProgress
        };

    protected override void Stamp(Work entity, WorkDraft draft)
    {
        Database.Entry(entity).Property<Guid>("IntellectualPropertyId").CurrentValue =
            draft.IntellectualPropertyId;
        Database.Entry(entity)
            .Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty)
            .CurrentValue = draft.CoverImageId.ToNullable();
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        WorkDraft draft,
        CancellationToken cancellationToken)
    {
        if (Database.Database.CurrentTransaction is not null)
        {
            await RequireSerializableTransaction(cancellationToken);
        }
        var name = draft.Name.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length > Work.MaxNameLength)
        {
            return Some(FanSubRejections.InvalidName);
        }
        if (draft.Description is null || draft.Description.Length > Work.MaxDescriptionLength)
        {
            return Some(FanSubRejections.InvalidDescription);
        }
        if (!Enum.IsDefined(draft.Kind))
        {
            return Some(FanSubRejections.InvalidWorkKind);
        }
        var progress = draft.TranslationProgress.IsDefault ? [] : draft.TranslationProgress;
        if (!Enum.IsDefined(draft.Status)
            || progress.Any(item => item is null || string.IsNullOrWhiteSpace(item.Locale)
                || item.Locale != item.Locale.Trim() || item.Locale.Length > Release.MaxLocaleLength
                || !ValidCounts(item.CompletedUnits.ToNullable(), item.TotalUnits.ToNullable())
                || !ValidCounts(item.CompletedGroups.ToNullable(), item.TotalGroups.ToNullable())
                || (item.CompletedUnits.IsNone() && item.TotalUnits.IsNone()
                    && item.CompletedGroups.IsNone() && item.TotalGroups.IsNone()))
            || progress.Select(item => item.Locale).Distinct(StringComparer.OrdinalIgnoreCase).Count() != progress.Length)
        {
            return Some(FanSubRejections.InvalidWorkProgress);
        }
        var currentKind = await ActiveLatest(FanSub.Works).OfKey(key)
            .Select(work => (WorkKind?)work.Kind).SingleOrDefaultAsync(cancellationToken);
        if (currentKind is not null && currentKind != draft.Kind
            && await FanSub.WorkGroups.IgnoreQueryFilters().AnyAsync(
                group => EF.Property<Guid>(group, "WorkId") == key, cancellationToken))
        {
            return Some(FanSubRejections.InvalidWorkGroup);
        }
        var allUnits = FanSub.WorkUnits.IgnoreQueryFilters();
        if (currentKind is not null && currentKind != draft.Kind && draft.Kind != WorkKind.AnimeSeries
            && await allUnits.LatestOf(allUnits).AnyAsync(unit =>
                EF.Property<Guid>(unit, "WorkId") == key && unit.IsFiller, cancellationToken))
        {
            return Some(FanSubRejections.InvalidFiller);
        }
        if (currentKind is not null && currentKind != draft.Kind
            && draft.Kind != WorkKind.Manga && draft.Kind != WorkKind.VisualNovel
            && await allUnits.LatestOf(allUnits)
                .Where(unit => EF.Property<Guid>(unit, "WorkId") == key)
                .AnyAsync(unit => FanSub.Releases.IgnoreQueryFilters()
                    .Any(release => EF.Property<Guid>(release, "WorkUnitId") == EF.Property<Guid>(unit, VersionedColumns.Key)
                        && FanSub.ReleasePages.IgnoreQueryFilters().Any(page =>
                            EF.Property<Guid>(page, "ReleaseId") == EF.Property<Guid>(release, VersionedColumns.Key))),
                    cancellationToken))
        {
            return Some(FanSubRejections.WorkHasReleasePages);
        }
        if (!await IsActive(FanSub.IntellectualProperties, draft.IntellectualPropertyId, cancellationToken))
        {
            return Some(FanSubRejections.UnknownReference);
        }
        var coverIsUnavailable = await draft.CoverImageId.Match<Task<bool>>(
            () => Task.FromResult(false),
            async imageId => (await files.GetScoped(
                FanSubFileTypes.WorkCovers,
                key,
                imageId,
                cancellationToken)).IsNone());
        if (coverIsUnavailable)
        {
            return Some(FanSubRejections.UnknownCatalogCoverImage);
        }
        return None;
    }

    private static bool ValidCounts(int? completed, int? total) =>
        completed is not < 0 && total is not < 0
        && (completed is null || total is null || completed <= total);

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        return await HasCatalogLinkHistory(CatalogLinkOwnerScope.Work, key, cancellationToken)
               || await FanSub.WikiPages.IgnoreQueryFilters().AnyAsync(
                   page => EF.Property<Guid?>(page, "ReferencedWorkId") == key, cancellationToken)
               || await FanSub.WorkUnits.AnyAsync(
                   unit => EF.Property<Guid>(unit, "WorkId") == key,
                   cancellationToken)
               || await FanSub.WorkGroups.IgnoreQueryFilters().AnyAsync(
                   group => EF.Property<Guid>(group, "WorkId") == key,
                   cancellationToken)
               || await FanSub.WorkRelationships.AnyAsync(
                   relationship => EF.Property<Guid>(relationship, "SourceWorkId") == key
                                   || EF.Property<Guid>(relationship, "TargetWorkId") == key,
                   cancellationToken)
               || await FanSub.WorkGenres.AnyAsync(
                   assignment => EF.Property<Guid>(assignment, "WorkId") == key,
                   cancellationToken)
               || await FanSub.WorkTeamAssignments.AnyAsync(
                   assignment => EF.Property<Guid>(assignment, "WorkId") == key,
                   cancellationToken);
    }
}

public sealed class WorkGroupCommands(IFanSubContext context, IModuleFiles files)
    : FanSubCommands<WorkGroup, WorkGroupDraft>(context), IVersionedCommands<WorkGroupDraft>
{
    public override Task<VersionedSaveResult> Create(WorkGroupDraft draft, CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    public override async Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var deletedGroups = FanSub.InDeletionState(FanSub.WorkGroups, DeletionState.Deleted)
            .LatestOf(FanSub.WorkGroups);
        if (!await deletedGroups.OfKey(key).AnyAsync(cancellationToken))
        {
            return HardDeleteResult.NotFound;
        }
        if (!await HasVisibleOwner(key, DeletionState.Deleted, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }

        var result = await HardDeleteWithinSerializableTransaction(
            key, cancellationToken, files, FanSubFileTypes.WorkGroupCovers);
        if (result == HardDeleteResult.Deleted)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    public new Task<bool> Ensure(Guid key, WorkGroupDraft draft, CancellationToken cancellationToken = default) =>
        EnsureWithinSerializableTransaction(key, draft, cancellationToken);

    Task<bool> IVersionedCommands<WorkGroupDraft>.Ensure(
        Guid key, WorkGroupDraft draft, CancellationToken cancellationToken) =>
        Ensure(key, draft, cancellationToken);

    protected override async Task<bool> CanDelete(Guid key, CancellationToken cancellationToken)
    {
        await RequireSerializableTransaction(cancellationToken);
        return await HasVisibleOwner(key, DeletionState.Active, cancellationToken);
    }

    protected override async Task<bool> CanRestore(Guid key, CancellationToken cancellationToken)
    {
        await RequireSerializableTransaction(cancellationToken);
        return await HasVisibleOwner(key, DeletionState.Deleted, cancellationToken);
    }

    protected override WorkGroup Build(WorkGroupDraft draft) => new(draft.Name.Trim(), draft.Position);

    protected override void Stamp(WorkGroup entity, WorkGroupDraft draft)
    {
        Database.Entry(entity).Property<Guid>("WorkId").CurrentValue = draft.WorkId;
        Database.Entry(entity).Property<int?>("TotalUnits").CurrentValue = draft.TotalUnits;
        Database.Entry(entity).Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty).CurrentValue =
            draft.CoverImageId.ToNullable();
    }

    protected override async Task<Option<string>> Validate(Guid key, WorkGroupDraft draft, CancellationToken cancellationToken)
    {
        await RequireSerializableTransaction(cancellationToken);
        if (string.IsNullOrWhiteSpace(draft.Name)
            || draft.Name.Trim().Length > WorkGroup.MaxNameLength
            || draft.Position < 0
            || draft.TotalUnits < 0)
        {
            return Some(FanSubRejections.InvalidWorkGroup);
        }
        var ownerExists = await ActiveLatest(FanSub.Works)
            .Where(work => EF.Property<Guid>(work, VersionedColumns.Key) == draft.WorkId
                           && (work.Kind == WorkKind.Manga || work.Kind == WorkKind.AnimeSeries || work.Kind == WorkKind.LightNovel || work.Kind == WorkKind.VisualNovel))
            .Join(ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, property) => work)
            .AnyAsync(cancellationToken);
        var moved = await ActiveLatest(FanSub.WorkGroups).OfKey(key)
            .AnyAsync(group => EF.Property<Guid>(group, "WorkId") != draft.WorkId, cancellationToken);
        if (!ownerExists || moved)
        {
            return Some(FanSubRejections.InvalidWorkGroup);
        }
        var coverIsUnavailable = await draft.CoverImageId.Match<Task<bool>>(
            () => Task.FromResult(false),
            async imageId => (await files.GetScoped(
                FanSubFileTypes.WorkGroupCovers, key, imageId, cancellationToken)).IsNone());
        if (coverIsUnavailable)
        {
            return Some(FanSubRejections.UnknownCatalogCoverImage);
        }
        var duplicate = await ActiveLatest(FanSub.WorkGroups).AnyAsync(
            group => EF.Property<Guid>(group, "WorkId") == draft.WorkId
                     && group.Position == draft.Position
                     && EF.Property<Guid>(group, VersionedColumns.Key) != key, cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateWorkGroup);
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        await HasCatalogLinkHistory(CatalogLinkOwnerScope.WorkGroup, key, cancellationToken)
        || await FanSub.WorkUnits.IgnoreQueryFilters()
            .AnyAsync(unit => EF.Property<Guid?>(unit, "WorkGroupId") == key, cancellationToken);

    private async Task<bool> HasVisibleOwner(
        Guid key,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var workId = await FanSub.InDeletionState(FanSub.WorkGroups, state)
            .LatestOf(FanSub.WorkGroups)
            .OfKey(key)
            .Select(group => (Guid?)EF.Property<Guid>(group, "WorkId"))
            .SingleOrDefaultAsync(cancellationToken);
        if (workId is null)
        {
            return false;
        }

        var intellectualPropertyId = await ActiveLatest(FanSub.Works)
            .OfKey(workId.Value)
            .Select(work => (Guid?)EF.Property<Guid>(work, "IntellectualPropertyId"))
            .SingleOrDefaultAsync(cancellationToken);
        return intellectualPropertyId is { } ownerId
               && await ActiveLatest(FanSub.IntellectualProperties)
                   .OfKey(ownerId)
                   .AnyAsync(cancellationToken);
    }
}

public sealed class WorkUnitCommands(IFanSubContext context, IModuleFiles files)
    : FanSubCommands<WorkUnit, WorkUnitDraft>(context), IFanSubWorkUnitGroupingCommands, IVersionedCommands<WorkUnitDraft>
{
    public override Task<VersionedSaveResult> Create(WorkUnitDraft draft, CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    public override async Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var deletedUnits = FanSub.InDeletionState(FanSub.WorkUnits, DeletionState.Deleted)
            .LatestOf(FanSub.WorkUnits);
        if (!await deletedUnits.OfKey(key).AnyAsync(cancellationToken))
        {
            return HardDeleteResult.NotFound;
        }
        if (!await HasVisibleOwner(key, DeletionState.Deleted, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }

        var result = await HardDeleteWithinSerializableTransaction(
            key, cancellationToken, files, FanSubFileTypes.WorkUnitCovers);
        if (result == HardDeleteResult.Deleted)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    protected override Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        HasVisibleOwner(key, DeletionState.Active, cancellationToken);

    protected override Task<bool> CanRestore(Guid key, CancellationToken cancellationToken) =>
        HasVisibleOwner(key, DeletionState.Deleted, cancellationToken);

    public new Task<bool> Ensure(Guid key, WorkUnitDraft draft, CancellationToken cancellationToken = default) =>
        EnsureWithinSerializableTransaction(key, draft, cancellationToken);

    Task<bool> IVersionedCommands<WorkUnitDraft>.Ensure(
        Guid key, WorkUnitDraft draft, CancellationToken cancellationToken) =>
        Ensure(key, draft, cancellationToken);

    protected override WorkUnit Build(WorkUnitDraft draft) =>
        new(draft.Name.Trim(), draft.Position);

    protected override void Stamp(WorkUnit entity, WorkUnitDraft draft)
    {
        Database.Entry(entity).Property<Guid>("WorkId").CurrentValue = draft.WorkId;
        var key = Database.Entry(entity).Property<Guid>(VersionedColumns.Key).CurrentValue;
        var previous = ActiveLatest(FanSub.WorkUnits).OfKey(key)
            .Select(unit => new
            {
                GroupId = EF.Property<Guid?>(unit, "WorkGroupId"),
                CoverImageId = EF.Property<Guid?>(unit, IntellectualPropertyConfiguration.CoverImageIdProperty),
                unit.IsFiller
            }).SingleOrDefault();
        Database.Entry(entity).Property<Guid?>("WorkGroupId").CurrentValue = draft.GroupId.Match(
            () => previous?.GroupId,
            group => group.Match(() => (Guid?)null, id => id));
        Database.Entry(entity).Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty).CurrentValue =
            draft.CoverImageId.Match(() => previous?.CoverImageId, cover => cover.ToNullable());
        Database.Entry(entity).Property(unit => unit.IsFiller).CurrentValue =
            draft.IsFiller.Match(() => previous?.IsFiller ?? false, value => value);
    }

    public async Task<VersionedSaveResult> SetGroup(
        Guid unitId, long expectedVersion, Option<Guid> groupId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var unit = await ActiveLatest(FanSub.WorkUnits).OfKey(unitId)
            .Select(row => new
            {
                row.Name,
                row.Position,
                WorkId = EF.Property<Guid>(row, "WorkId")
            }).SingleOrDefaultAsync(cancellationToken);
        if (unit is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        var result = await Update(unitId, expectedVersion,
            new WorkUnitDraft(unit.Name, unit.Position, unit.WorkId, Some(groupId)), cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        WorkUnitDraft draft,
        CancellationToken cancellationToken)
    {
        await RequireSerializableTransaction(cancellationToken);
        var name = draft.Name.Trim();
        if (string.IsNullOrWhiteSpace(name)
            || name.Length > WorkUnit.MaxNameLength
            || draft.Position < 0)
        {
            return Some(FanSubRejections.InvalidWorkUnit);
        }
        var ownerKind = await ActiveLatest(FanSub.Works).OfKey(draft.WorkId)
            .Join(ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, property) => (WorkKind?)work.Kind).SingleOrDefaultAsync(cancellationToken);
        if (ownerKind is null)
        {
            return Some(FanSubRejections.UnknownReference);
        }
        var previous = await ActiveLatest(FanSub.WorkUnits).OfKey(key)
            .Select(unit => new
            {
                WorkId = EF.Property<Guid>(unit, "WorkId"),
                GroupId = EF.Property<Guid?>(unit, "WorkGroupId"),
                CoverImageId = EF.Property<Guid?>(unit, IntellectualPropertyConfiguration.CoverImageIdProperty),
                unit.IsFiller
            }).SingleOrDefaultAsync(cancellationToken);
        if (ownerKind != WorkKind.AnimeSeries && draft.IsFiller.Match(() => previous?.IsFiller ?? false, value => value))
        {
            return Some(FanSubRejections.InvalidFiller);
        }
        if (previous is not null && previous.WorkId != draft.WorkId
            && ownerKind != WorkKind.Manga && ownerKind != WorkKind.VisualNovel
            && await WorkUnitHasPageHistory(key, cancellationToken))
        {
            return Some(FanSubRejections.WorkHasReleasePages);
        }
        var groupId = draft.GroupId.Match(
            () => previous?.GroupId,
            group => group.Match(() => (Guid?)null, id => id));
        var explicitlyChanged = draft.GroupId.Match(() => false, _ => true);
        if (!explicitlyChanged && previous?.GroupId is not null && previous.WorkId != draft.WorkId)
        {
            return Some(FanSubRejections.InvalidWorkGroup);
        }
        if (explicitlyChanged && groupId is not null)
        {
            var groupExists = await ActiveLatest(FanSub.WorkGroups).OfKey(groupId.Value)
                .AnyAsync(group => EF.Property<Guid>(group, "WorkId") == draft.WorkId, cancellationToken);
            var kindValid = await ActiveLatest(FanSub.Works).OfKey(draft.WorkId)
                .AnyAsync(work => work.Kind == WorkKind.Manga || work.Kind == WorkKind.AnimeSeries
                                  || work.Kind == WorkKind.LightNovel || work.Kind == WorkKind.VisualNovel, cancellationToken);
            if (!groupExists || !kindValid)
            {
                return Some(FanSubRejections.InvalidWorkGroup);
            }
        }
        var coverImageId = draft.CoverImageId.Match(() => previous?.CoverImageId, cover => cover.ToNullable());
        if (coverImageId is { } imageId
            && (await files.GetScoped(FanSubFileTypes.WorkUnitCovers, key, imageId, cancellationToken)).IsNone())
        {
            return Some(FanSubRejections.UnknownCatalogCoverImage);
        }
        var duplicate = await ActiveLatest(FanSub.WorkUnits).AnyAsync(
            unit => EF.Property<Guid>(unit, "WorkId") == draft.WorkId
                    && unit.Position == draft.Position
                    && EF.Property<Guid>(unit, VersionedColumns.Key) != key,
            cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateWorkUnit);
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        return await HasCatalogLinkHistory(CatalogLinkOwnerScope.WorkUnit, key, cancellationToken)
               || await FanSub.Releases.AnyAsync(
            release => EF.Property<Guid>(release, "WorkUnitId") == key,
            cancellationToken);
    }

    private async Task<bool> HasVisibleOwner(
        Guid key,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        using var includeDeleted = FanSub.SoftDelete.IncludeDeleted();
        var workId = await FanSub.InDeletionState(FanSub.WorkUnits, state)
            .LatestOf(FanSub.WorkUnits)
            .OfKey(key)
            .Select(unit => (Guid?)EF.Property<Guid>(unit, "WorkId"))
            .SingleOrDefaultAsync(cancellationToken);
        if (workId is null)
        {
            return false;
        }

        var intellectualPropertyId = await ActiveLatest(FanSub.Works)
            .OfKey(workId.Value)
            .Select(work => (Guid?)EF.Property<Guid>(work, "IntellectualPropertyId"))
            .SingleOrDefaultAsync(cancellationToken);
        return intellectualPropertyId is { } ownerId
               && await IsActive(FanSub.IntellectualProperties, ownerId, cancellationToken);
    }
}

public sealed class WorkRelationshipCommands(IFanSubContext context)
    : FanSubCommands<WorkRelationship, WorkRelationshipDraft>(context)
{
    protected override WorkRelationship Build(WorkRelationshipDraft draft) =>
        new(draft.Kind);

    protected override Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        HasVisibleOwners(key, DeletionState.Active, cancellationToken);

    protected override Task<bool> CanRestore(Guid key, CancellationToken cancellationToken) =>
        HasVisibleOwners(key, DeletionState.Deleted, cancellationToken);

    public override async Task<HardDeleteResult> HardDelete(
        Guid key,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = Database.Database.CurrentTransaction is null
            ? await Database.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.Serializable, cancellationToken)
            : null;
        var deletedRelationships = FanSub.InDeletionState(FanSub.WorkRelationships, DeletionState.Deleted)
            .LatestOf(FanSub.WorkRelationships);
        if (!await deletedRelationships.OfKey(key).AnyAsync(cancellationToken))
        {
            return HardDeleteResult.NotFound;
        }
        if (!await HasVisibleOwners(key, DeletionState.Deleted, cancellationToken))
        {
            return HardDeleteResult.Rejected;
        }
        var result = await base.HardDelete(key, cancellationToken);
        if (result == HardDeleteResult.Deleted && transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    private async Task<bool> HasVisibleOwners(
        Guid key,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        var relationships = FanSub.InDeletionState(FanSub.WorkRelationships, state)
            .LatestOf(FanSub.WorkRelationships);
        var owners = await relationships.OfKey(key)
            .Select(relationship => new
            {
                SourceWorkId = EF.Property<Guid>(relationship, "SourceWorkId"),
                TargetWorkId = EF.Property<Guid>(relationship, "TargetWorkId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        return owners is not null
            && await IsActive(FanSub.Works, owners.SourceWorkId, cancellationToken)
            && await IsActive(FanSub.Works, owners.TargetWorkId, cancellationToken);
    }

    protected override void Stamp(WorkRelationship entity, WorkRelationshipDraft draft)
    {
        Database.Entry(entity).Property<Guid>("SourceWorkId").CurrentValue = draft.SourceWorkId;
        Database.Entry(entity).Property<Guid>("TargetWorkId").CurrentValue = draft.TargetWorkId;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        WorkRelationshipDraft draft,
        CancellationToken cancellationToken)
    {
        if (draft.SourceWorkId == draft.TargetWorkId)
        {
            return Some(FanSubRejections.InvalidRelationship);
        }
        if (!Enum.IsDefined(draft.Kind))
        {
            return Some(FanSubRejections.InvalidRelationshipKind);
        }
        if (!await IsActive(FanSub.Works, draft.SourceWorkId, cancellationToken)
            || !await IsActive(FanSub.Works, draft.TargetWorkId, cancellationToken))
        {
            return Some(FanSubRejections.UnknownReference);
        }
        var duplicate = await ActiveLatest(FanSub.WorkRelationships).AnyAsync(
            relationship => EF.Property<Guid>(relationship, "SourceWorkId") == draft.SourceWorkId
                            && EF.Property<Guid>(relationship, "TargetWorkId") == draft.TargetWorkId
                            && relationship.Kind == draft.Kind
                            && EF.Property<Guid>(relationship, VersionedColumns.Key) != key,
            cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateRelationship);
    }
}

public sealed class ReleaseCommands(IFanSubContext context, IModuleFiles files, IModuleNotifications notifications)
    : FanSubCommands<Release, ReleaseDraft>(context), IFanSubReleaseCommands
{
    private IModuleFiles Files { get; } = files;

    public override Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default) =>
        HardDeleteWithinSerializableTransaction(
            key,
            cancellationToken,
            Files,
            FanSubFileTypes.ReleasePages,
            FanSubFileTypes.ReleaseDeliveryFiles,
            FanSubFileTypes.ReleaseDownloads);

    protected override async Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        !await ActiveLatest(FanSub.FanSubReleaseSubmissions)
            .AnyAsync(submission => EF.Property<Guid>(submission, "ReleaseId") == key, cancellationToken);

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        return await FanSub.ReleasePages.AnyAsync(
                   page => EF.Property<Guid>(page, "ReleaseId") == key, cancellationToken)
               || await FanSub.ReleaseDeliveryItems.AnyAsync(
                   item => EF.Property<Guid>(item, "ReleaseId") == key, cancellationToken)
               || await FanSub.ReleaseChecklistItems.AnyAsync(
                   item => EF.Property<Guid>(item, "ReleaseId") == key, cancellationToken)
               || await FanSub.ReleaseCredits.AnyAsync(
                   credit => EF.Property<Guid>(credit, "ReleaseId") == key, cancellationToken)
               || await FanSub.ReleaseTeamMemberships.AnyAsync(
                   membership => EF.Property<Guid>(membership, "ReleaseId") == key, cancellationToken)
               || await FanSub.ReleaseArchiveRecords.AnyAsync(
                   archive => EF.Property<Guid>(archive, VersionedColumns.Key) == key, cancellationToken)
               || await FanSub.Releases.IgnoreQueryFilters().AnyAsync(
                   release => EF.Property<Guid>(release, VersionedColumns.Key) == key
                              && release.Status == ReleaseStatus.Published,
                   cancellationToken)
               || await FanSub.FanSubReleaseSubmissions.AnyAsync(
                   submission => EF.Property<Guid>(submission, "ReleaseId") == key, cancellationToken);
    }

    protected override Release Build(ReleaseDraft draft) =>
        new(draft.Locale.Trim(), ReleaseStatus.Draft, draft.Description);

    protected override void Stamp(Release entity, ReleaseDraft draft)
    {
        Database.Entry(entity).Property<Guid>("WorkUnitId").CurrentValue = draft.WorkUnitId;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        ReleaseDraft draft,
        CancellationToken cancellationToken)
    {
        var locale = draft.Locale.Trim();
        if (string.IsNullOrWhiteSpace(locale) || locale.Length > Release.MaxLocaleLength)
        {
            return Some(FanSubRejections.InvalidLocale);
        }
        if (draft.Description is null || draft.Description.Length > Release.MaxDescriptionLength)
        {
            return Some(FanSubRejections.InvalidReleaseDescription);
        }

        var chain = await ActiveLatest(FanSub.WorkUnits)
            .OfKey(draft.WorkUnitId)
            .Select(unit => Some(EF.Property<Guid>(unit, "WorkId")))
            .SingleOrDefaultAsync(cancellationToken);
        if (chain.IsNone())
        {
            return Some(FanSubRejections.UnknownReference);
        }
        var workPropertyId = await chain.Match(
            () => Task.FromResult<Option<Guid>>(None),
            workId => ActiveLatest(FanSub.Works)
                .OfKey(workId)
                .Select(work => Some(EF.Property<Guid>(work, "IntellectualPropertyId")))
                .SingleOrDefaultAsync(cancellationToken));
        var workPropertyIsActive = await workPropertyId.Match(
            () => Task.FromResult(false),
            propertyId => IsActive(FanSub.IntellectualProperties, propertyId, cancellationToken));
        if (!workPropertyIsActive)
        {
            return Some(FanSubRejections.UnknownReference);
        }

        var targetWorkId = chain.ToNullable();
        var targetSupportsPages = await ActiveLatest(FanSub.Works)
            .Where(work => EF.Property<Guid>(work, VersionedColumns.Key) == targetWorkId
                           && (work.Kind == WorkKind.Manga || work.Kind == WorkKind.VisualNovel))
            .AnyAsync(cancellationToken);
        if (!targetSupportsPages && await FanSub.ReleasePages.IgnoreQueryFilters()
                .AnyAsync(page => EF.Property<Guid>(page, "ReleaseId") == key, cancellationToken))
        {
            return Some(FanSubRejections.WorkHasReleasePages);
        }

        var duplicate = await ActiveLatest(FanSub.Releases).AnyAsync(
            release => EF.Property<Guid>(release, "WorkUnitId") == draft.WorkUnitId
                       && release.Locale.ToLower() == locale.ToLower()
                       && release.Status != ReleaseStatus.Discarded
                       && EF.Property<Guid>(release, VersionedColumns.Key) != key,
            cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateRelease);
    }

    protected override async Task Saved(
        VersionedKey<Guid> id,
        ReleaseDraft draft,
        CancellationToken cancellationToken)
    {
        if (id.Version == 1)
        {
            return;
        }

        var sourceVersion = id.Version - 1;
        var previousStatus = await FanSub.Releases
            .OfVersion(new VersionedKey<Guid>(id.Key, sourceVersion))
            .Select(release => release.Status)
            .SingleAsync(cancellationToken);
        if (previousStatus == ReleaseStatus.Reverted)
        {
            sourceVersion = await ActiveLatestIncludingRestricted(
                    FanSub.Releases.Where(release => release.Status == ReleaseStatus.Published))
                .OfKey(id.Key)
                .Select(release => EF.Property<long>(release, VersionedColumns.Version))
                .SingleAsync(cancellationToken);
        }
        var children = await PrepareChildren(id.Key, sourceVersion, cancellationToken);
        AddChildren(id.Key, id.Version, children);
        await CopyDeliveryRestrictions(children, cancellationToken);
        if (children.HasAny)
        {
            await Database.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task<VersionedSaveResult> Discard(
        Guid releaseId,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        if (releaseId == Guid.Empty || expectedVersion < 1 || expectedVersion == long.MaxValue)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var current = await ActiveLatest(FanSub.Releases).OfKey(releaseId)
            .Select(release => new
            {
                Version = EF.Property<long>(release, VersionedColumns.Version),
                WorkUnitId = EF.Property<Guid>(release, "WorkUnitId"),
                release.Locale,
                release.Status
            }).SingleOrDefaultAsync(cancellationToken);
        if (current is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        var ownerVisible = await ActiveLatest(FanSub.WorkUnits)
            .OfKey(current.WorkUnitId)
            .Join(ActiveLatest(FanSub.Works),
                unit => EF.Property<Guid>(unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (_, work) => work)
            .Join(ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (_, property) => property)
            .AnyAsync(cancellationToken);
        if (!ownerVisible)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (current.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (current.Status != ReleaseStatus.Draft)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }

        var published = await ActiveLatestIncludingRestricted(
                FanSub.Releases.Where(release => release.Status == ReleaseStatus.Published))
            .OfKey(releaseId)
            .Select(release => new { release.Locale, release.Description })
            .SingleOrDefaultAsync(cancellationToken);
        var marker = published is null
            ? new Release(current.Locale, ReleaseStatus.Discarded, string.Empty)
            : new Release(published.Locale, ReleaseStatus.Reverted, published.Description);
        Database.Set<Release>().Add(marker);
        Database.Entry(marker).StampVersionedKey(releaseId, expectedVersion + 1);
        Database.Entry(marker).Property<Guid>("WorkUnitId").CurrentValue = current.WorkUnitId;
        await Database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(releaseId, expectedVersion + 1));
    }

    public async Task<VersionedSaveResult> Publish(
        Guid releaseId,
        long expectedVersion,
        int maximumPageBytes,
        long maximumArchiveBytes,
        CancellationToken cancellationToken = default)
    {
        if (releaseId == Guid.Empty
            || expectedVersion < 1
            || expectedVersion == long.MaxValue
            || maximumPageBytes <= 0
            || maximumArchiveBytes <= 0)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseArchive);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var release = await ActiveLatest(FanSub.Releases)
            .OfKey(releaseId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                WorkUnitId = EF.Property<Guid>(row, "WorkUnitId"),
                row.Locale,
                row.Description,
                row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (release is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (release.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (release.Status != ReleaseStatus.Draft)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }

        var approvedSubmission = await ActiveLatest(FanSub.FanSubReleaseSubmissions)
            .Where(submission => EF.Property<Guid>(submission, "ReleaseId") == releaseId
                                 && EF.Property<long>(submission, "ReleaseVersion") == expectedVersion
                                 && submission.Status == FanSubReleaseSubmissionStatus.Approved)
            .Join(ActiveLatest(FanSub.ReleaseTeamMemberships),
                submission => new
                {
                    ReleaseId = EF.Property<Guid>(submission, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(submission, "ReleaseVersion"),
                    TeamId = EF.Property<Guid>(submission, "SubmitterTeamId")
                },
                membership => new
                {
                    ReleaseId = EF.Property<Guid>(membership, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(membership, "ReleaseVersion"),
                    TeamId = EF.Property<Guid>(membership, "TeamId")
                },
                (submission, membership) => new
                {
                    TeamId = EF.Property<Guid>(submission, "SubmitterTeamId"),
                    TeamVersion = EF.Property<long>(membership, "TeamVersion")
                })
            .FirstOrDefaultAsync(cancellationToken);
        if (approvedSubmission is null)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseSubmissionNotApproved);
        }
        if (!await FanSubRegistrationEligibility.IsEligibleToSubmit(
                FanSub, approvedSubmission.TeamId, approvedSubmission.TeamVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.TeamNotEligibleForSubmission);
        }

        var restrictionContext = Database as IContentRestrictionContext;
        var previousHiddenIds = restrictionContext?.HiddenContentIds;
        var localeContext = Database as IContentLocaleContext;
        var previousIncludeAllLocales = localeContext?.IncludeAllContentLocales;
        if (restrictionContext is not null)
        {
            restrictionContext.HiddenContentIds = [];
        }
        if (localeContext is not null)
        {
            localeContext.IncludeAllContentLocales = true;
        }

        try
        {
            var children = await PrepareChildren(releaseId, expectedVersion, cancellationToken);
            if (children.Pages.Count != 0 && !await ReleaseSupportsPages(releaseId, cancellationToken))
            {
                return new VersionedSaveResult.Rejected(FanSubRejections.ReleasePagesNotSupported);
            }
            if (children.Pages.Count == 0)
            {
                if (children.DeliveryItems.Count == 0)
                {
                    return new VersionedSaveResult.Rejected(
                        await ReleaseSupportsPages(releaseId, cancellationToken)
                            ? FanSubRejections.InvalidReleaseArchive
                            : FanSubRejections.ReleaseDeliveryRequired);
                }
                foreach (var item in children.DeliveryItems)
                {
                    if (string.IsNullOrWhiteSpace(item.Name)
                        || item.Name.Length > ReleaseDeliveryItem.MaxNameLength
                        || item.Name.Any(char.IsControl))
                    {
                        return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
                    }
                    switch (item.Kind)
                    {
                        case ReleaseDeliveryKind.File when item.FileId is { } fileId
                                                           && fileId != Guid.Empty && item.Address is null:
                            Option<IModuleFiles.FileContent> deliveryFile;
                            try
                            {
                                deliveryFile = await Files.OpenScoped(
                                    FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId,
                                    (int)Math.Min(maximumArchiveBytes, int.MaxValue), cancellationToken);
                            }
                            catch (ContentSizeLimitExceededException)
                            {
                                return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseDeliveryTooLarge);
                            }
                            if (deliveryFile.IsNone() || deliveryFile.Match(() => true, file => file.Bytes.Length == 0))
                            {
                                return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
                            }
                            break;
                        case ReleaseDeliveryKind.WebLink when item.FileId is null
                                                              && item.Address?.Length <= ReleaseDeliveryItem.MaxAddressLength
                                                              && FanSubDeliveryAddress.IsWebAddress(item.Address):
                        case ReleaseDeliveryKind.MagnetLink when item.FileId is null
                                                                 && item.Address?.Length <= ReleaseDeliveryItem.MaxAddressLength
                                                                 && FanSubDeliveryAddress.IsMagnetAddress(item.Address):
                            break;
                        default:
                            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseDelivery);
                    }
                }

                var deliveryVersion = expectedVersion + 1;
                var publishedDelivery = new Release(release.Locale, ReleaseStatus.Published, release.Description);
                Database.Set<Release>().Add(publishedDelivery);
                Database.Entry(publishedDelivery).StampVersionedKey(releaseId, deliveryVersion);
                Database.Entry(publishedDelivery).Property<Guid>("WorkUnitId").CurrentValue = release.WorkUnitId;
                AddChildren(releaseId, deliveryVersion, children);
                await CopyDeliveryRestrictions(children, cancellationToken);
                if (Database is IContentLocaleStore { ContentLocaleSpecified: true } deliveryLocales)
                {
                    await deliveryLocales.StageContentLocale(
                        nameof(Release), releaseId, deliveryLocales.SelectedContentLocale, cancellationToken);
                }
                try
                {
                    await Database.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateException)
                {
                    Database.ChangeTracker.Clear();
                    return new VersionedSaveResult.VersionConflict();
                }
                await NotifySubscribers(releaseId, release.WorkUnitId, deliveryVersion, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return new VersionedSaveResult.Saved(new VersionedKey<Guid>(releaseId, deliveryVersion));
            }

            var inputPages = new List<ReleaseArchiveInputPage>(children.Pages.Count);
            foreach (var page in children.Pages.OrderBy(page => page.Position).ThenBy(page => page.Id))
            {
                Option<IModuleFiles.FileContent> content;
                try
                {
                    content = await Files.OpenScoped(
                        FanSubFileTypes.ReleasePages,
                        releaseId,
                        page.ImageId,
                        maximumPageBytes,
                        cancellationToken);
                }
                catch (ContentSizeLimitExceededException)
                {
                    return new VersionedSaveResult.Rejected(FanSubRejections.ReleasePageTooLarge);
                }

                if (content.IsNone())
                {
                    return new VersionedSaveResult.Rejected(FanSubRejections.UnknownReleasePageImage);
                }
                inputPages.Add(new ReleaseArchiveInputPage(
                    page.Id,
                    page.FileName,
                    content.Match(
                        () => throw new InvalidOperationException("The release page content disappeared during publication."),
                        file => file.Bytes)));
            }

            var targetVersion = expectedVersion + 1;
            var buildResult = ReleaseArchiveBuilder.Build(
                release.WorkUnitId,
                releaseId,
                targetVersion,
                release.Locale,
                inputPages,
                maximumArchiveBytes);
            if (buildResult is ReleaseArchiveBuildResult.TooLarge)
            {
                return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseArchiveTooLarge);
            }
            if (buildResult is not ReleaseArchiveBuildResult.Built built)
            {
                return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseArchive);
            }

            var published = new Release(release.Locale, ReleaseStatus.Published, release.Description);
            Database.Set<Release>().Add(published);
            Database.Entry(published).StampVersionedKey(releaseId, targetVersion);
            Database.Entry(published).Property<Guid>("WorkUnitId").CurrentValue = release.WorkUnitId;
            AddChildren(releaseId, targetVersion, children);
            await CopyDeliveryRestrictions(children, cancellationToken);
            if (Database is IContentLocaleStore { ContentLocaleSpecified: true } locales)
            {
                await locales.StageContentLocale(
                    nameof(Release),
                    releaseId,
                    locales.SelectedContentLocale,
                    cancellationToken);
            }

            try
            {
                await Database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                Database.ChangeTracker.Clear();
                return new VersionedSaveResult.VersionConflict();
            }

            var archiveId = await Files.Add(new IModuleFiles.Upload(
                FanSubFileTypes.ReleaseDownloads,
                $"{release.WorkUnitId:N}-{releaseId:N}-v{targetVersion}.zip",
                "application/zip",
                built.Bytes), cancellationToken);
            if (archiveId == Guid.Empty)
            {
                throw new InvalidOperationException("The release archive storage returned an empty file ID.");
            }
            await Files.Attach(FanSubFileTypes.ReleaseDownloads, releaseId, [archiveId], cancellationToken);
            if ((await Files.GetScoped(
                    FanSubFileTypes.ReleaseDownloads,
                    releaseId,
                    archiveId,
                    cancellationToken)).IsNone())
            {
                throw new InvalidOperationException("The release archive was not attached to its release.");
            }

            var manifestJson = JsonSerializer.Serialize(built.Manifest);
            if (manifestJson.Length > ReleaseArchiveRecord.MaxManifestJsonLength)
            {
                return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseArchive);
            }
            var manifest = new ReleaseArchiveRecord(archiveId, manifestJson);
            Database.Set<ReleaseArchiveRecord>().Add(manifest);
            Database.Entry(manifest).StampVersionedKey(releaseId, targetVersion);

            try
            {
                await Database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                Database.ChangeTracker.Clear();
                return new VersionedSaveResult.VersionConflict();
            }

            await NotifySubscribers(releaseId, release.WorkUnitId, targetVersion, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new VersionedSaveResult.Saved(new VersionedKey<Guid>(releaseId, targetVersion));
        }
        finally
        {
            if (restrictionContext is not null && previousHiddenIds is not null)
            {
                restrictionContext.HiddenContentIds = previousHiddenIds;
            }
            if (localeContext is not null && previousIncludeAllLocales is not null)
            {
                localeContext.IncludeAllContentLocales = previousIncludeAllLocales.Value;
            }
        }
    }

    private async Task NotifySubscribers(Guid releaseId, Guid unitId, long version, CancellationToken cancellationToken)
    {
        var workId = await ActiveLatestIncludingRestricted(FanSub.WorkUnits).OfKey(unitId)
            .Select(unit => EF.Property<Guid>(unit, "WorkId"))
            .SingleAsync(cancellationToken);
        var recipients = await new FanSubWorkSubscriptions(FanSub).Recipients(workId, cancellationToken);
        foreach (var recipient in recipients)
        {
            await notifications.Raise(new ModuleNotification(
                FanSubModuleNames.Key, $"work-release:{releaseId}:{version}",
                "fansub.notifications.workRelease", $"#/fansub/reader/{releaseId}",
                Some(recipient), Some(FanSubModuleNames.TranslationReadGrant)), cancellationToken);
        }
    }

    private async Task<ReleaseVersionChildren> PrepareChildren(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken)
    {
        var pages = await ActiveLatestIncludingRestricted(FanSub.ReleasePages)
            .Where(page => EF.Property<Guid>(page, "ReleaseId") == releaseId
                           && EF.Property<long>(page, "ReleaseVersion") == releaseVersion)
            .OrderBy(page => page.Position)
            .Select(page => new { page.ImageId, page.FileName, page.Position })
            .ToListAsync(cancellationToken);
        var memberships = await ActiveLatestIncludingRestricted(FanSub.ReleaseTeamMemberships)
            .Where(membership => EF.Property<Guid>(membership, "ReleaseId") == releaseId
                                 && EF.Property<long>(membership, "ReleaseVersion") == releaseVersion)
            .Select(membership => new
            {
                TeamId = EF.Property<Guid>(membership, "TeamId"),
                TeamVersion = EF.Property<long>(membership, "TeamVersion")
            })
            .ToListAsync(cancellationToken);
        var checklistItems = await ActiveLatestIncludingRestricted(FanSub.ReleaseChecklistItems)
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == releaseVersion)
            .Select(item => new { item.Text, item.Locale, item.Completed })
            .ToListAsync(cancellationToken);
        var credits = await ActiveLatestIncludingRestricted(FanSub.ReleaseCredits)
            .Where(credit => EF.Property<Guid>(credit, "ReleaseId") == releaseId
                             && EF.Property<long>(credit, "ReleaseVersion") == releaseVersion)
            .Select(credit => new
            {
                credit.PersonName,
                credit.Position,
                credit.Scope,
                AccountId = EF.Property<Guid?>(credit, "AccountId"),
                OwnerId = EF.Property<Guid>(credit, "OwnerId"),
                OwnerScope = EF.Property<string>(credit, "OwnerScope")
            })
            .ToListAsync(cancellationToken);
        var deliveryItems = await ActiveLatestIncludingRestricted(FanSub.ReleaseDeliveryItems)
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == releaseVersion)
            .Select(item => new { Id = EF.Property<Guid>(item, VersionedColumns.Key), item.Kind, item.Name, item.FileId, item.Address })
            .ToListAsync(cancellationToken);

        return new ReleaseVersionChildren(
            pages.Select(page => new PageCopy(Guid.CreateVersion7(), page.ImageId, page.FileName, page.Position)).ToArray(),
            deliveryItems.Select(item => new DeliveryCopy(
                Guid.CreateVersion7(), item.Id, item.Kind, item.Name, item.FileId, item.Address)).ToArray(),
            memberships.Select(membership => new MembershipCopy(
                Guid.CreateVersion7(),
                membership.TeamId,
                membership.TeamVersion)).ToArray(),
            checklistItems.Select(item => new ChecklistCopy(
                Guid.CreateVersion7(),
                item.Text,
                item.Locale,
                item.Completed)).ToArray(),
            credits.Select(credit => new CreditCopy(
                Guid.CreateVersion7(),
                credit.PersonName,
                credit.Position,
                credit.Scope,
                credit.OwnerId,
                credit.OwnerScope,
                credit.AccountId)).ToArray());
    }

    private void AddChildren(Guid releaseId, long releaseVersion, ReleaseVersionChildren children)
    {
        foreach (var copy in children.Pages)
        {
            var page = new ReleasePage(copy.ImageId, copy.FileName, copy.Position);
            Database.Set<ReleasePage>().Add(page);
            Database.Entry(page).StampVersionedKey(copy.Id, 1);
            Database.Entry(page).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            Database.Entry(page).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
        }

        foreach (var copy in children.DeliveryItems)
        {
            var item = new ReleaseDeliveryItem(copy.Kind, copy.Name, copy.FileId, copy.Address);
            Database.Set<ReleaseDeliveryItem>().Add(item);
            Database.Entry(item).StampVersionedKey(copy.Id, 1);
            Database.Entry(item).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            Database.Entry(item).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
        }
        foreach (var copy in children.Memberships)
        {
            var membership = new ReleaseTeamMembership();
            Database.Set<ReleaseTeamMembership>().Add(membership);
            Database.Entry(membership).StampVersionedKey(copy.Id, 1);
            Database.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            Database.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
            Database.Entry(membership).Property<Guid>("TeamId").CurrentValue = copy.TeamId;
            Database.Entry(membership).Property<long>("TeamVersion").CurrentValue = copy.TeamVersion;
        }
        foreach (var copy in children.ChecklistItems)
        {
            var item = new ReleaseChecklistItem(copy.Text, copy.Locale, copy.Completed);
            Database.Set<ReleaseChecklistItem>().Add(item);
            Database.Entry(item).StampVersionedKey(copy.Id, 1);
            Database.Entry(item).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            Database.Entry(item).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
        }
        foreach (var copy in children.Credits)
        {
            var credit = new ReleaseCredit(copy.PersonName, copy.Position, copy.Scope);
            Database.Set<ReleaseCredit>().Add(credit);
            Database.Entry(credit).StampVersionedKey(copy.Id, 1);
            Database.Entry(credit).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            Database.Entry(credit).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
            Database.Entry(credit).Property<Guid>("OwnerId").CurrentValue = copy.OwnerId;
            Database.Entry(credit).Property<string>("OwnerScope").CurrentValue = copy.OwnerScope;
            Database.Entry(credit).Property<Guid?>("AccountId").CurrentValue = copy.AccountId;
        }
    }

    private async Task CopyDeliveryRestrictions(ReleaseVersionChildren children, CancellationToken cancellationToken)
    {
        foreach (var item in children.DeliveryItems)
        {
            if (Database is IContentRestrictionStore restrictions)
            {
                await restrictions.StageCopyContentRestriction(
                    nameof(ReleaseDeliveryItem), item.SourceId, item.Id, cancellationToken);
            }
            if (Database is IContentLocaleStore locales)
            {
                var locale = await locales.FindContentLocale(nameof(ReleaseDeliveryItem), item.SourceId, cancellationToken);
                if (!locale.IsNone())
                {
                    await locales.StageContentLocale(nameof(ReleaseDeliveryItem), item.Id, locale, cancellationToken);
                }
            }
        }
    }

    private IQueryable<TRecord> ActiveLatestIncludingRestricted<TRecord>(IQueryable<TRecord> records)
        where TRecord : class
    {
        var all = records.IgnoreQueryFilters(
            [ContentRestrictionExtensions.FilterName, ContentLocaleExtensions.FilterName]);
        return FanSub.InDeletionState(all, DeletionState.Active).LatestOf(all);
    }

    private sealed record PageCopy(Guid Id, Guid ImageId, string FileName, int Position);

    private sealed record DeliveryCopy(
        Guid Id, Guid SourceId, ReleaseDeliveryKind Kind, string Name, Guid? FileId, string? Address);

    private sealed record MembershipCopy(Guid Id, Guid TeamId, long TeamVersion);

    private sealed record ChecklistCopy(Guid Id, string Text, string Locale, bool Completed);

    private sealed record CreditCopy(
        Guid Id,
        string PersonName,
        string Position,
        ReleaseCreditScope Scope,
        Guid OwnerId,
        string OwnerScope,
        Guid? AccountId);

    private sealed record ReleaseVersionChildren(
        IReadOnlyList<PageCopy> Pages,
        IReadOnlyList<DeliveryCopy> DeliveryItems,
        IReadOnlyList<MembershipCopy> Memberships,
        IReadOnlyList<ChecklistCopy> ChecklistItems,
        IReadOnlyList<CreditCopy> Credits)
    {
        public bool HasAny =>
            Pages.Count > 0 || DeliveryItems.Count > 0 || Memberships.Count > 0 || ChecklistItems.Count > 0 || Credits.Count > 0;
    }

}

public sealed class ReleaseChecklistItemCommands(IFanSubContext context)
    : FanSubCommands<ReleaseChecklistItem, ReleaseChecklistItemDraft>(context)
{
    public override Task<VersionedSaveResult> Create(
        ReleaseChecklistItemDraft draft,
        CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    protected override Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        CanChangeCurrentDraft(key, false, cancellationToken);

    public override Task<bool> Restore(Guid key, CancellationToken cancellationToken = default) =>
        RestoreWithinSerializableTransaction(key, cancellationToken);

    protected override Task<bool> CanRestore(Guid key, CancellationToken cancellationToken) =>
        CanChangeCurrentDraft(key, true, cancellationToken);

    public async Task<VersionedSaveResult> DeleteExact(
        Guid key,
        long expectedVersion,
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        using (FanSub.SoftDelete.IncludeDeleted())
        {
            var item = await FanSub.ReleaseChecklistItems
                .LatestOf(FanSub.ReleaseChecklistItems)
                .OfKey(key)
                .Select(row => new
                {
                    Version = EF.Property<long>(row, VersionedColumns.Version),
                    ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (item is null || item.ReleaseId != releaseId || item.ReleaseVersion != releaseVersion)
            {
                return new VersionedSaveResult.NotFound();
            }
            if (item.Version != expectedVersion)
            {
                return new VersionedSaveResult.VersionConflict();
            }
        }

        if (!await IsCurrentDraftReleaseVersion(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }
        if (await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseVersionSubmitted);
        }

        if (!await base.Delete(key, cancellationToken))
        {
            return new VersionedSaveResult.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(key, expectedVersion));
    }

    protected override ReleaseChecklistItem Build(ReleaseChecklistItemDraft draft) =>
        new(draft.Text.Trim(), draft.Locale.Trim(), draft.Completed);

    protected override void Stamp(ReleaseChecklistItem entity, ReleaseChecklistItemDraft draft)
    {
        Database.Entry(entity).Property<Guid>("ReleaseId").CurrentValue = draft.ReleaseId;
        Database.Entry(entity).Property<long>("ReleaseVersion").CurrentValue = draft.ReleaseVersion;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        ReleaseChecklistItemDraft draft,
        CancellationToken cancellationToken)
    {
        var text = draft.Text.Trim();
        var locale = draft.Locale.Trim();
        if (string.IsNullOrWhiteSpace(text)
            || text.Length > ReleaseChecklistItem.MaxTextLength
            || string.IsNullOrWhiteSpace(locale)
            || locale.Length > ReleaseChecklistItem.MaxLocaleLength)
        {
            return Some(FanSubRejections.InvalidChecklistItem);
        }

        using (FanSub.SoftDelete.IncludeDeleted())
        {
            var existing = await FanSub.ReleaseChecklistItems
                .LatestOf(FanSub.ReleaseChecklistItems)
                .OfKey(key)
                .Select(row => new
                {
                    ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (existing is not null
                && (existing.ReleaseId != draft.ReleaseId || existing.ReleaseVersion != draft.ReleaseVersion))
            {
                return Some(FanSubRejections.ChecklistItemCannotMove);
            }
            if (existing is not null
                && !await FanSub.InDeletionState(
                        FanSub.ReleaseChecklistItems,
                        DeletionState.Active)
                    .LatestOf(FanSub.ReleaseChecklistItems)
                    .OfKey(key)
                    .AnyAsync(cancellationToken))
            {
                return Some(FanSubRejections.InvalidChecklistItem);
            }
        }

        var release = await ActiveLatest(FanSub.Releases)
            .OfKey(draft.ReleaseId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                Status = row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (release is null)
        {
            return Some(FanSubRejections.UnknownRelease);
        }
        if (release.Version != draft.ReleaseVersion || release.Status != ReleaseStatus.Draft)
        {
            return Some(FanSubRejections.ReleaseFrozen);
        }
        if (await HasReleaseSubmission(draft.ReleaseId, draft.ReleaseVersion, cancellationToken))
        {
            return Some(FanSubRejections.ReleaseVersionSubmitted);
        }
        return None;
    }

    private async Task<bool> CanChangeCurrentDraft(
        Guid key,
        bool includeDeleted,
        CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted(includeDeleted);
        var state = includeDeleted ? DeletionState.Deleted : DeletionState.Active;
        var item = FanSub.InDeletionState(FanSub.ReleaseChecklistItems, state)
            .LatestOf(FanSub.ReleaseChecklistItems)
            .OfKey(key)
            .Select(row => new
            {
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
            })
            .SingleOrDefaultAsync(cancellationToken);
        var reference = await item;
        return reference is not null
               && await IsCurrentDraftReleaseVersion(
                   reference.ReleaseId,
                   reference.ReleaseVersion,
                   cancellationToken)
               && !await HasReleaseSubmission(reference.ReleaseId, reference.ReleaseVersion, cancellationToken);
    }
}

public sealed class ReleaseCreditCommands(IFanSubContext context)
    : FanSubCommands<ReleaseCredit, ReleaseCreditDraft>(context)
{
    public override Task<VersionedSaveResult> Create(
        ReleaseCreditDraft draft,
        CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    protected override Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        CanChangeCurrentDraft(key, false, cancellationToken);

    public override Task<bool> Restore(Guid key, CancellationToken cancellationToken = default) =>
        RestoreWithinSerializableTransaction(key, cancellationToken);

    protected override Task<bool> CanRestore(Guid key, CancellationToken cancellationToken) =>
        CanChangeCurrentDraft(key, true, cancellationToken);

    protected override ReleaseCredit Build(ReleaseCreditDraft draft) =>
        new(draft.PersonName.Trim(), draft.Position.Trim(), draft.Scope);

    protected override void Stamp(ReleaseCredit entity, ReleaseCreditDraft draft)
    {
        Database.Entry(entity).Property<Guid>("ReleaseId").CurrentValue = draft.ReleaseId;
        Database.Entry(entity).Property<long>("ReleaseVersion").CurrentValue = draft.ReleaseVersion;
        Database.Entry(entity).Property<Guid>("OwnerId").CurrentValue = draft.OwnerId;
        Database.Entry(entity).Property<string>("OwnerScope").CurrentValue = draft.Scope.ToString();
        Database.Entry(entity).Property<Guid?>("AccountId").CurrentValue = draft.AccountId;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        ReleaseCreditDraft draft,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(draft.PersonName)
            || draft.PersonName.Length > ReleaseCredit.MaxPersonNameLength
            || string.IsNullOrWhiteSpace(draft.Position)
            || draft.Position.Length > ReleaseCredit.MaxPositionLength
            || draft.AccountId == Guid.Empty
            || !Enum.IsDefined(draft.Scope))
        {
            return Some(FanSubRejections.InvalidCredit);
        }

        var chain = await ActiveLatest(FanSub.Releases)
            .OfKey(draft.ReleaseId)
            .Join(
                ActiveLatest(FanSub.WorkUnits),
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (release, unit) => new
                {
                    ReleaseVersion = EF.Property<long>(release, VersionedColumns.Version),
                    release.Status,
                    ReleaseId = EF.Property<Guid>(release, VersionedColumns.Key),
                    Unit = unit,
                    UnitId = EF.Property<Guid>(unit, VersionedColumns.Key)
                })
            .Join(
                ActiveLatest(FanSub.Works),
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new
                {
                    row.ReleaseVersion,
                    row.Status,
                    row.ReleaseId,
                    row.UnitId,
                    Work = work,
                    WorkId = EF.Property<Guid>(work, VersionedColumns.Key),
                    IntellectualPropertyId = EF.Property<Guid>(work, "IntellectualPropertyId")
                })
            .Join(
                ActiveLatest(FanSub.IntellectualProperties),
                row => row.IntellectualPropertyId,
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, _) => row)
            .SingleOrDefaultAsync(cancellationToken);
        if (chain is null)
        {
            return Some(FanSubRejections.UnknownRelease);
        }
        if (chain.ReleaseVersion != draft.ReleaseVersion || chain.Status != ReleaseStatus.Draft)
        {
            return Some(FanSubRejections.ReleaseFrozen);
        }
        if (await HasReleaseSubmission(draft.ReleaseId, draft.ReleaseVersion, cancellationToken))
        {
            return Some(FanSubRejections.ReleaseVersionSubmitted);
        }

        var expectedOwner = draft.Scope switch
        {
            ReleaseCreditScope.IntellectualProperty => chain.IntellectualPropertyId,
            ReleaseCreditScope.Work => chain.WorkId,
            ReleaseCreditScope.WorkUnit => chain.UnitId,
            ReleaseCreditScope.Release => chain.ReleaseId,
            _ => Guid.Empty
        };
        return Reject(draft.OwnerId != expectedOwner, FanSubRejections.UnknownReference);
    }

    private async Task<bool> CanChangeCurrentDraft(
        Guid key,
        bool includeDeleted,
        CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted(includeDeleted);
        var state = includeDeleted ? DeletionState.Deleted : DeletionState.Active;
        var item = await FanSub.InDeletionState(FanSub.ReleaseCredits, state)
            .LatestOf(FanSub.ReleaseCredits)
            .OfKey(key)
            .Select(row => new
            {
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
            })
            .SingleOrDefaultAsync(cancellationToken);
        return item is not null
               && await IsCurrentDraftReleaseVersion(item.ReleaseId, item.ReleaseVersion, cancellationToken)
               && !await HasReleaseSubmission(item.ReleaseId, item.ReleaseVersion, cancellationToken);
    }
}

public sealed class FanSubTeamCommands(IFanSubContext context, IModuleFiles files)
    : FanSubCommands<FanSubTeam, FanSubTeamDraft>(context)
{
    private static ImmutableArray<FanSubTeamMemberStatus>? NormalizeMemberStatuses(
        ImmutableArray<string> members,
        ImmutableArray<FanSubTeamMemberStatus>? statuses)
    {
        if (statuses is null || statuses.Value.IsDefaultOrEmpty || statuses.Value.Length != members.Length)
        {
            return members.IsDefaultOrEmpty
                ? null
                : ImmutableArray.CreateRange(members, _ => FanSubTeamMemberStatus.Active);
        }
        return statuses.Value;
    }

    public override Task<HardDeleteResult> HardDelete(Guid key, CancellationToken cancellationToken = default) =>
        HardDeleteWithinSerializableTransaction(key, cancellationToken, files, FanSubFileTypes.TeamLogos);

    protected override FanSubTeam Build(FanSubTeamDraft draft) =>
        new(
            draft.FullName.Trim(),
            draft.ShortCode.Trim(),
            draft.Members.Select(member => member.Trim()).ToImmutableArray(),
            draft.Description.Trim(),
            NormalizeMemberStatuses(draft.Members, draft.MemberStatuses));

    protected override void Stamp(FanSubTeam entity, FanSubTeamDraft draft)
    {
        Database.Entry(entity).Property<string?>("WebsiteUrl").CurrentValue =
            NormalizeWebsiteUrl(draft.WebsiteUrl).ToNullable();
        Database.Entry(entity).Property<Guid?>("LogoId").CurrentValue =
            draft.LogoId.ToNullable();
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        FanSubTeamDraft draft,
        CancellationToken cancellationToken)
    {
        var fullName = draft.FullName.Trim();
        var shortCode = draft.ShortCode.Trim();
        var description = draft.Description.Trim();
        var members = draft.Members;
        var websiteUrl = draft.WebsiteUrl.Map(value => value.Trim());

        if (string.IsNullOrWhiteSpace(fullName)
            || fullName.Length > FanSubTeam.MaxFullNameLength
            || !IsValidShortCode(shortCode)
            || string.IsNullOrWhiteSpace(description)
            || description.Length > FanSubTeam.MaxDescriptionLength
            || members.IsDefault
            || members.Length > FanSubTeam.MaxMembers
            || (draft.MemberStatuses is not null
                && draft.MemberStatuses.Value.Length != members.Length)
            || members.Any(member =>
                string.IsNullOrWhiteSpace(member)
                || member.Trim().Length > FanSubTeam.MaxMemberNameLength)
            || members.Select(member => member.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                != members.Length
            || !IsValidWebsiteUrl(websiteUrl))
        {
            return Some(FanSubRejections.InvalidTeamProfile);
        }

        var logoIsAvailable = await draft.LogoId.Match(
            () => Task.FromResult(true),
            logoId => files.Exists(FanSubFileTypes.TeamLogos, logoId, cancellationToken));
        if (!logoIsAvailable)
        {
            return Some(FanSubRejections.UnknownTeamLogo);
        }

        return None;
    }

    protected override Task Saved(
        VersionedKey<Guid> id,
        FanSubTeamDraft draft,
        CancellationToken cancellationToken) =>
        draft.LogoId.Match(
            () => Task.CompletedTask,
            async logoId =>
            {
                await files.Attach(FanSubFileTypes.TeamLogos, id.Key, [logoId], cancellationToken);
                if ((await files.GetScoped(FanSubFileTypes.TeamLogos, id.Key, logoId, cancellationToken)).IsNone())
                {
                    throw new InvalidOperationException("The selected team logo is not available in this team's file scope.");
                }
            });

    private static bool IsValidShortCode(string shortCode) =>
        shortCode.Length <= FanSubTeam.MaxShortCodeLength
        && shortCode.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    private static bool IsValidWebsiteUrl(Option<string> websiteUrl) =>
        websiteUrl.Match(
            () => true,
            value => value.Length == 0
                     || value.Length <= FanSubTeam.MaxWebsiteUrlLength
                     && Uri.TryCreate(value, UriKind.Absolute, out var uri)
                     && uri.Scheme is "http" or "https");

    private static Option<string> NormalizeWebsiteUrl(Option<string> websiteUrl) =>
        websiteUrl.Match(
            () => None,
            value => string.IsNullOrWhiteSpace(value) ? None : Some(value.Trim()));

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted();
        return await FanSub.ReleaseTeamMemberships.AnyAsync(
                   membership => EF.Property<Guid>(membership, "TeamId") == key,
                   cancellationToken)
               || await FanSub.WorkTeamAssignments.AnyAsync(
                   assignment => EF.Property<Guid>(assignment, "TeamId") == key,
                   cancellationToken)
               || await FanSub.FanSubTeamRegistrationRequests.AnyAsync(
                   request => EF.Property<Guid>(request, "TeamId") == key,
                   cancellationToken);
    }
}

public sealed class ReleaseTeamMembershipCommands(IFanSubContext context)
    : FanSubCommands<ReleaseTeamMembership, ReleaseTeamMembershipDraft>(context)
{
    public override Task<VersionedSaveResult> Create(
        ReleaseTeamMembershipDraft draft,
        CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(draft, cancellationToken);

    protected override Task<bool> CanDelete(Guid key, CancellationToken cancellationToken) =>
        CanChangeCurrentDraft(key, false, cancellationToken);

    public override Task<bool> Restore(Guid key, CancellationToken cancellationToken = default) =>
        RestoreWithinSerializableTransaction(key, cancellationToken);

    protected override Task<bool> CanRestore(Guid key, CancellationToken cancellationToken) =>
        CanChangeCurrentDraft(key, true, cancellationToken);

    public async Task<VersionedSaveResult> DeleteExact(
        Guid key,
        long expectedVersion,
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        using (FanSub.SoftDelete.IncludeDeleted())
        {
            var membership = await FanSub.ReleaseTeamMemberships
                .LatestOf(FanSub.ReleaseTeamMemberships)
                .OfKey(key)
                .Select(row => new
                {
                    Version = EF.Property<long>(row, VersionedColumns.Version),
                    ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (membership is null
                || membership.ReleaseId != releaseId
                || membership.ReleaseVersion != releaseVersion)
            {
                return new VersionedSaveResult.NotFound();
            }
            if (membership.Version != expectedVersion)
            {
                return new VersionedSaveResult.VersionConflict();
            }
        }

        if (!await IsCurrentDraftReleaseVersion(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseFrozen);
        }
        if (await HasReleaseSubmission(releaseId, releaseVersion, cancellationToken))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseVersionSubmitted);
        }

        if (!await base.Delete(key, cancellationToken))
        {
            return new VersionedSaveResult.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(key, expectedVersion));
    }

    protected override ReleaseTeamMembership Build(ReleaseTeamMembershipDraft draft) => new();

    protected override void Stamp(ReleaseTeamMembership entity, ReleaseTeamMembershipDraft draft)
    {
        Database.Entry(entity).Property<Guid>("ReleaseId").CurrentValue = draft.ReleaseId;
        Database.Entry(entity).Property<long>("ReleaseVersion").CurrentValue = draft.ReleaseVersion;
        Database.Entry(entity).Property<Guid>("TeamId").CurrentValue = draft.TeamId;
        Database.Entry(entity).Property<long>("TeamVersion").CurrentValue = draft.TeamVersion;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        ReleaseTeamMembershipDraft draft,
        CancellationToken cancellationToken)
    {
        var release = await ActiveLatest(FanSub.Releases)
            .OfKey(draft.ReleaseId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (release is null)
        {
            return Some(FanSubRejections.UnknownRelease);
        }
        if (release.Version != draft.ReleaseVersion || release.Status != ReleaseStatus.Draft)
        {
            return Some(FanSubRejections.ReleaseFrozen);
        }
        if (await HasReleaseSubmission(draft.ReleaseId, draft.ReleaseVersion, cancellationToken))
        {
            return Some(FanSubRejections.ReleaseVersionSubmitted);
        }

        var teamVersion = await ActiveLatest(FanSub.FanSubTeams)
            .OfKey(draft.TeamId)
            .Select(team => Some(EF.Property<long>(team, VersionedColumns.Version)))
            .SingleOrDefaultAsync(cancellationToken);
        if (!teamVersion.Match(() => false, version => version == draft.TeamVersion))
        {
            return Some(FanSubRejections.UnknownReference);
        }

        using (FanSub.SoftDelete.IncludeDeleted())
        {
            var existing = await FanSub.ReleaseTeamMemberships
                .LatestOf(FanSub.ReleaseTeamMemberships)
                .OfKey(key)
                .Select(membership => new
                {
                    ReleaseId = EF.Property<Guid>(membership, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(membership, "ReleaseVersion"),
                    TeamId = EF.Property<Guid>(membership, "TeamId"),
                    TeamVersion = EF.Property<long>(membership, "TeamVersion")
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (existing is not null
                && (existing.ReleaseId != draft.ReleaseId
                    || existing.ReleaseVersion != draft.ReleaseVersion
                    || existing.TeamId != draft.TeamId
                    || existing.TeamVersion != draft.TeamVersion))
            {
                return Some(FanSubRejections.InvalidTeamMembership);
            }
        }

        var duplicate = await ActiveLatest(FanSub.ReleaseTeamMemberships).AnyAsync(
            membership => EF.Property<Guid>(membership, "ReleaseId") == draft.ReleaseId
                         && EF.Property<long>(membership, "ReleaseVersion") == draft.ReleaseVersion
                         && EF.Property<Guid>(membership, "TeamId") == draft.TeamId
                         && EF.Property<Guid>(membership, VersionedColumns.Key) != key,
            cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateTeamMembership);
    }

    private async Task<bool> CanChangeCurrentDraft(
        Guid key,
        bool includeDeleted,
        CancellationToken cancellationToken)
    {
        using var scope = FanSub.SoftDelete.IncludeDeleted(includeDeleted);
        var state = includeDeleted ? DeletionState.Deleted : DeletionState.Active;
        var membership = await FanSub.InDeletionState(FanSub.ReleaseTeamMemberships, state)
            .LatestOf(FanSub.ReleaseTeamMemberships)
            .OfKey(key)
            .Select(row => new
            {
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion")
            })
            .SingleOrDefaultAsync(cancellationToken);
        return membership is not null
               && await IsCurrentDraftReleaseVersion(
                   membership.ReleaseId,
                   membership.ReleaseVersion,
                   cancellationToken)
               && !await HasReleaseSubmission(
                   membership.ReleaseId,
                   membership.ReleaseVersion,
                   cancellationToken);
    }
}
