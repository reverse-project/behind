using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Database.DataTransferObjects;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubWorkTeamAssignmentQueries(IFanSubContext context)
    : IFanSubWorkTeamAssignmentQueries
{
    public async Task<PagedResult<WorkTeamAssignmentListing>> ListForWork(
        Guid workId,
        ListRequest request,
        Option<bool> teamIsDeleted = default,
        CancellationToken cancellationToken = default)
    {
        using var deletedTeams = context.SoftDelete.IncludeDeleted();
        var page = request.Flipper;
        var assignments = context.InDeletionState(
                context.WorkTeamAssignments,
                DeletionState.Active)
            .LatestOf(context.WorkTeamAssignments)
            .Where(assignment => EF.Property<Guid>(assignment, "WorkId") == workId);
        var teams = context.FanSubTeams.LatestOf(context.FanSubTeams);
        var activeTeamIds = context.InDeletionState(
                context.FanSubTeams,
                DeletionState.Active)
            .LatestOf(context.FanSubTeams)
            .Select(team => EF.Property<Guid>(team, VersionedColumns.Key));
        var rows = assignments
            .Join(
                teams,
                assignment => EF.Property<Guid>(assignment, "TeamId"),
                team => EF.Property<Guid>(team, VersionedColumns.Key),
                (assignment, team) => new
                {
                    Assignment = assignment,
                    Team = team,
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key)
                });
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(
            () => rows,
            value => string.IsNullOrEmpty(value)
                ? rows
                : rows.Where(row => row.Team.FullName.ToLower().Contains(value)
                                    || row.Team.ShortCode.ToLower().Contains(value)));
        rows = teamIsDeleted.Match(
            () => rows,
            isDeleted => isDeleted
                ? rows.Where(row => !activeTeamIds.Contains(row.TeamId))
                : rows.Where(row => activeTeamIds.Contains(row.TeamId)));
        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(row => row.Team.ShortCode.ToLower())
                    .ThenBy(row => row.TeamId)
                    .Select(row => new WorkTeamAssignmentListing(
                        EF.Property<Guid>(row.Assignment, VersionedColumns.Key),
                        EF.Property<long>(row.Assignment, VersionedColumns.Version),
                        EF.Property<Guid>(row.Assignment, "WorkId"),
                        row.TeamId,
                        EF.Property<long>(row.Team, VersionedColumns.Version),
                        row.Team.FullName,
                        row.Team.ShortCode,
                        !activeTeamIds.Contains(row.TeamId))))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }
}
