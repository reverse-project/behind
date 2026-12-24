using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubTeamMemberAccountLinkQueries
{
    Task<Option<FanSubTeamMemberAccountLinkListing>> Find(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PagedResult<FanSubTeamMemberAccountLinkListing>> ListForTeam(
        Guid teamId,
        long teamVersion,
        ListRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CurrentTeamMemberAccountLink>> ListCurrentTeamMemberAccountLinks(
        Guid teamId,
        long teamVersion,
        CancellationToken cancellationToken = default);

    Task<PagedResult<FanSubTeamMemberAccountLinkListing>> ListForTeamManagement(
        Guid teamId,
        ListRequest request,
        CancellationToken cancellationToken = default,
        Option<FanSubTeamMemberAccountLinkStatus> status = default);

    Task<PagedResult<FanSubTeamMemberAccountLinkListing>> ListForModeration(
        ListRequest request,
        Option<FanSubTeamMemberAccountLinkStatus> status = default,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default);

    Task<bool> IsUploaderAccountAllowed(
        Guid teamId,
        long teamVersion,
        Guid accountId,
        CancellationToken cancellationToken = default);

    Task<bool> IsWorkUploaderAccountAllowed(
        Guid workId,
        Guid teamId,
        long releaseTeamVersion,
        Guid accountId,
        CancellationToken cancellationToken = default);
}
