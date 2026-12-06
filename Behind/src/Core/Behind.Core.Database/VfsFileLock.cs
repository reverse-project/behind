using System.Buffers.Binary;
using System.Security.Cryptography;
using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public static class VfsFileLock
{
    public static async Task Acquire(
        AbstractCoreContext context, Guid key, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (key == Guid.Empty)
        {
            throw new ArgumentException("A file key is required.", nameof(key));
        }
        if (context.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A transaction is required to lock a VFS file.");
        }

        if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            var digest = SHA256.HashData(key.ToByteArray());
            var lockKey = BinaryPrimitives.ReadInt32LittleEndian(digest);
            await context.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock({0x56465331}, {lockKey})", cancellationToken);
        }
        else if (context.Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite")
        {
            throw new NotSupportedException("The database provider does not support VFS file locking.");
        }

        await context.VfsFiles.IgnoreQueryFilters().OfKey(key)
            .ExecuteUpdateAsync(setters => setters.SetProperty(file => file.Length, file => file.Length),
                cancellationToken);
    }
}
