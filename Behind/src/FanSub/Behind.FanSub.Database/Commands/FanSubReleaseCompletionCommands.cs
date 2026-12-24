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
            if (currentVersion == 0)
            {
                continue;
            }

            var teamLinks = await context.InDeletionState(links, DeletionState.Active)
                .LatestOf(links)
                .Where(link => EF.Property<Guid>(link, "TeamId") == teamId)
                .Select(link => new
                {
                    Id = EF.Property<Guid>(link, VersionedColumns.Key),
                    TeamVersion = EF.Property<long>(link, "TeamVersion"),
                    MemberIndex = EF.Property<int>(link, "MemberIndex"),
                    AccountId = EF.Property<Guid>(link, "AccountId"),
                    link.Status
                })
                .ToListAsync(cancellationToken);
            var candidates = teamLinks.Where(link => link.AccountId == accountId
                && link.TeamVersion <= currentVersion
                && (link.Status is FanSubTeamMemberAccountLinkStatus.Approved
                    or FanSubTeamMemberAccountLinkStatus.RemovalPending)).ToList();
            if (candidates.Any(link => link.TeamVersion == currentVersion))
            {
                return true;
            }

            if (candidates.Count == 0)
            {
                continue;
            }

            var profiles = await teams
                .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == teamId)
                .Select(team => new
                {
                    Version = EF.Property<long>(team, VersionedColumns.Version),
                    team.Members
                })
                .ToListAsync(cancellationToken);
            foreach (var candidate in candidates)
            {
                var original = profiles.SingleOrDefault(profile => profile.Version == candidate.TeamVersion);
                if (original is null || candidate.MemberIndex < 0 || candidate.MemberIndex >= original.Members.Length)
                {
                    continue;
                }

                var member = original.Members[candidate.MemberIndex];
                var subsequent = profiles.Where(profile =>
                    profile.Version >= candidate.TeamVersion && profile.Version <= currentVersion).ToList();
                if (subsequent.Count != currentVersion - candidate.TeamVersion + 1
                    || subsequent.Any(profile => !profile.Members.Contains(member, StringComparer.OrdinalIgnoreCase)))
                {
                    continue;
                }

                var superseded = teamLinks.Any(link => link.Id != candidate.Id
                    && link.TeamVersion >= candidate.TeamVersion && link.TeamVersion <= currentVersion
                    && ((link.AccountId == accountId && link.TeamVersion > candidate.TeamVersion
                            && link.Status == FanSubTeamMemberAccountLinkStatus.Removed)
                        || (link.AccountId != accountId
                            && (link.Status is FanSubTeamMemberAccountLinkStatus.Approved
                                or FanSubTeamMemberAccountLinkStatus.RemovalPending
                                or FanSubTeamMemberAccountLinkStatus.Removed)
                            && profiles.Any(profile => profile.Version == link.TeamVersion
                                && link.MemberIndex >= 0 && link.MemberIndex < profile.Members.Length
                                && string.Equals(profile.Members[link.MemberIndex], member,
                                    StringComparison.OrdinalIgnoreCase)))));
                if (!superseded)
                {
                    return true;
                }
            }
        }
        return false;
    }
}
