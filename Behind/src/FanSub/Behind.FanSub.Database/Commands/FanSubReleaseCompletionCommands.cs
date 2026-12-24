using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class FanSubReleaseCompletionCommands(
    IFanSubContext context,
    IFanSubReleaseSubmissionCommands submissions,
    IFanSubReleaseCommands releases) : IFanSubReleaseCompletionCommands
{
    public async Task<bool> CanPublishImmediately(
        Guid releaseId, long releaseVersion, Guid accountId, bool canModerate,
        CancellationToken cancellationToken = default)
    {
        if (!canModerate)
        {
            return false;
        }
        return await IsMemberOfParticipatingTeam(
            releaseId, releaseVersion, accountId, cancellationToken);
    }

    public async Task<(VersionedSaveResult Result, bool Published)> Complete(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId, bool canModerate,
        int maximumPageBytes, long maximumArchiveBytes, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        if (!transaction.OwnsTransaction)
        {
            throw new InvalidOperationException("Release completion requires its own transaction.");
        }
        var publish = canModerate
            && await IsMemberOfParticipatingTeam(releaseId, releaseVersion, accountId, cancellationToken);
        var submitted = await submissions.Submit(releaseId, releaseVersion, teamId, accountId, cancellationToken);
        if (submitted is not VersionedSaveResult.Saved saved)
        {
            return (submitted, false);
        }

        if (!publish)
        {
            await transaction.CommitAsync(cancellationToken);
            return (submitted, false);
        }

        var reviewed = await submissions.Review(saved.Id.Key, saved.Id.Version, accountId,
            FanSubReleaseSubmissionStatus.Approved, None, cancellationToken);
        if (reviewed is not VersionedSaveResult.Saved)
        {
            return (reviewed, false);
        }

        var published = await releases.Publish(releaseId, releaseVersion, maximumPageBytes, maximumArchiveBytes,
            cancellationToken);
        if (published is not VersionedSaveResult.Saved)
        {
            return (published, false);
        }

        await transaction.CommitAsync(cancellationToken);
        return (published, true);
    }

    public async Task<VersionedSaveResult> PublishSubmitted(
        Guid releaseId, long releaseVersion, Guid accountId, bool canModerate,
        int maximumPageBytes, long maximumArchiveBytes, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        if (!transaction.OwnsTransaction)
        {
            throw new InvalidOperationException("Release publication requires its own transaction.");
        }

        if (await CanPublishImmediately(releaseId, releaseVersion, accountId, canModerate, cancellationToken))
        {
            var pending = await context.InDeletionState(context.FanSubReleaseSubmissions, DeletionState.Active)
                .LatestOf(context.FanSubReleaseSubmissions)
                .Where(submission => EF.Property<Guid>(submission, "ReleaseId") == releaseId
                                     && EF.Property<long>(submission, "ReleaseVersion") == releaseVersion
                                     && submission.Status == FanSubReleaseSubmissionStatus.Pending)
                .Select(submission => new
                {
                    Id = EF.Property<Guid>(submission, VersionedColumns.Key),
                    Version = EF.Property<long>(submission, VersionedColumns.Version)
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (pending is not null)
            {
                var reviewed = await submissions.Review(pending.Id, pending.Version, accountId,
                    FanSubReleaseSubmissionStatus.Approved, None, cancellationToken);
                if (reviewed is not VersionedSaveResult.Saved)
                {
                    return reviewed;
                }
            }
        }

        var result = await releases.Publish(releaseId, releaseVersion, maximumPageBytes, maximumArchiveBytes,
            cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return result;
    }

    private async Task<bool> IsMemberOfParticipatingTeam(
        Guid releaseId, long releaseVersion, Guid accountId, CancellationToken cancellationToken)
    {
        var memberships = context.ReleaseTeamMemberships.IgnoreQueryFilters();
        var participants = await context.InDeletionState(memberships, DeletionState.Active)
            .LatestOf(memberships)
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == releaseVersion)
            .Select(item => EF.Property<Guid>(item, "TeamId"))
            .Distinct()
            .ToListAsync(cancellationToken);

        if (participants.Count == 0 || accountId == Guid.Empty)
        {
            return false;
        }

        foreach (var teamId in participants)
        {
            var membership = await FanSubCurrentTeamMembership.Find(
                context, teamId, accountId, true, cancellationToken);
            if (membership.GetOrElse(false))
            {
                return true;
            }
        }
        return false;
    }
}
