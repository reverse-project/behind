using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubTeamMemberAccountLinkQueries(IFanSubContext context)
    : IFanSubTeamMemberAccountLinkQueries
{
    public async Task<Option<FanSubTeamMemberAccountLinkListing>> Find(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        using var deletedProfiles = context.SoftDelete.IncludeDeleted();
        var row = await Matching(linkId: Some(id))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        return row is null ? None : Some(ToListing(row));
    }

    public async Task<PagedResult<FanSubTeamMemberAccountLinkListing>> ListForTeam(
        Guid teamId,
        long teamVersion,
        ListRequest request,
        CancellationToken cancellationToken = default)
    {
        using var deletedProfiles = context.SoftDelete.IncludeDeleted();
        var matching = Matching(
            teamProfile: Some((TeamId: teamId, TeamVersion: teamVersion)),
            order: LinkListOrder.Team);
        return await ToPage(matching, request, cancellationToken);
    }

    public async Task<PagedResult<FanSubTeamMemberAccountLinkListing>> ListForTeamManagement(
        Guid teamId,
        ListRequest request,
        CancellationToken cancellationToken = default,
        Option<FanSubTeamMemberAccountLinkStatus> status = default)
    {
        using var deletedProfiles = context.SoftDelete.IncludeDeleted();
        var matching = Matching(teamId: Some(teamId), status: status, order: LinkListOrder.TeamManagement);
        return await ToPage(matching, request, cancellationToken);
    }

    public async Task<PagedResult<FanSubTeamMemberAccountLinkListing>> ListForModeration(
        ListRequest request,
        Option<FanSubTeamMemberAccountLinkStatus> status = default,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default)
    {
        using var deletedProfiles = context.SoftDelete.IncludeDeleted();
        var matching = Matching(teamId: teamId, status: status, order: LinkListOrder.Moderation);
        return await ToPage(matching, request, cancellationToken);
    }

    private static async Task<PagedResult<FanSubTeamMemberAccountLinkListing>> ToPage(
        IQueryable<FanSubTeamMemberAccountLinkListingRow> matching,
        ListRequest request,
        CancellationToken cancellationToken)
    {
        var page = request.Flipper;
        var search = request.Search.GetOrElse(string.Empty).Trim();
        if (search.Length == 0)
        {
            var total = await matching.LongCountAsync(cancellationToken);
            var rows = await page.Apply(matching).AsNoTracking().ToListAsync(cancellationToken);
            return page.ToPage(total, rows.Select(ToListing).ToList());
        }

        // Roster names are stored as a JSON-converted array; filter the indexed name,
        // not every name in the snapshot, before counting and selecting the page.
        long count = 0;
        var skip = ((long)Math.Max(1, page.Index) - 1) * page.Size;
        var results = new List<FanSubTeamMemberAccountLinkListing>();
        await foreach (var row in matching.AsNoTracking().AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            var listing = ToListing(row);
            if (!listing.MemberName.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !row.TeamFullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !row.TeamShortCode.Contains(search, StringComparison.OrdinalIgnoreCase)
                && !row.AccountId.ToString().Contains(search, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (count >= skip && results.Count < page.Size)
            {
                results.Add(listing);
            }
            count++;
        }
        return page.ToPage(count, results);
    }

    public async Task<bool> IsUploaderAccountAllowed(
        Guid teamId,
        long teamVersion,
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (teamId == Guid.Empty || teamVersion < 1 || accountId == Guid.Empty)
        {
            return false;
        }

        var profileLinks = ActiveLinks()
            .Where(link => EF.Property<Guid>(link, "TeamId") == teamId
                           && EF.Property<long>(link, "TeamVersion") == teamVersion);
        var hasManagedMembership = await profileLinks.AnyAsync(
            link => link.Status == FanSubTeamMemberAccountLinkStatus.Approved
                    || link.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending
                    || link.Status == FanSubTeamMemberAccountLinkStatus.Removed,
            cancellationToken);
        if (!hasManagedMembership)
        {
            var members = await context.FanSubTeams
                .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == teamId
                               && EF.Property<long>(team, VersionedColumns.Version) == teamVersion)
                .Select(team => team.Members)
                .SingleOrDefaultAsync(cancellationToken);
            return !members.IsDefaultOrEmpty;
        }

        return await profileLinks.AnyAsync(
            link => EF.Property<Guid>(link, "AccountId") == accountId
                    && (link.Status == FanSubTeamMemberAccountLinkStatus.Approved
                        || link.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending),
            cancellationToken);
    }

    public async Task<bool> IsWorkUploaderAccountAllowed(
        Guid workId,
        Guid teamId,
        long releaseTeamVersion,
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (workId == Guid.Empty || teamId == Guid.Empty || accountId == Guid.Empty || releaseTeamVersion < 1)
        {
            return false;
        }

        bool hasAssignmentHistory;
        using (context.SoftDelete.IncludeDeleted())
        {
            hasAssignmentHistory = await context.WorkTeamAssignments.AnyAsync(
                assignment => EF.Property<Guid>(assignment, "WorkId") == workId,
                cancellationToken);
        }

        if (!hasAssignmentHistory)
        {
            return await IsUploaderAccountAllowed(teamId, releaseTeamVersion, accountId, cancellationToken);
        }

        var isCurrentlyAssigned = await context.InDeletionState(
                context.WorkTeamAssignments,
                DeletionState.Active)
            .LatestOf(context.WorkTeamAssignments)
            .AnyAsync(
                assignment => EF.Property<Guid>(assignment, "WorkId") == workId
                              && EF.Property<Guid>(assignment, "TeamId") == teamId,
                cancellationToken);
        if (!isCurrentlyAssigned)
        {
            return false;
        }

        var currentTeamVersion = await context.InDeletionState(
                context.FanSubTeams,
                DeletionState.Active)
            .LatestOf(context.FanSubTeams)
            .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == teamId)
            .Select(team => EF.Property<long>(team, VersionedColumns.Version))
            .SingleOrDefaultAsync(cancellationToken);
        if (currentTeamVersion < 1)
        {
            return false;
        }

        return await ActiveLinks().AnyAsync(
            link => EF.Property<Guid>(link, "TeamId") == teamId
                    && EF.Property<long>(link, "TeamVersion") == currentTeamVersion
                    && EF.Property<Guid>(link, "AccountId") == accountId
                    && (link.Status == FanSubTeamMemberAccountLinkStatus.Approved
                        || link.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending),
            cancellationToken);
    }

    private IQueryable<FanSubTeamMemberAccountLinkListingRow> Matching(
        Option<Guid> linkId = default,
        Option<Guid> teamId = default,
        Option<(Guid TeamId, long TeamVersion)> teamProfile = default,
        Option<FanSubTeamMemberAccountLinkStatus> status = default,
        LinkListOrder order = LinkListOrder.None)
    {
        var links = ActiveLinks();
        links = linkId.Match(
            () => links,
            id => links.Where(link => EF.Property<Guid>(link, VersionedColumns.Key) == id));
        links = teamId.Match(
            () => links,
            id => links.Where(link => EF.Property<Guid>(link, "TeamId") == id));
        links = teamProfile.Match(
            () => links,
            profile => links.Where(link => EF.Property<Guid>(link, "TeamId") == profile.TeamId
                                           && EF.Property<long>(link, "TeamVersion") == profile.TeamVersion));
        links = status.Match(
            () => links,
            requestedStatus => links.Where(link => link.Status == requestedStatus));

        var matching = links.Join(
            context.FanSubTeams,
            link => new
            {
                TeamId = EF.Property<Guid>(link, "TeamId"),
                TeamVersion = EF.Property<long>(link, "TeamVersion")
            },
            team => new
            {
                TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                TeamVersion = EF.Property<long>(team, VersionedColumns.Version)
            },
            (link, team) => new { Link = link, Team = team });

        matching = order switch
        {
            LinkListOrder.Team => matching
                .OrderBy(row => EF.Property<int>(row.Link, "MemberIndex"))
                .ThenBy(row => EF.Property<Guid>(row.Link, "AccountId"))
                .ThenBy(row => EF.Property<Guid>(row.Link, VersionedColumns.Key)),
            LinkListOrder.TeamManagement => matching
                .OrderByDescending(row => EF.Property<long>(row.Link, "TeamVersion"))
                .ThenBy(row => EF.Property<int>(row.Link, "MemberIndex"))
                .ThenBy(row => EF.Property<Guid>(row.Link, "AccountId"))
                .ThenBy(row => EF.Property<Guid>(row.Link, VersionedColumns.Key)),
            LinkListOrder.Moderation => matching
                .OrderBy(row => row.Link.Status)
                .ThenBy(row => row.Team.ShortCode.ToLower())
                .ThenBy(row => EF.Property<int>(row.Link, "MemberIndex"))
                .ThenBy(row => EF.Property<Guid>(row.Link, VersionedColumns.Key)),
            _ => matching
        };

        return matching.Select(row => new FanSubTeamMemberAccountLinkListingRow(
            EF.Property<Guid>(row.Link, VersionedColumns.Key),
            EF.Property<long>(row.Link, VersionedColumns.Version),
            EF.Property<Guid>(row.Link, "TeamId"),
            EF.Property<long>(row.Link, "TeamVersion"),
            EF.Property<int>(row.Link, "MemberIndex"),
            row.Team.Members,
            row.Team.FullName,
            row.Team.ShortCode,
            EF.Property<Guid>(row.Link, "AccountId"),
            row.Link.RequestedBy,
            row.Link.Status,
            EF.Property<Guid?>(row.Link, "ReviewedBy").ToOption(),
            EF.Property<DateTimeOffset?>(row.Link, "ReviewedAt").ToOption(),
            EF.Property<string?>(row.Link, "DecisionNote").ToOption(),
            EF.Property<Guid?>(row.Link, "RemovalRequestedBy").ToOption(),
            EF.Property<DateTimeOffset?>(row.Link, "RemovalRequestedAt").ToOption()));
    }

    private IQueryable<FanSubTeamMemberAccountLink> ActiveLinks() =>
        context.InDeletionState(
            context.FanSubTeamMemberAccountLinks,
            DeletionState.Active)
        .LatestOf(context.FanSubTeamMemberAccountLinks);

    private static FanSubTeamMemberAccountLinkListing ToListing(FanSubTeamMemberAccountLinkListingRow row) =>
        new(
            row.Id,
            row.Version,
            row.TeamId,
            row.TeamVersion,
            row.MemberIndex,
            row.Members[row.MemberIndex],
            row.AccountId,
            row.RequestedBy,
            row.Status,
            row.ReviewedBy,
            row.ReviewedAt,
            row.DecisionNote,
            row.RemovalRequestedBy,
            row.RemovalRequestedAt);

    private sealed record FanSubTeamMemberAccountLinkListingRow(
        Guid Id,
        long Version,
        Guid TeamId,
        long TeamVersion,
        int MemberIndex,
        System.Collections.Immutable.ImmutableArray<string> Members,
        string TeamFullName,
        string TeamShortCode,
        Guid AccountId,
        Guid RequestedBy,
        FanSubTeamMemberAccountLinkStatus Status,
        Option<Guid> ReviewedBy,
        Option<DateTimeOffset> ReviewedAt,
        Option<string> DecisionNote,
        Option<Guid> RemovalRequestedBy,
        Option<DateTimeOffset> RemovalRequestedAt);

    private enum LinkListOrder
    {
        None,
        Team,
        TeamManagement,
        Moderation
    }
}
