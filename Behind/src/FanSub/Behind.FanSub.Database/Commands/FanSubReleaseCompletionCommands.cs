using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class FanSubReleaseCompletionCommands(
    IFanSubContext context,
    IFanSubReleaseSubmissionCommands submissions,
    IFanSubReleaseCommands releases) : IFanSubReleaseCompletionCommands
{
    public Task<bool> CanPublishImmediately(
        Guid releaseId, long releaseVersion, Guid accountId, bool canModerate,
        CancellationToken cancellationToken = default) =>
        canModerate
            ? IsMemberOfParticipatingTeam(releaseId, releaseVersion, accountId, cancellationToken)
            : Task.FromResult(false);

    public async Task<(VersionedSaveResult Result, bool Published)> Complete(
        Guid releaseId, long releaseVersion, Guid teamId, Guid accountId, bool canModerate,
        int maximumPageBytes, long maximumArchiveBytes, CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        if (!transaction.OwnsTransaction)
        {
            throw new InvalidOperationException("Release completion requires its own transaction.");
        }
        var publish = canModerate && await IsMemberOfParticipatingTeam(
            releaseId, releaseVersion, accountId, cancellationToken);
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

    private async Task<bool> IsMemberOfParticipatingTeam(
        Guid releaseId, long releaseVersion, Guid accountId, CancellationToken cancellationToken)
    {
        var memberships = context.ReleaseTeamMemberships.IgnoreQueryFilters();
        var teams = context.FanSubTeams.IgnoreQueryFilters();
        var links = context.FanSubTeamMemberAccountLinks.IgnoreQueryFilters();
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
            var currentVersion = await context.InDeletionState(teams, DeletionState.Active)
                .LatestOf(teams)
                .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == teamId)
                .Select(team => EF.Property<long>(team, VersionedColumns.Version))
                .SingleOrDefaultAsync(cancellationToken);
            if (currentVersion != 0 && await context.InDeletionState(links, DeletionState.Active)
                    .LatestOf(links)
                    .AnyAsync(link => EF.Property<Guid>(link, "TeamId") == teamId
                                      && EF.Property<long>(link, "TeamVersion") == currentVersion
                                      && EF.Property<Guid>(link, "AccountId") == accountId
                                      && (link.Status == FanSubTeamMemberAccountLinkStatus.Approved
                                          || link.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending),
                        cancellationToken))
            {
                return true;
            }
        }
        return false;
    }
}
