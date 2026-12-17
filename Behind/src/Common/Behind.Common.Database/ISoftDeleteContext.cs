using Behind.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Database;

public interface ISoftDeleteContext
{
    SoftDeleteSwitch SoftDelete { get; }

    EntityMarkRegistry HardDeletes { get; }

    EntityMarkRegistry Restores { get; }

    Task<Option<DateTimeOffset>> DeletedAtAsync(string entityName, string entityKey, CancellationToken cancellationToken = default) =>
        Task.FromResult<Option<DateTimeOffset>>(None);

    Task<bool> IsDeletedAsync(string entityName, string entityKey, CancellationToken cancellationToken = default);
}
