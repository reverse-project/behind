using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class WorkTeamAssignmentCommands(IFanSubContext context)
    : FanSubCommands<WorkTeamAssignment, WorkTeamAssignmentDraft>(context), IFanSubWorkTeamAssignmentCommands
{
    public async Task<VersionedSaveResult> Assign(
        Guid workId,
        Guid teamId,
        long expectedTeamVersion,
        CancellationToken cancellationToken = default)
    {
        if (workId == Guid.Empty || teamId == Guid.Empty || expectedTeamVersion < 1)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidWorkTeamAssignment);
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var workExists = await ActiveLatest(FanSub.Works)
            .OfKey(workId)
            .Join(
                ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, _) => work)
            .AnyAsync(cancellationToken);
        var currentTeamVersion = await ActiveLatest(FanSub.FanSubTeams)
            .OfKey(teamId)
            .Select(team => EF.Property<long>(team, VersionedColumns.Version))
            .SingleOrDefaultAsync(cancellationToken);

        if (!workExists || currentTeamVersion < 1)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (currentTeamVersion != expectedTeamVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        var result = await base.Create(
            new WorkTeamAssignmentDraft(workId, teamId, expectedTeamVersion),
            cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task<VersionedSaveResult> Remove(
        Guid workId,
        Guid assignmentId,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        if (workId == Guid.Empty || assignmentId == Guid.Empty || expectedVersion < 1)
        {
            return new VersionedSaveResult.NotFound();
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var current = await ActiveLatest(FanSub.WorkTeamAssignments)
            .OfKey(assignmentId)
            .Select(assignment => new
            {
                Version = EF.Property<long>(assignment, VersionedColumns.Version),
                WorkId = EF.Property<Guid>(assignment, "WorkId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (current is null || current.WorkId != workId)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (current.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        if (!await base.Delete(assignmentId, cancellationToken))
        {
            return new VersionedSaveResult.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return new VersionedSaveResult.Saved(new VersionedKey<Guid>(assignmentId, expectedVersion));
    }

    protected override WorkTeamAssignment Build(WorkTeamAssignmentDraft draft) => new();

    protected override void Stamp(WorkTeamAssignment entity, WorkTeamAssignmentDraft draft)
    {
        Database.Entry(entity).Property<Guid>("WorkId").CurrentValue = draft.WorkId;
        Database.Entry(entity).Property<Guid>("TeamId").CurrentValue = draft.TeamId;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        WorkTeamAssignmentDraft draft,
        CancellationToken cancellationToken)
    {
        if (draft.WorkId == Guid.Empty || draft.TeamId == Guid.Empty || draft.TeamVersion < 1)
        {
            return Some(FanSubRejections.InvalidWorkTeamAssignment);
        }

        var workExists = await ActiveLatest(FanSub.Works)
            .OfKey(draft.WorkId)
            .Join(
                ActiveLatest(FanSub.IntellectualProperties),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, _) => work)
            .AnyAsync(cancellationToken);
        if (!workExists)
        {
            return Some(FanSubRejections.UnknownReference);
        }

        var currentTeamVersion = await ActiveLatest(FanSub.FanSubTeams)
            .OfKey(draft.TeamId)
            .Select(team => EF.Property<long>(team, VersionedColumns.Version))
            .SingleOrDefaultAsync(cancellationToken);
        if (currentTeamVersion != draft.TeamVersion)
        {
            return Some(FanSubRejections.UnknownTeamProfileVersion);
        }

        var duplicate = await ActiveLatest(FanSub.WorkTeamAssignments).AnyAsync(
            assignment => EF.Property<Guid>(assignment, "WorkId") == draft.WorkId
                          && EF.Property<Guid>(assignment, "TeamId") == draft.TeamId
                          && EF.Property<Guid>(assignment, VersionedColumns.Key) != key,
            cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateWorkTeamAssignment);
    }
}
