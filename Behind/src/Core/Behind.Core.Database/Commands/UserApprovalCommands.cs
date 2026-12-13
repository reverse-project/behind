using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database.Commands;

public sealed class UserApprovalCommands(AbstractCoreContext context) : IUserApprovalCommands
{
    public async Task RequireApproval(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        if (!(await FindPending(userId, cancellationToken)).IsNone())
        {
            return;
        }

        await Pending.AddAsync(new Dictionary<string, object> { [UserApprovalStore.UserId] = userId }, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await new NotificationStore(context).Raise(new ModuleNotification(
            "core", $"registration:{userId}", "notifications.registrationApproval", "#/users",
            None, Some(GrantName.Of(GrantArea.User, GrantAction.Manage))), cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task<bool> Approve(Guid userId, CancellationToken cancellationToken = default)
    {
        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var pending = await FindPending(userId, cancellationToken);

        if (pending.IsNone())
        {
            return false;
        }

        Pending.Remove(pending.Match(() => throw new InvalidOperationException(), value => value));
        await context.SaveChangesAsync(cancellationToken);
        await new NotificationStore(context).Raise(new ModuleNotification(
            "core", $"registration-approved:{userId}", "notifications.registrationApproved", "#/profile",
            Some(userId), None), cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return true;
    }

    private DbSet<Dictionary<string, object>> Pending =>
        context.Set<Dictionary<string, object>>(UserApprovalStore.Table);

    private async Task<Option<Dictionary<string, object>>> FindPending(Guid userId, CancellationToken cancellationToken) =>
        (await Pending
            .Where(row => EF.Property<Guid>(row, UserApprovalStore.UserId) == userId)
            .FirstOrDefaultAsync(cancellationToken)).ToOption();
}
