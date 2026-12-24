using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Storage;
using Behind.Core.Database;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreDatabase;

public sealed class VfsFileLockTests
{
    [Fact]
    public async Task RequiresTransactionAndNonemptyKeyOnSqlite()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateContext();
        await Assert.ThrowsAsync<InvalidOperationException>(() => VfsFileLock.Acquire(context, Guid.NewGuid()));
        await using var transaction = await context.Database.BeginTransactionAsync();
        await Assert.ThrowsAsync<ArgumentException>(() => VfsFileLock.Acquire(context, Guid.Empty));
        await VfsFileLock.Acquire(context, Guid.NewGuid());
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task SqliteLockProtectsEvenAFileWithoutMetadata()
    {
        var path = Path.Combine(Path.GetTempPath(), $"behind-vfs-lock-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite($"Data Source={path};Default Timeout=5").Options;
        try
        {
            await using var setup = new CoreContextSqlite(options);
            await setup.Database.EnsureCreatedAsync();
            await using var first = new CoreContextSqlite(options);
            await first.Database.OpenConnectionAsync();
            await using var firstTransaction = ((SqliteConnection)first.Database.GetDbConnection()).BeginTransaction(deferred: true);
            await first.Database.UseTransactionAsync(firstTransaction);
            var key = Guid.NewGuid();
            await VfsFileLock.Acquire(first, key);

            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var second = Task.Run(async () =>
            {
                await using var context = new CoreContextSqlite(options);
                await context.Database.OpenConnectionAsync();
                await using var transaction = ((SqliteConnection)context.Database.GetDbConnection()).BeginTransaction(deferred: true);
                await context.Database.UseTransactionAsync(transaction);
                started.SetResult();
                await VfsFileLock.Acquire(context, key);
                await transaction.CommitAsync();
            });
            await started.Task;
            Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(200)));
            await firstTransaction.CommitAsync();
            await second.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ReconciliationPreservesRolledBackFilesOnSqlite()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateContext();
        await VfsReconciliationAssertions.Run(context);
    }

    [Fact]
    public async Task ReconciliationWaitsForUploadsOnSqlite()
    {
        var path = Path.Combine(Path.GetTempPath(), $"behind-vfs-cleanup-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite($"Data Source={path};Default Timeout=5").Options;
        try
        {
            await using var setup = new CoreContextSqlite(options);
            await setup.Database.EnsureCreatedAsync();
            await VfsReconciliationAssertions.ConcurrentUpload(() => new CoreContextSqlite(options));
        }
        finally
        {
            File.Delete(path);
        }
    }
}

[Trait("Category", "Integration")]
public sealed class VfsFileLockPostgresIntegrationTests
{
    [Fact]
    public async Task ReconciliationPreservesRolledBackFilesOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "vfs-reconciliation").Build();
        await postgres.StartAsync();
        await using var context = new CoreContextPostgres(
            new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options);
        await context.Database.EnsureCreatedAsync();
        await VfsReconciliationAssertions.Run(context);
        await VfsReconciliationAssertions.ConcurrentUpload(() => new CoreContextPostgres(
            new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options));
        var serializable = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString())
        {
            Options = "-c default_transaction_isolation=serializable"
        };
        await VfsReconciliationAssertions.ConcurrentUpload(() => new CoreContextPostgres(
            new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(serializable.ConnectionString).Options));
    }

    [Fact]
    public async Task SerializableSnapshotCannotUseMetadataAfterAnotherFileOperation()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "vfs-file-lock").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        var key = Guid.NewGuid();
        await using (var setup = new CoreContextPostgres(options))
        {
            await setup.Database.EnsureCreatedAsync();
            var file = new VfsFile(VfsTypes.Sites, "file.txt", "text/plain", 1);
            setup.AddVfsFile(file);
            setup.Entry(file).StampVersionedKey(key, 1);
            await setup.SaveChangesAsync();
        }

        await using var stale = new CoreContextPostgres(options);
        await using var staleTransaction = await stale.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        Assert.True(await stale.VfsFiles.OfKey(key).AnyAsync());
        await using (var current = new CoreContextPostgres(options))
        {
            await using var transaction = await current.Database.BeginTransactionAsync();
            await VfsFileLock.Acquire(current, key);
            await transaction.CommitAsync();
        }

        var error = await Assert.ThrowsAsync<PostgresException>(() => VfsFileLock.Acquire(stale, key));
        Assert.Equal("40001", error.SqlState);
        await staleTransaction.RollbackAsync();

        var scopedKey = Guid.NewGuid();
        var originalParent = Guid.NewGuid();
        var newParent = Guid.NewGuid();
        await using (var setup = new CoreContextPostgres(options))
        {
            var file = new VfsFile(VfsTypes.Sites, "scoped.txt", "text/plain", 1);
            setup.AddVfsFile(file, Some(originalParent));
            setup.Entry(file).StampVersionedKey(scopedKey, 1);
            await setup.SaveChangesAsync();
        }
        await using (var staleDelete = new CoreContextPostgres(options))
        {
            await using (var transaction = await staleDelete.Database.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                Assert.True(await staleDelete.VfsFiles.OfKey(scopedKey).AnyAsync());
                await using (var current = new CoreContextPostgres(options))
                {
                    await using (var currentTransaction = await current.Database.BeginTransactionAsync(IsolationLevel.Serializable))
                    {
                        await VfsFileLock.Acquire(current, scopedKey);
                        var moved = new VfsFile(VfsTypes.Sites, "scoped.txt", "text/plain", 1);
                        current.AddVfsFile(moved, Some(newParent));
                        current.Entry(moved).StampVersionedKey(scopedKey, 2);
                        await current.SaveChangesAsync();
                        await currentTransaction.CommitAsync();
                    }
                }
                var commands = new VfsCommands(staleDelete, Substitute.For<IContentStore>());
                var conflict = await Assert.ThrowsAsync<PostgresException>(() =>
                    commands.DeleteScopedFile(VfsTypes.Sites, originalParent, scopedKey));
                Assert.Equal("40001", conflict.SqlState);
                await transaction.RollbackAsync();
            }
        }
        await using (var verify = new CoreContextPostgres(options))
        {
            Assert.Equal(2, await verify.VfsFiles.OfKey(scopedKey).CountAsync());
        }

        var unscopedKey = Guid.NewGuid();
        var owner = Guid.NewGuid();
        await using (var setup = new CoreContextPostgres(options))
        {
            var file = new VfsFile(VfsTypes.Sites, "unscoped.txt", "text/plain", 1);
            setup.AddVfsFile(file);
            setup.Entry(file).StampVersionedKey(unscopedKey, 1);
            await setup.SaveChangesAsync();
        }
        await using (var staleDelete = new CoreContextPostgres(options))
        {
            await using var transaction = await staleDelete.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            Assert.True(await staleDelete.VfsFiles.OfKey(unscopedKey).AnyAsync());
            await using (var current = new CoreContextPostgres(options))
            {
                await using var currentTransaction =
                    await current.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await VfsFileLock.Acquire(current, unscopedKey);
                var attached = new VfsFile(VfsTypes.Sites, "unscoped.txt", "text/plain", 1);
                current.AddVfsFile(attached, Some(owner));
                current.Entry(attached).StampVersionedKey(unscopedKey, 2);
                await current.SaveChangesAsync();
                await currentTransaction.CommitAsync();
            }

            var commands = new VfsCommands(staleDelete, Substitute.For<IContentStore>());
            var conflict = await Assert.ThrowsAsync<PostgresException>(() =>
                commands.DeleteUnscopedFile(VfsTypes.Sites, unscopedKey));
            Assert.Equal("40001", conflict.SqlState);
            await transaction.RollbackAsync();
        }

        var absent = Guid.NewGuid();
        await using var first = new CoreContextPostgres(options);
        await using var firstTransaction = await first.Database.BeginTransactionAsync();
        await VfsFileLock.Acquire(first, absent);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = Task.Run(async () =>
        {
            await using var context = new CoreContextPostgres(options);
            await using var transaction = await context.Database.BeginTransactionAsync();
            started.SetResult();
            await VfsFileLock.Acquire(context, absent);
            await transaction.CommitAsync();
        });
        await started.Task;
        Assert.NotSame(second, await Task.WhenAny(second, Task.Delay(200)));
        await firstTransaction.CommitAsync();
        await second.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
