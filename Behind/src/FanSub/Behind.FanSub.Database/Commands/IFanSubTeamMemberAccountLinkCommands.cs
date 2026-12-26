using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubTeamMemberAccountLinkCommands
{
    Task<VersionedSaveResult> AssignDirect(
        Guid teamId,
        long teamVersion,
        int memberIndex,
        Guid accountId,
        Guid managerId,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> RemoveDirect(
        Guid teamId,
        long teamVersion,
        Guid linkId,
        long expectedVersion,
        Guid managerId,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> RequestLink(
        Guid teamId,
        long teamVersion,
        int memberIndex,
        Guid accountId,
        Guid requestedBy,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> RequestRemoval(
        Guid linkId,
        long expectedVersion,
        Guid requestedBy,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Review(
        Guid linkId,
        long expectedVersion,
        Guid reviewerId,
        FanSubTeamMemberAccountLinkDecision decision,
        Option<string> note,
        CancellationToken cancellationToken = default);
}
