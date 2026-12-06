using System.Collections.Immutable;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorReportRetentionTests
{
    [Fact]
    public async Task RetentionRemovesOnlyExpiredCompleteGroups()
    {
        await using var database = await OperatorManualExecutionHttpTests.TestDatabase.Create();
        await ExerciseRetention(database.Context);
    }

    internal static async Task ExerciseRetention(OperatorTestContext context)
    {
        var child = Graph("Child");
        var invocation = new OperatorSubgraphInvocation(Guid.NewGuid(), "Child", child.Id,
            ImmutableDictionary<string, OperatorInput>.Empty, ImmutableDictionary<string, string>.Empty, None);
        var graph = Graph("Root") with { Subgraphs = [invocation] };
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, graph, [child], 0));
        var commands = new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles);
        var run = Start(graph);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(run, 0));
        var fileKey = Guid.NewGuid();
        AddRunFile(context, fileKey, 1, run.Id.Key);
        AddRunFile(context, fileKey, 2, run.Id.Key);
        await context.SaveChangesAsync();
        var nested = Start(child) with { Context = run.Context, Scope = new OperatorRunScope(run.Id.Key, [invocation.Id]) };
        var finishedChild = Complete(nested);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(finishedChild, 0));
        var finished = Complete(run) with { Id = run.Id with { Version = 2 } };
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(finished, 1));

        var active = Start(graph);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(active, 0));
        var incomplete = Start(graph);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(incomplete, 0));
        var runningChild = Start(child) with
        {
            Context = incomplete.Context, Scope = new OperatorRunScope(incomplete.Id.Key, [invocation.Id])
        };
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(runningChild, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(
            Complete(incomplete) with { Id = incomplete.Id with { Version = 2 } }, 1));
        context.ChangeTracker.Clear();

        var retention = new OperatorReportRetention(context, context.RunStorage, commands,
            new TestCreationOrder(new ModuleCreationOrder(context), [run.Id.Key, incomplete.Id.Key]));
        Assert.Equal(0, await retention.Purge(DateTimeOffset.UtcNow.AddDays(-1), 10));
        Assert.Equal(2, await context.VfsFiles.OfKey(fileKey).CountAsync());
        Assert.Equal(1, await retention.Purge(DateTimeOffset.UtcNow.AddMinutes(1), 1));
        Assert.Empty(await context.VfsFiles.OfKey(fileKey).ToListAsync());
        Assert.True(await context.OperatorRuns.OfKey(incomplete.Id.Key).AnyAsync());
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(
            Complete(runningChild) with { Id = runningChild.Id with { Version = 2 } }, 1));
        Assert.Equal(1, await retention.Purge(DateTimeOffset.UtcNow.AddMinutes(1), 1));
        using (context.SoftDelete.IncludeDeleted())
        {
            Assert.False(await context.OperatorRuns.OfKey(run.Id.Key).AnyAsync());
            Assert.False(await context.OperatorRuns.OfKey(nested.Id.Key).AnyAsync());
            Assert.True(await context.OperatorRuns.OfKey(active.Id.Key).AnyAsync());
            Assert.False(await context.OperatorRuns.OfKey(incomplete.Id.Key).AnyAsync());
            Assert.False(await context.OperatorRuns.OfKey(runningChild.Id.Key).AnyAsync());
        }
    }

    private static OperatorGraph Graph(string name) =>
        new(new VersionedKey<Guid>(Guid.NewGuid(), 1), name, [], [], [], [], OperatorErrorPolicy.Stop, None);

    private static OperatorRun Start(OperatorGraph graph) =>
        OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph,
                new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "retention-test", DateTimeOffset.UtcNow))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);

    private static OperatorRun Complete(OperatorRun run) =>
        run.Advance().Bind(value => value.Advance()).Bind(value => value.Complete(None))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);

    private static void AddRunFile(OperatorTestContext context, Guid key, long version, Guid parentId)
    {
        var file = new VfsFile(OperatorFileTypes.RunFiles, $"{key:N}.bin", "application/octet-stream", 1, parentId);
        context.VfsFiles.Add(file);
        context.Entry(file).StampVersionedKey(key, version);
    }

    private sealed class TestCreationOrder(IModuleCreationOrder inner, Guid[] retainedKeys) : IModuleCreationOrder
    {
        public IOrderedQueryable<TEntity> NewestFirst<TEntity>(IQueryable<TEntity> source) where TEntity : class =>
            inner.NewestFirst(source);

        public Task<IReadOnlyDictionary<Guid, DateTimeOffset?>> CreatedAtAsync<TEntity>(
            IReadOnlyCollection<Guid> keys, CancellationToken cancellationToken = default) where TEntity : class =>
            inner.CreatedAtAsync<TEntity>(keys.Where(retainedKeys.Contains).ToArray(), cancellationToken);
    }
}
