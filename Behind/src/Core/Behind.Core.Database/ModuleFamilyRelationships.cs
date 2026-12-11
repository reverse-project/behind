using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public sealed class ModuleFamilyRelationships(AbstractCoreContext context) : IModuleFamilyRelationships
{
    public Task<bool> IsActiveMember(Guid primaryUserId, Guid userId, CancellationToken cancellationToken = default)
    {
        if (primaryUserId == Guid.Empty || userId == Guid.Empty)
        {
            return Task.FromResult(false);
        }

        var users = context.Users.InDeletionState(context, AbstractCoreContext.DeletionRecorded, DeletionState.Active);
        var links = context.ActiveSubaccounts();

        return users.AnyAsync(primary =>
            EF.Property<Guid>(primary, "Id") == primaryUserId
            && (userId == primaryUserId
                || !links.Any(link => EF.Property<Guid>(link, "UserId") == primaryUserId)
                && users.Any(user => EF.Property<Guid>(user, "Id") == userId)
                && links.Any(link => EF.Property<Guid>(link, "PrimaryUserId") == primaryUserId
                    && EF.Property<Guid>(link, "UserId") == userId)),
            cancellationToken);
    }
}
