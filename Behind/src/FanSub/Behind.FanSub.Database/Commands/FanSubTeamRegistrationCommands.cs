using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class FanSubTeamRegistrationCommands(
    IFanSubContext context,
    IVersionedCommands<FanSubTeamDraft> teams,
    TimeProvider timeProvider,
    IModuleNotifications notifications)
    : FanSubCommands<FanSubTeamRegistrationRequest, FanSubTeamRegistrationRequestDraft>(context),
        IFanSubTeamRegistrationCommands
{
    public async Task<FanSubTeamRegistrationSubmissionResult> Submit(
        FanSubTeamDraft team,
        Guid submitterId,
        CancellationToken cancellationToken = default)
    {
        if (submitterId == Guid.Empty)
        {
            return new FanSubTeamRegistrationSubmissionResult.Rejected(
                FanSubRejections.InvalidRegistrationAccount);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        const string savepoint = "fansub_team_registration_submit";
        await transaction.CreateSavepointAsync(savepoint, cancellationToken);
        var trackedBefore = Database.ChangeTracker.Entries()
            .Select(entry => entry.Entity)
            .ToHashSet(ReferenceEqualityComparer.Instance);

        async Task RollbackAndDetachAsync()
        {
            await transaction.RollbackToSavepointAsync(savepoint, cancellationToken);
            foreach (var entry in Database.ChangeTracker.Entries()
                         .Where(entry => !trackedBefore.Contains(entry.Entity)).ToArray())
            {
                entry.State = EntityState.Detached;
            }
        }

        try
        {
            var teamResult = await teams.Create(team, cancellationToken);
            if (teamResult is not VersionedSaveResult.Saved savedTeam)
            {
                FanSubTeamRegistrationSubmissionResult failure = teamResult switch
                {
                    VersionedSaveResult.Rejected rejected =>
                        new FanSubTeamRegistrationSubmissionResult.Rejected(rejected.Reason),
                    VersionedSaveResult.VersionConflict => new FanSubTeamRegistrationSubmissionResult.Conflict(),
                    _ => throw new InvalidOperationException("Creating a team profile returned an unsupported result.")
                };
                await RollbackAndDetachAsync();
                return failure;
            }

            var requestResult = await base.Create(
                new FanSubTeamRegistrationRequestDraft(
                    savedTeam.Id.Key,
                    savedTeam.Id.Version,
                    submitterId,
                    FanSubTeamRegistrationStatus.Pending,
                    None,
                    None,
                    None),
                cancellationToken);

            if (requestResult is not VersionedSaveResult.Saved savedRequest)
            {
                FanSubTeamRegistrationSubmissionResult failure = requestResult switch
                {
                    VersionedSaveResult.Rejected rejected =>
                        new FanSubTeamRegistrationSubmissionResult.Rejected(rejected.Reason),
                    VersionedSaveResult.VersionConflict => new FanSubTeamRegistrationSubmissionResult.Conflict(),
                    _ => throw new InvalidOperationException("Creating a registration request returned an unsupported result.")
                };
                await RollbackAndDetachAsync();
                return failure;
            }

            await transaction.ReleaseSavepointAsync(savepoint, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return new FanSubTeamRegistrationSubmissionResult.Submitted(savedTeam.Id, savedRequest.Id);
        }
        catch
        {
            await RollbackAndDetachAsync();
            throw;
        }
    }

    public async Task<VersionedSaveResult> Review(
        Guid requestId,
        long expectedVersion,
        Guid reviewerId,
        FanSubTeamRegistrationStatus decision,
        Option<string> note,
        CancellationToken cancellationToken = default)
    {
        var request = await ActiveLatest(FanSub.FanSubTeamRegistrationRequests)
            .OfKey(requestId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                TeamId = EF.Property<Guid>(row, "TeamId"),
                TeamVersion = EF.Property<long>(row, "TeamVersion"),
                row.SubmittedBy,
                row.Status
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (request is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (request.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        if (request.Status != FanSubTeamRegistrationStatus.Pending)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.RegistrationAlreadyReviewed);
        }

        if (reviewerId == Guid.Empty
            || decision is not (FanSubTeamRegistrationStatus.Approved or FanSubTeamRegistrationStatus.Rejected))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidRegistrationDecision);
        }

        var normalizedNote = note.Match(
            () => None,
            value => string.IsNullOrWhiteSpace(value) ? None : Some(value.Trim()));
        if (normalizedNote.Match(
                () => false,
                value => value.Length > FanSubTeamRegistrationRequest.MaxDecisionNoteLength))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidRegistrationDecision);
        }

        return await base.Update(
            requestId,
            expectedVersion,
            new FanSubTeamRegistrationRequestDraft(
                request.TeamId,
                request.TeamVersion,
                request.SubmittedBy,
                decision,
                Some(reviewerId),
                Some(timeProvider.GetUtcNow()),
                normalizedNote),
            cancellationToken);
    }

    public async Task<VersionedSaveResult> RequestCurrentProfileReview(
        Guid requestId,
        long expectedVersion,
        Guid submitterId,
        CancellationToken cancellationToken = default)
    {
        if (submitterId == Guid.Empty)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidRegistrationAccount);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var request = await ActiveLatest(FanSub.FanSubTeamRegistrationRequests)
            .OfKey(requestId)
            .Select(row => new
            {
                Version = EF.Property<long>(row, VersionedColumns.Version),
                TeamId = EF.Property<Guid>(row, "TeamId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        if (request.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        var currentVersion = await ActiveLatest(FanSub.FanSubTeams)
            .OfKey(request.TeamId)
            .Select(team => (long?)EF.Property<long>(team, VersionedColumns.Version))
            .SingleOrDefaultAsync(cancellationToken);
        if (currentVersion is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        var result = await base.Create(
            new FanSubTeamRegistrationRequestDraft(
                request.TeamId, currentVersion.Value, submitterId,
                FanSubTeamRegistrationStatus.Pending, None, None, None),
            cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    protected override FanSubTeamRegistrationRequest Build(FanSubTeamRegistrationRequestDraft draft) =>
        new(draft.SubmittedBy, draft.Status);

    protected override async Task Saved(
        VersionedKey<Guid> id,
        FanSubTeamRegistrationRequestDraft draft,
        CancellationToken cancellationToken)
    {
        var pending = draft.Status == FanSubTeamRegistrationStatus.Pending;
        var title = draft.Status switch
        {
            FanSubTeamRegistrationStatus.Pending => "fansub.notifications.registrationPending",
            FanSubTeamRegistrationStatus.Approved => "fansub.notifications.registrationApproved",
            FanSubTeamRegistrationStatus.Rejected => "fansub.notifications.registrationRejected",
            _ => throw new InvalidOperationException("Unknown team registration status.")
        };
        await notifications.Raise(new ModuleNotification(
            FanSubModuleNames.Key,
            $"registration:{id.Key}:{id.Version}",
            title,
            pending ? "#/manage/fansub/team-registration-requests" : "#/fansub/register-team",
            pending ? None : Some(draft.SubmittedBy),
            pending ? Some(FanSubModuleNames.TeamRegistrationModerationGrant) : None), cancellationToken);
    }

    protected override void Stamp(
        FanSubTeamRegistrationRequest entity,
        FanSubTeamRegistrationRequestDraft draft)
    {
        Database.Entry(entity).Property<Guid>("TeamId").CurrentValue = draft.TeamId;
        Database.Entry(entity).Property<long>("TeamVersion").CurrentValue = draft.TeamVersion;
        Database.Entry(entity).Property<Guid?>("ReviewedBy").CurrentValue =
            draft.ReviewedBy.ToNullable();
        Database.Entry(entity).Property<DateTimeOffset?>("ReviewedAt").CurrentValue =
            draft.ReviewedAt.ToNullable();
        Database.Entry(entity).Property<string?>("DecisionNote").CurrentValue =
            draft.DecisionNote.ToNullable();
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        FanSubTeamRegistrationRequestDraft draft,
        CancellationToken cancellationToken)
    {
        if (draft.TeamId == Guid.Empty
            || draft.TeamVersion < 1
            || draft.SubmittedBy == Guid.Empty
            || !Enum.IsDefined(draft.Status)
            || draft.Status == FanSubTeamRegistrationStatus.Pending
                && (!draft.ReviewedBy.IsNone() || !draft.ReviewedAt.IsNone() || !draft.DecisionNote.IsNone())
            || draft.Status != FanSubTeamRegistrationStatus.Pending
                && (draft.ReviewedBy.Match(() => true, reviewerId => reviewerId == Guid.Empty)
                    || draft.ReviewedAt.IsNone()
                    || draft.DecisionNote.Match(
                        () => false,
                        value => value.Length > FanSubTeamRegistrationRequest.MaxDecisionNoteLength)))
        {
            return Some(FanSubRejections.InvalidRegistrationRequest);
        }

        using var deletedProfiles = FanSub.SoftDelete.IncludeDeleted();
        var teamExists = await FanSub.FanSubTeams
            .AnyAsync(
                team => EF.Property<Guid>(team, VersionedColumns.Key) == draft.TeamId
                        && EF.Property<long>(team, VersionedColumns.Version) == draft.TeamVersion,
                cancellationToken);
        if (!teamExists)
        {
            return Some(FanSubRejections.UnknownTeamProfileVersion);
        }

        var duplicate = await ActiveLatest(FanSub.FanSubTeamRegistrationRequests)
            .AnyAsync(
                request => EF.Property<Guid>(request, "TeamId") == draft.TeamId
                           && EF.Property<long>(request, "TeamVersion") == draft.TeamVersion
                           && EF.Property<Guid>(request, VersionedColumns.Key) != key,
                cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateRegistrationRequest);
    }
}
