using System.Data;
using Behind.Common;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Database;

public static class DatabaseTransactions
{
    public static async Task<DatabaseTransactionScope> BeginSerializable(
        IModuleContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var existing = context.Context.Database.CurrentTransaction;
        if (existing is not null)
        {
            if (existing.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
            {
                throw new InvalidOperationException("Module database operations require a serializable transaction.");
            }

            return new DatabaseTransactionScope(Some(existing), None);
        }

        var started = await context.Context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable, cancellationToken);
        return new DatabaseTransactionScope(Some(started), Some(started));
    }
}
