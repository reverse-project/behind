using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubTeamRegistrationQueries
{
    Task<Option<FanSubTeamRegistrationListing>> Find(
        Guid requestId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<FanSubTeamRegistrationListing>> List(
        ListRequest request,
        Option<FanSubTeamRegistrationStatus> status = default,
        CancellationToken cancellationToken = default);
}
