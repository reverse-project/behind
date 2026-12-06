using System.Data;
using System.Data.Common;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Core.Database.Sqlite;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorFileLifecycleConcurrencyTests
{
    [Fact]
    public async Task SqliteConcurrentWriterCannotLeaveFilesAfterPermanentDeletion()
    {
        var directory = Directory.CreateTempSubdirectory("behind-operator-file-lifecycle-");
        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory.FullName, "operator.db"),
                Cache = SqliteCacheMode.Shared
            }.ToString();
            await CreateSqliteSchema(connectionString);
            await ExerciseSqlite(connectionString);
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    internal static async Task ExercisePostgres(string connectionString)
    {
        var options = new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(connectionString).Options;
        await using var deleter = new OperatorTestContext(options);
        await using var writer = new OperatorTestContext(options);
        var graph = await CreateGraph(deleter);
        await using var writerTransaction = await writer.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        Assert.True(await ((IOperatorContext)writer).InDeletionState(writer.OperatorGraphs, DeletionState.Active)
            .OfVersion(graph.Id).AnyAsync());
        Assert.True(await new OperatorGraphCommands(deleter, deleter.ModuleFiles).Delete(graph.Id.Key));
        deleter.ChangeTracker.Clear();

        var pause = new PausingModuleFiles(deleter.ModuleFiles);
        var deletion = new OperatorGraphCommands(deleter, pause).HardDelete(graph.Id.Key);
        await pause.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            await TryWriteFile(writer, graph.Id.Key, writerTransaction);
        }
        finally
        {
            pause.Resume.TrySetResult();
        }

        var result = await deletion;
        if (result != HardDeleteResult.Deleted)
        {
            deleter.ChangeTracker.Clear();
            Assert.Equal(HardDeleteResult.Deleted,
                await new OperatorGraphCommands(deleter, deleter.ModuleFiles).HardDelete(graph.Id.Key));
        }
        await AssertNoLiveParentOrFiles(deleter, graph.Id.Key);
    }

    private static async Task CreateSqliteSchema(string connectionString)
    {
        var options = new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connectionString).Options;
        await using var core = new CoreContextSqlite(options);
        await core.Database.MigrateAsync();
        await using var versioning = new VersioningContextSqlite(
            new DbContextOptionsBuilder<VersioningContextSqlite>().UseSqlite(connectionString,
                sqlite => sqlite.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();
        await using var migration = new OperatorContextSqlite(
            new DbContextOptionsBuilder<OperatorContextSqlite>().UseSqlite(connectionString,
                sqlite => sqlite.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        await migration.Database.MigrateAsync();
    }

    private static async Task ExerciseSqlite(string connectionString)
    {
        var options = new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connectionString).Options;
        await using var deleter = new OperatorTestContext(options);
        await using var writer = new OperatorTestContext(options);
        var graph = await CreateGraph(deleter);
        Assert.True(await new OperatorGraphCommands(deleter, deleter.ModuleFiles).Delete(graph.Id.Key));
        deleter.ChangeTracker.Clear();
        var pause = new PausingModuleFiles(deleter.ModuleFiles);
        var deletion = new OperatorGraphCommands(deleter, pause).HardDelete(graph.Id.Key);
        await pause.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
        var writerStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var writerAttempt = Task.Run(() => CheckLiveParent(writer, graph.Id, writerStarted));
        await writerStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
        pause.Resume.TrySetResult();
        Assert.False(await writerAttempt.WaitAsync(TimeSpan.FromSeconds(30)));

        Assert.Equal(HardDeleteResult.Deleted, await deletion);
        await AssertNoLiveParentOrFiles(deleter, graph.Id.Key);
    }

    private static async Task<OperatorGraph> CreateGraph(OperatorTestContext context)
    {
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Concurrent file owner",
            [], [], [], [], OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(
            await OperatorGraphMapTestHelper.Save(context, graph, [], 0));
        return graph;
    }

    private static async Task TryWriteFile(
        OperatorTestContext writer, Guid parentId, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        var content = new byte[] { 1, 2, 3 };
        try
        {
            var id = await writer.ModuleFiles.Add(new IModuleFiles.Upload(
                OperatorFileTypes.GraphFiles, "race.bin", "application/octet-stream", content));
            await writer.ModuleFiles.Attach(OperatorFileTypes.GraphFiles, parentId, [id]);
            await transaction.CommitAsync();
        }
        catch (Exception exception) when (IsSerializationFailure(exception))
        {
            await transaction.RollbackAsync();
            writer.ChangeTracker.Clear();
        }
    }

    private static async Task<bool> CheckLiveParent(
        OperatorTestContext writer, VersionedKey<Guid> graphId, TaskCompletionSource started)
    {
        started.TrySetResult();
        await using var transaction = await writer.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        var live = await ((IOperatorContext)writer).InDeletionState(writer.OperatorGraphs, DeletionState.Active)
            .OfVersion(graphId).AnyAsync();
        await transaction.RollbackAsync();
        return live;
    }

    private static bool IsSerializationFailure(Exception exception) =>
        exception switch
        {
            DbException { SqlState: "40001" } => true,
            DbUpdateException { InnerException: { } inner } => IsSerializationFailure(inner),
            _ => false
        };

    private static async Task AssertNoLiveParentOrFiles(OperatorTestContext context, Guid parentId)
    {
        context.ChangeTracker.Clear();
        using (context.SoftDelete.IncludeDeleted())
        {
            Assert.False(await context.OperatorGraphs.OfKey(parentId).AnyAsync());
        }
        Assert.Empty(await context.VfsFiles.IgnoreQueryFilters()
            .Where(file => file.Type == OperatorFileTypes.GraphFiles && file.ParentId == parentId)
            .ToListAsync());
    }

    private sealed class PausingModuleFiles(IModuleFiles inner) : IModuleFiles
    {
        private int _pause = 1;

        public Task<Guid> Add(IModuleFiles.Upload upload, CancellationToken cancellationToken = default) =>
            inner.Add(upload, cancellationToken);

        public Task Attach(
            string type, Guid parentId, IReadOnlyCollection<Guid> keys, CancellationToken cancellationToken = default) =>
            inner.Attach(type, parentId, keys, cancellationToken);

        public async Task DeleteScoped(string type, Guid parentId, CancellationToken cancellationToken = default)
        {
            await inner.DeleteScoped(type, parentId, cancellationToken);
            if (Interlocked.Exchange(ref _pause, 0) == 1)
            {
                Ready.TrySetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }
        }

        public Task<bool> DeleteScopedFile(string type, Guid parentId, Guid key, CancellationToken cancellationToken = default) =>
            inner.DeleteScopedFile(type, parentId, key, cancellationToken);

        public Task<bool> Exists(string type, Guid key, CancellationToken cancellationToken = default) =>
            inner.Exists(type, key, cancellationToken);

        public Task<Option<IModuleFiles.FileContent>> Open(
            string type, Guid key, CancellationToken cancellationToken = default) =>
            inner.Open(type, key, cancellationToken);

        public Task<PagedResult<IModuleFiles.FileMetadata>> ListScoped(
            string type, Guid parentId, Flipper flipper, CancellationToken cancellationToken = default) =>
            inner.ListScoped(type, parentId, flipper, cancellationToken);

        public Task<Option<IModuleFiles.FileMetadata>> GetScoped(
            string type, Guid parentId, Guid key, CancellationToken cancellationToken = default) =>
            inner.GetScoped(type, parentId, key, cancellationToken);

        public Task<Option<IModuleFiles.FileContent>> OpenScoped(
            string type, Guid parentId, Guid key, CancellationToken cancellationToken = default) =>
            inner.OpenScoped(type, parentId, key, cancellationToken);

        public Task<Option<IModuleFiles.FileContent>> OpenScoped(
            string type, Guid parentId, Guid key, int maximumBytes, CancellationToken cancellationToken = default) =>
            inner.OpenScoped(type, parentId, key, maximumBytes, cancellationToken);

        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
