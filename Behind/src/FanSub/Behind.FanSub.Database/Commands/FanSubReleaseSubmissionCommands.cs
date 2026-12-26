using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class FanSubReleaseSubmissionCommands(
    IFanSubContext context, TimeProvider timeProvider, IModuleNotifications notifications)
    : FanSubCommands<FanSubReleaseSubmission, FanSubReleaseSubmissionDraft>(context),
        IFanSubReleaseSubmissionCommands
{
    public async Task<VersionedSaveResult> Submit(
        Guid releaseId,
        long releaseVersion,
        Guid submitterTeamId,
        Guid submitterId,
        CancellationToken cancellationToken = default)
    {
        if (submitterId == Guid.Empty)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseSubmission);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);

        // Pair these reads with draft mutations so serializable transactions cannot submit
        // a version concurrently with a change to its contents.
        var allPages = FanSub.ReleasePages.IgnoreQueryFilters(
            [ContentRestrictionExtensions.FilterName, ContentLocaleExtensions.FilterName]);
        var allDeliveries = FanSub.ReleaseDeliveryItems.IgnoreQueryFilters(
            [ContentRestrictionExtensions.FilterName, ContentLocaleExtensions.FilterName]);
        await ActiveLatest(allPages).CountAsync(
            page => EF.Property<Guid>(page, "ReleaseId") == releaseId
                    && EF.Property<long>(page, "ReleaseVersion") == releaseVersion, cancellationToken);
        await ActiveLatest(allDeliveries).CountAsync(
            item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                    && EF.Property<long>(item, "ReleaseVersion") == releaseVersion, cancellationToken);

        var result = await base.Create(
            new FanSubReleaseSubmissionDraft(
                releaseId,
                releaseVersion,
                submitterTeamId,
                submitterId,
                FanSubReleaseSubmissionStatus.Pending,
                None,
                None,
                None),
            cancellationToken);

        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task<VersionedSaveResult> Review(
        Guid submissionId,
        long expectedVersion,
        Guid reviewerId,
        FanSubReleaseSubmissionStatus decision,
        Option<string> note,
        CancellationToken cancellationToken = default)
    {
        var submission = await ActiveLatest(FanSub.FanSubReleaseSubmissions)
            .OfKey(submissionId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                ReleaseId = EF.Property<Guid>(row, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(row, "ReleaseVersion"),
                SubmitterTeamId = EF.Property<Guid>(row, "SubmitterTeamId"),
                row.SubmittedBy,
                row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (submission is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (submission.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }
        if (submission.Status != FanSubReleaseSubmissionStatus.Pending)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.ReleaseSubmissionAlreadyReviewed);
        }

        if (reviewerId == Guid.Empty
            || decision is not (FanSubReleaseSubmissionStatus.ChangesRequested
                or FanSubReleaseSubmissionStatus.Approved
                or FanSubReleaseSubmissionStatus.Rejected))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseSubmissionDecision);
        }

        var normalizedNote = note.Match(
            () => (Option<string>)None,
            value => string.IsNullOrWhiteSpace(value) ? None : Some(value.Trim()));
        if (normalizedNote.Match(
                () => false,
                value => value.Length > FanSubReleaseSubmission.MaxDecisionNoteLength))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleaseSubmissionDecision);
        }

        return await base.Update(
            submissionId,
            expectedVersion,
            new FanSubReleaseSubmissionDraft(
                submission.ReleaseId,
                submission.ReleaseVersion,
                submission.SubmitterTeamId,
                submission.SubmittedBy,
                decision,
                Some(reviewerId),
                Some(timeProvider.GetUtcNow()),
                normalizedNote),
            cancellationToken);
    }

    protected override FanSubReleaseSubmission Build(FanSubReleaseSubmissionDraft draft) =>
        new(draft.SubmittedBy, draft.Status);

    protected override async Task Saved(
        VersionedKey<Guid> id, FanSubReleaseSubmissionDraft draft, CancellationToken cancellationToken)
    {
        var pending = draft.Status == FanSubReleaseSubmissionStatus.Pending;
        var title = draft.Status switch
        {
            FanSubReleaseSubmissionStatus.Pending => "fansub.notifications.releasePending",
            FanSubReleaseSubmissionStatus.Approved => "fansub.notifications.releaseApproved",
            FanSubReleaseSubmissionStatus.ChangesRequested => "fansub.notifications.releaseChangesRequested",
            FanSubReleaseSubmissionStatus.Rejected => "fansub.notifications.releaseRejected",
            _ => throw new InvalidOperationException("Unknown release submission status.")
        };
        var unitId = await ActiveLatest(FanSub.Releases).OfKey(draft.ReleaseId)
            .Select(release => EF.Property<Guid>(release, "WorkUnitId"))
            .SingleAsync(cancellationToken);
        await notifications.Raise(new ModuleNotification(
            FanSubModuleNames.Key, $"release-submission:{id.Key}:{id.Version}", title,
            pending ? "#/manage/fansub/release-submissions" : $"#/manage/fansub/releases/unit/{unitId}",
            pending ? None : Some(draft.SubmittedBy),
            pending ? Some(FanSubModuleNames.ReleaseSubmissionModerationGrant)
                : Some(FanSubModuleNames.TranslationWriteGrant)), cancellationToken);
    }

    protected override void Stamp(
        FanSubReleaseSubmission entity,
        FanSubReleaseSubmissionDraft draft)
    {
        Database.Entry(entity).Property<Guid>("ReleaseId").CurrentValue = draft.ReleaseId;
        Database.Entry(entity).Property<long>("ReleaseVersion").CurrentValue = draft.ReleaseVersion;
        Database.Entry(entity).Property<Guid>("SubmitterTeamId").CurrentValue = draft.SubmitterTeamId;
        Database.Entry(entity).Property<Guid?>("ReviewedBy").CurrentValue =
            draft.ReviewedBy.ToNullable();
        Database.Entry(entity).Property<DateTimeOffset?>("ReviewedAt").CurrentValue =
            draft.ReviewedAt.ToNullable();
        Database.Entry(entity).Property<string?>("DecisionNote").CurrentValue =
            draft.DecisionNote.ToNullable();
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        FanSubReleaseSubmissionDraft draft,
        CancellationToken cancellationToken)
    {
        if (draft.ReleaseId == Guid.Empty
            || draft.ReleaseVersion < 1
            || draft.SubmitterTeamId == Guid.Empty
            || draft.SubmittedBy == Guid.Empty
            || !Enum.IsDefined(draft.Status)
            || draft.Status == FanSubReleaseSubmissionStatus.Pending
                && (!draft.ReviewedBy.IsNone() || !draft.ReviewedAt.IsNone() || !draft.DecisionNote.IsNone())
            || draft.Status != FanSubReleaseSubmissionStatus.Pending
                && (draft.ReviewedBy.Match(() => true, reviewerId => reviewerId == Guid.Empty)
                    || draft.ReviewedAt.IsNone()
                    || draft.DecisionNote.Match(
                        () => false,
                        note => note.Length > FanSubReleaseSubmission.MaxDecisionNoteLength)))
        {
            return Some(FanSubRejections.InvalidReleaseSubmission);
        }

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
            return Some(FanSubRejections.ReleaseSubmissionStale);
        }

        var participant = await ActiveLatest(FanSub.ReleaseTeamMemberships)
            .Where(
                membership => EF.Property<Guid>(membership, "ReleaseId") == draft.ReleaseId
                              && EF.Property<long>(membership, "ReleaseVersion") == draft.ReleaseVersion
                              && EF.Property<Guid>(membership, "TeamId") == draft.SubmitterTeamId)
            .Select(membership => new
            {
                TeamVersion = EF.Property<long>(membership, "TeamVersion")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (participant is null
            || !await IsActive(FanSub.FanSubTeams, draft.SubmitterTeamId, cancellationToken))
        {
            return Some(FanSubRejections.UnknownSubmitterTeam);
        }

        if (draft.Status is FanSubReleaseSubmissionStatus.Pending or FanSubReleaseSubmissionStatus.Approved
            && !await FanSubRegistrationEligibility.IsEligibleToSubmit(
                FanSub,
                draft.SubmitterTeamId,
                participant.TeamVersion,
                cancellationToken))
        {
            return Some(FanSubRejections.TeamNotEligibleForSubmission);
        }

        var duplicate = await ActiveLatest(FanSub.FanSubReleaseSubmissions)
            .AnyAsync(
                submission => EF.Property<Guid>(submission, "ReleaseId") == draft.ReleaseId
                              && EF.Property<long>(submission, "ReleaseVersion") == draft.ReleaseVersion
                              && EF.Property<Guid>(submission, VersionedColumns.Key) != key,
                cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateReleaseSubmission);
    }

}

internal static class FanSubRegistrationEligibility
{
    public static async Task<bool> IsEligibleToSubmit(
        IFanSubContext context,
        Guid teamId,
        long teamVersion,
        CancellationToken cancellationToken)
    {
        var registrations = context.InDeletionState(context.FanSubTeamRegistrationRequests, DeletionState.Active)
            .LatestOf(context.FanSubTeamRegistrationRequests)
            .Where(request => EF.Property<Guid>(request, "TeamId") == teamId);
        if (!await registrations.AnyAsync(cancellationToken))
        {
            return true;
        }

        return await registrations.AnyAsync(
            request => EF.Property<long>(request, "TeamVersion") == teamVersion
                       && request.Status == FanSubTeamRegistrationStatus.Approved,
            cancellationToken);
    }
}
