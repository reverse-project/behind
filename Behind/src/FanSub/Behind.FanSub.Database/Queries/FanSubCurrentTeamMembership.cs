using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

internal static class FanSubCurrentTeamMembership
{
    public static async Task<Option<bool>> Find(
        IFanSubContext context,
        Guid teamId,
        Guid accountId,
        bool ignoreQueryFilters,
        CancellationToken cancellationToken)
    {
        if (teamId == Guid.Empty || accountId == Guid.Empty)
        {
            return Some(false);
        }

        var teams = ignoreQueryFilters ? context.FanSubTeams.IgnoreQueryFilters() : context.FanSubTeams;
        var links = ignoreQueryFilters
            ? context.FanSubTeamMemberAccountLinks.IgnoreQueryFilters()
            : context.FanSubTeamMemberAccountLinks;
        var currentVersion = await context.InDeletionState(teams, DeletionState.Active)
            .LatestOf(teams)
            .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == teamId)
            .Select(team => EF.Property<long>(team, VersionedColumns.Version))
            .SingleOrDefaultAsync(cancellationToken);
        if (currentVersion < 1)
        {
            return Some(false);
        }

        var currentMembers = await List(
            context, teamId, currentVersion, ignoreQueryFilters, cancellationToken);
        return currentMembers.Match(
            () => None,
            members => Some(members.Any(member => member.AccountId == accountId)));
    }

    public static async Task<Option<IReadOnlyList<CurrentTeamMemberAccountLink>>> List(
        IFanSubContext context,
        Guid teamId,
        long currentVersion,
        bool ignoreQueryFilters,
        CancellationToken cancellationToken)
    {
        if (teamId == Guid.Empty || currentVersion < 1)
        {
            return Some<IReadOnlyList<CurrentTeamMemberAccountLink>>([]);
        }

        var teams = ignoreQueryFilters ? context.FanSubTeams.IgnoreQueryFilters() : context.FanSubTeams;
        var links = ignoreQueryFilters
            ? context.FanSubTeamMemberAccountLinks.IgnoreQueryFilters()
            : context.FanSubTeamMemberAccountLinks;
        var teamLinks = await context.InDeletionState(links, DeletionState.Active)
            .LatestOf(links)
            .Where(link => EF.Property<Guid>(link, "TeamId") == teamId
                           && EF.Property<long>(link, "TeamVersion") <= currentVersion)
            .Select(link => new
            {
                Id = EF.Property<Guid>(link, VersionedColumns.Key),
                TeamVersion = EF.Property<long>(link, "TeamVersion"),
                MemberIndex = EF.Property<int>(link, "MemberIndex"),
                AccountId = EF.Property<Guid>(link, "AccountId"),
                link.Status
            })
            .ToListAsync(cancellationToken);
        var managed = teamLinks.Any(link =>
            link.Status is FanSubTeamMemberAccountLinkStatus.Approved
                or FanSubTeamMemberAccountLinkStatus.RemovalPending
                or FanSubTeamMemberAccountLinkStatus.Removed);
        if (!managed)
        {
            return None;
        }

        var profiles = await teams
            .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == teamId
                           && EF.Property<long>(team, VersionedColumns.Version) <= currentVersion)
            .Select(team => new
            {
                Version = EF.Property<long>(team, VersionedColumns.Version),
                team.Members,
                team.MemberStatuses
            })
            .ToListAsync(cancellationToken);
        var current = profiles.SingleOrDefault(profile => profile.Version == currentVersion);
        if (current is null)
        {
            return Some<IReadOnlyList<CurrentTeamMemberAccountLink>>([]);
        }

        var result = new List<CurrentTeamMemberAccountLink>();
        var candidates = teamLinks.Where(link =>
            link.Status is FanSubTeamMemberAccountLinkStatus.Approved
                or FanSubTeamMemberAccountLinkStatus.RemovalPending);
        foreach (var candidate in candidates)
        {
            if (candidate.TeamVersion == currentVersion)
            {
                if (candidate.MemberIndex >= 0 && candidate.MemberIndex < current.Members.Length
                    && MemberStatus(current.MemberStatuses, candidate.MemberIndex) == FanSubTeamMemberStatus.Active)
                {
                    result.Add(new CurrentTeamMemberAccountLink(candidate.AccountId, candidate.MemberIndex));
                }
                continue;
            }

            var original = profiles.SingleOrDefault(profile => profile.Version == candidate.TeamVersion);
            if (original is null || candidate.MemberIndex < 0 || candidate.MemberIndex >= original.Members.Length)
            {
                continue;
            }

            var member = original.Members[candidate.MemberIndex];
            var subsequent = profiles.Where(profile =>
                profile.Version >= candidate.TeamVersion && profile.Version <= currentVersion).ToList();
            if (subsequent.Count != currentVersion - candidate.TeamVersion + 1
                || subsequent.Any(profile => !profile.Members.Contains(member, StringComparer.OrdinalIgnoreCase)
                    || MemberStatus(profile.MemberStatuses, profile.Members.IndexOf(member)) != FanSubTeamMemberStatus.Active))
            {
                continue;
            }

            var memberIndex = IndexOf(current.Members, member);
            if (memberIndex < 0)
            {
                continue;
            }

            var superseded = teamLinks.Any(link =>
            {
                if (link.Id == candidate.Id
                    || link.TeamVersion < candidate.TeamVersion || link.TeamVersion > currentVersion)
                {
                    return false;
                }

                if (link.AccountId == candidate.AccountId)
                {
                    return link.TeamVersion > candidate.TeamVersion
                           && link.Status == FanSubTeamMemberAccountLinkStatus.Removed;
                }

                return link.Status is FanSubTeamMemberAccountLinkStatus.Approved
                           or FanSubTeamMemberAccountLinkStatus.RemovalPending
                           or FanSubTeamMemberAccountLinkStatus.Removed
                       && profiles.Any(profile => profile.Version == link.TeamVersion
                           && link.MemberIndex >= 0 && link.MemberIndex < profile.Members.Length
                           && MemberStatus(profile.MemberStatuses, link.MemberIndex) == FanSubTeamMemberStatus.Active
                           && string.Equals(profile.Members[link.MemberIndex], member,
                               StringComparison.OrdinalIgnoreCase));
            });
            if (!superseded)
            {
                result.Add(new CurrentTeamMemberAccountLink(candidate.AccountId, memberIndex));
            }
        }

        return Some<IReadOnlyList<CurrentTeamMemberAccountLink>>(
            result.DistinctBy(link => (link.AccountId, link.MemberIndex)).ToArray());
    }

    private static FanSubTeamMemberStatus MemberStatus(
        System.Collections.Immutable.ImmutableArray<FanSubTeamMemberStatus>? statuses,
        int index)
    {
        return statuses is not null
            && index >= 0
            && index < statuses.Value.Length
                ? statuses.Value[index]
                : FanSubTeamMemberStatus.Active;
    }

    private static int IndexOf(
        System.Collections.Immutable.ImmutableArray<string> members,
        string member)
    {
        for (var index = 0; index < members.Length; index++)
        {
            if (string.Equals(members[index], member, StringComparison.OrdinalIgnoreCase))
            {
                return index;
            }
        }
        return -1;
    }
}
