using Behind.Common;
using Behind.FanSub.Database.DataTransferObjects;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubWorkTeamAssignmentQueries
{
    Task<PagedResult<WorkTeamAssignmentListing>> ListForWork(
        Guid workId,
        ListRequest request,
        Option<bool> teamIsDeleted = default,
        CancellationToken cancellationToken = default);
}
