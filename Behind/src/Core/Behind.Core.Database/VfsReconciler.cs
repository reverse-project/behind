using System.Data;
using Behind.Common.Database;
using Behind.Common.Storage;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public sealed record VfsReconciliationResult(long Examined, long Removed, long Unrecognized);

public sealed class VfsReconciler(AbstractCoreContext context, IContentStore store)
{
    public async Task<VfsReconciliationResult> Run(CancellationToken cancellationToken = default)
    {
        if (context.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException("VFS reconciliation requires its own transactions.");
        }

        long examined = 0;
        long removed = 0;
        long unrecognized = 0;
        foreach (var path in store.Keys(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            examined++;
            if (!TryFileKey(path, out var key, out var temporary))
            {
                unrecognized++;
                continue;
            }

            await using var transaction = context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL"
                ? await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
                : await context.Database.BeginTransactionAsync(cancellationToken);
            await VfsFileLock.Acquire(context, key, cancellationToken);
            var files = temporary
                ? []
                : await context.VfsFiles.IgnoreQueryFilters().OfKey(key).ToFilesAsync(cancellationToken);
            if (!files.Any(file => string.Equals(file.StorageKey, path, StringComparison.Ordinal)))
            {
                await store.Delete(path, cancellationToken);
                removed++;
            }
            await transaction.CommitAsync(cancellationToken);
        }
        return new VfsReconciliationResult(examined, removed, unrecognized);
    }

    private static bool TryFileKey(string path, out Guid key, out bool temporary)
    {
        key = Guid.Empty;
        temporary = false;
        var parts = path.Split('/');
        if (parts.Length is not (2 or 3) || string.IsNullOrEmpty(parts[0])
            || parts.Length == 3 && !Guid.TryParseExact(parts[1], "D", out _))
        {
            return false;
        }

        var name = parts[^1].Split('.');
        if (name.Length != 1 && (name.Length != 3 || name[2] != "tmp"
                || !Guid.TryParseExact(name[1], "N", out _)))
        {
            return false;
        }
        temporary = name.Length == 3;
        return Guid.TryParseExact(name[0], "D", out key) && key != Guid.Empty;
    }
}
