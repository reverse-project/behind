using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubReleaseSubmissionQueries
{
    Task<bool> IsSubmitted(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default);

    Task<Option<FanSubReleaseSubmissionListing>> Find(
        Guid submissionId,
        CancellationToken cancellationToken = default);

    Task<PagedResult<FanSubReleaseSubmissionListing>> List(
        ListRequest request,
        Option<FanSubReleaseSubmissionStatus> status = default,
        CancellationToken cancellationToken = default,
        Option<string> locale = default);
}
