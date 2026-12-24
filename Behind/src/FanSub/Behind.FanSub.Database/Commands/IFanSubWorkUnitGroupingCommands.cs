using Behind.Common;
using Behind.Common.Database;

namespace Behind.FanSub.Database.Commands;

public interface IFanSubWorkUnitGroupingCommands
{
    Task<VersionedSaveResult> SetGroup(
        Guid unitId,
        long expectedVersion,
        Option<Guid> groupId,
        CancellationToken cancellationToken = default);
}
