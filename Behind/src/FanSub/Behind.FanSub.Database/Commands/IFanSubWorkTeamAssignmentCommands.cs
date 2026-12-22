using Behind.Common.Database;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubWorkTeamAssignmentCommands
{
    Task<VersionedSaveResult> Assign(
        Guid workId,
        Guid teamId,
        long expectedTeamVersion,
        CancellationToken cancellationToken = default);

    Task<VersionedSaveResult> Remove(
        Guid workId,
        Guid assignmentId,
        long expectedVersion,
        CancellationToken cancellationToken = default);
}
