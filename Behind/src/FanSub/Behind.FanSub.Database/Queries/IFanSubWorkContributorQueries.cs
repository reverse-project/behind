using Behind.Common;
using Behind.FanSub.Database.DataTransferObjects;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubWorkContributorQueries
{
    Task<Option<PublicWorkContributors>> Find(
        Guid propertyId, Guid workId, CancellationToken cancellationToken = default);
}
