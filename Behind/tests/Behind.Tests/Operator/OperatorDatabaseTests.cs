using System.Collections.Immutable;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Common.Storage;
using Behind.Common.WebApi.Security;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Converters;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Behind.Tests.Helpers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Tests.Operator;

public sealed class OperatorDatabaseTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqliteMigrationsAndRevisionCommandsWorkInFlattenedDatabase(bool populated)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var core = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await core.Database.MigrateAsync();
        await using var versioning = new VersioningContextSqlite(
            new DbContextOptionsBuilder<VersioningContextSqlite>().UseSqlite(connection,
                sqlite => sqlite.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();
        if (populated)
        {
            await SeedExistingContent(core);
        }
        await using var migration = new OperatorContextSqlite(
            new DbContextOptionsBuilder<OperatorContextSqlite>().UseSqlite(connection,
                sqlite => sqlite.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        await migration.Database.MigrateAsync();
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connection).Options);

        await ExercisePersistence(context);
        await migration.Database.MigrateAsync();

        Assert.Empty(await migration.Database.GetPendingMigrationsAsync());
        Assert.False(migration.Database.HasPendingModelChanges());
        if (populated)
        {
            Assert.Equal("Existing content", (await core.ContentAgeOptions.SingleAsync(item => item.Age == 99)).Name);
        }
    }

    [Fact]
    public void RunCodecPreservesClassificationDiagnosticsAndRejectsMissingState()
    {
        var graph = Graph("Classified") with
        {
            Classification = Some(new OperatorClassification(
                new OperatorLiteralInput(new OperatorList([])), new OperatorLiteralInput(new OperatorList([])), ["id"], []))
        };
        var initial = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph,
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "classification", DateTimeOffset.UtcNow))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var report = new OperatorClassificationReport(
            [new OperatorClassifiedItem("key", OperatorClassificationStatus.Missing, "missing")],
            [new OperatorRuleViolation(graph.Nodes[0].Id, "key", "rule failed")]) { IsComplete = false };
        var classified = initial.Advance().Bind(value => value.Advance()).Bind(value => value.Advance())
            .Bind(value => value.Complete(Some(report)))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var failed = initial.Terminate(OperatorRunStatus.Failed,
                new OperatorDiagnostic("test.failure", "Failed", Some(graph.Nodes[0].Id)))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        foreach (var state in new[] { classified, failed })
        {
            var json = OperatorRunValueConverter.Serialize(state);
            Assert.Equal(json, OperatorRunValueConverter.Serialize(OperatorRunValueConverter.Deserialize(json)));
        }
        Assert.Throws<JsonException>(() => OperatorRunValueConverter.Deserialize("{}"));
    }

    [Fact]
    public async Task DatabaseRegistrationAndRawCatalogUseSharedModuleMechanisms()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connection).Options);
        var services = new ServiceCollection();
        services.AddScoped<IUnitOfWork>(_ => context);
        services.AddSingleton(context.RunStorage);
        services.AddSingleton(context.ModuleFiles);
        services.AddOperatorDatabase();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.Same(context, scope.ServiceProvider.GetRequiredService<IOperatorContext>());
        Assert.IsType<OperatorGraphCommands>(scope.ServiceProvider.GetRequiredService<OperatorGraphCommands>());
        Assert.IsType<OperatorEntityCommands>(scope.ServiceProvider.GetRequiredService<OperatorEntityCommands>());
        Assert.IsType<OperatorRunCommands>(scope.ServiceProvider.GetRequiredService<OperatorRunCommands>());
        Assert.IsType<OperatorAuditLabelSource>(Assert.Single(
            scope.ServiceProvider.GetServices<IAuditLabelSource>()));
        foreach (var (name, column) in new[] { ("OperatorGraphs", "DocumentJson"), ("OperatorEntities", "DocumentJson"), ("OperatorRuns", "StateJson"),
                     ("OperatorDataRecords", "ProtectedValues") })
        {
            var table = context.FindRawTable(name).Match(
                () => throw new InvalidOperationException("An Operator raw table is required."), value => value);
            Assert.Equal(new[] { "Key", "Version" }, table.KeyColumns.Select(key => key.Name));
            Assert.True(context.IsReadOnly(table));
            Assert.True(table.FindColumn(column).Match(
                () => throw new InvalidOperationException("A payload column is required."), value => value.IsSensitive));
        }
        var keys = context.FindRawTable("OperatorDataKeys").Match(
            () => throw new InvalidOperationException("The Operator data key table is required."), value => value);
        Assert.True(context.IsReadOnly(keys));
        Assert.True(keys.FindColumn("ProtectedKey").Match(() => false, value => value.IsSensitive));
        var records = context.FindRawTable("OperatorDataRecords").Match(
            () => throw new InvalidOperationException("The Operator data record table is required."), value => value);
        Assert.True(records.FindColumn("IdentityFingerprint").Match(() => false, value => value.IsSensitive));
        Assert.True(records.FindColumn("DataFingerprint").Match(() => false, value => value.IsSensitive));
    }

    internal static async Task SeedExistingContent(AbstractCoreContext context)
    {
        var item = new ContentAgeOption(99, "Existing content");
        await context.ContentAgeOptions.AddAsync(item);
        context.Entry(item).StampVersionedKey(Guid.NewGuid(), 1);
        await context.SaveChangesAsync();
    }

    internal static async Task ExercisePersistence(OperatorTestContext context)
    {
        var grandchild = Graph("Grandchild");
        var child = Graph("Child") with { Subgraphs = [Invocation(grandchild)] };
        var root = Graph("Root") with { Subgraphs = [Invocation(child), Invocation(child)] };
        var graphs = new OperatorGraphCommands(context, context.ModuleFiles);
        var runs = new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles);
        var before = DateTimeOffset.UtcNow;

        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, root, [child, grandchild], 0));
        Assert.Equal(3, await context.OperatorGraphs.CountAsync());
        Assert.Equal(3, await context.AuditLogEntries.CountAsync(item => item.EntityName == nameof(OperatorGraphRecord)));
        var graphFileKey = Guid.NewGuid();
        AddVfsFile(context, graphFileKey, 1, OperatorFileTypes.GraphFiles, root.Id.Key);
        AddVfsFile(context, graphFileKey, 2, OperatorFileTypes.GraphFiles, root.Id.Key);
        var retainedGraphFileKey = Guid.NewGuid();
        AddVfsFile(context, retainedGraphFileKey, 1, OperatorFileTypes.GraphFiles, root.Id.Key);
        AddVfsFile(context, retainedGraphFileKey, 2, OperatorFileTypes.GraphFiles, Guid.NewGuid());
        var otherTypeFileKey = Guid.NewGuid();
        AddVfsFile(context, otherTypeFileKey, 1, "OtherOperatorFiles", root.Id.Key);
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        var stored = await context.OperatorGraphs.OfVersion(root.Id).SingleAsync();
        Assert.Equal(root.Id, stored.Id);
        Assert.IsType<OperatorGraphMapDocument>(stored.Content);
        var independentChild = await context.OperatorGraphs.OfVersion(child.Id).SingleAsync();
        Assert.Equal(grandchild.Id, Assert.Single(Assert.IsType<OperatorGraphMapDocument>(independentChild.Content).Graph.Subgraphs).ChildGraphId);

        var run = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), root,
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "database-test",
                new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.FromHours(2))))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.IsType<VersionedSaveResult.Saved>(await runs.Save(run, 0));
        var runFileKey = Guid.NewGuid();
        AddVfsFile(context, runFileKey, 1, OperatorFileTypes.RunFiles, run.Id.Key);
        AddVfsFile(context, runFileKey, 2, OperatorFileTypes.RunFiles, run.Id.Key);
        await context.SaveChangesAsync();
        var executed = run.Advance()
            .Bind(value => value.Advance())
            .Bind(value => value.Record(new OperatorNodeOutcome(root.Nodes[0].Id, OperatorStage.Execution,
                OperatorNodeStatus.Succeeded,
                ImmutableDictionary<string, OperatorValue>.Empty.Add("result",
                    new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                        .Add("items", new OperatorList([new OperatorText("result"), new OperatorBoolean(true)]))
                        .Add("secret", new OperatorSecretReference("vault", "test-reference"))
                        .Add("clock", new OperatorDateTime(run.Context.Clock)))),
                None)))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)
            with { Id = new VersionedKey<Guid>(run.Id.Key, 2) };
        Assert.IsType<VersionedSaveResult.Saved>(await runs.Save(executed, 1));
        var altered = executed with
        {
            Id = new VersionedKey<Guid>(run.Id.Key, 3),
            Outcomes = [executed.Outcomes[0] with
            {
                Outputs = ImmutableDictionary<string, OperatorValue>.Empty.Add("result", new OperatorText("changed"))
            }]
        };
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(altered, 2));
        var completed = executed.Complete(None)
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)
            with { Id = new VersionedKey<Guid>(run.Id.Key, 3) };
        Assert.IsType<VersionedSaveResult.Saved>(await runs.Save(completed, 2));

        var updated = root with { Id = new VersionedKey<Guid>(root.Id.Key, 2), Name = "Updated root" };
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, updated, [child, grandchild], 1));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await OperatorGraphMapTestHelper.Save(context, updated, [child, grandchild], 1));
        Assert.Equal(4, await context.OperatorGraphs.CountAsync());
        context.ChangeTracker.Clear();
        var storedRun = await context.OperatorRuns.OfVersion(completed.Id).SingleAsync();
        var savedState = context.ReadRun(storedRun);
        Assert.Equal(completed.Id, savedState.Id);
        Assert.Equal(root.Id, savedState.GraphId);
        Assert.Equal(OperatorRunValueConverter.Serialize(completed), OperatorRunValueConverter.Serialize(savedState));
        Assert.StartsWith("operator-run:v1:", storedRun.State);
        Assert.DoesNotContain("test-reference", storedRun.State);
        Assert.Equal(3, await context.OperatorRuns.OfKey(run.Id.Key).CountAsync());
        Assert.Equal(OperatorRunStatus.Running, context.ReadRun(await context.OperatorRuns.OfVersion(run.Id).SingleAsync()).Status);

        var childRun = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), child, run.Context)
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)
            with { Scope = new OperatorRunScope(run.Id.Key, [root.Subgraphs[0].Id]) };
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(
            childRun with { Scope = new OperatorRunScope(run.Id.Key, [Guid.NewGuid()]) }, 0));
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(
            childRun with { Scope = new OperatorRunScope(Guid.NewGuid(), [root.Subgraphs[0].Id]) }, 0));
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(
            childRun with { Scope = new OperatorRunScope(run.Id.Key, []) }, 0));
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(
            childRun with { Context = childRun.Context with { CorrelationId = "different" } }, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await runs.Save(childRun, 0));
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(childRun with
        {
            Id = new VersionedKey<Guid>(childRun.Id.Key, 2),
            Scope = new OperatorRunScope(run.Id.Key, [root.Subgraphs[1].Id])
        }, 1));
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(childRun with
        {
            Id = new VersionedKey<Guid>(childRun.Id.Key, 2),
            Scope = null
        }, 1));
        context.ChangeTracker.Clear();
        var savedChild = context.ReadRun(await context.OperatorRuns.OfVersion(childRun.Id).SingleAsync());
        Assert.NotNull(savedChild.Scope);
        Assert.Equal(run.Id.Key, savedChild.Scope.RootRunId);
        Assert.Equal(new[] { root.Subgraphs[0].Id }, savedChild.Scope.InvocationPath);
        var invalid = updated with { Id = new VersionedKey<Guid>(root.Id.Key, 3) };
        var unavailable = Graph("Unavailable");
        var missingChild = invalid with { Subgraphs = [Invocation(unavailable)] };
        Assert.IsType<VersionedSaveResult.Rejected>(
            await OperatorGraphMapTestHelper.Save(context, missingChild, [], 2));
        var changedChild = child with { Name = "Conflicting child" };
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await OperatorGraphMapTestHelper.Save(context, invalid, [changedChild, grandchild], 2));
        Assert.False(await context.OperatorGraphs.OfVersion(invalid.Id).AnyAsync());
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(
            completed with { Id = new VersionedKey<Guid>(run.Id.Key, 4), GraphId = updated.Id }, 3));
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(
            run with { Id = new VersionedKey<Guid>(run.Id.Key, 4) }, 3));
        Assert.IsType<VersionedSaveResult.Rejected>(await runs.Save(
            run with { Id = new VersionedKey<Guid>(Guid.NewGuid(), 1), GraphId = new VersionedKey<Guid>(Guid.NewGuid(), 1) }, 0));

        var source = new OperatorAuditLabelSource(context);
        var labels = await context.ResolveAuditLabelsAsync([root.Id.Key, run.Id.Key], [source]);
        Assert.Equal("Updated root", labels.Label(root.Id.Key.ToString()));
        Assert.Equal("Run of Root", labels.Label(run.Id.Key.ToString()));
        var audits = await context.AuditLogEntries.Where(item =>
            item.EntityName == nameof(OperatorGraphRecord) || item.EntityName == nameof(OperatorRunRecord)).ToListAsync();
        Assert.All(audits, audit =>
        {
            Assert.IsType<AuditLogEntry.Created>(audit.Action);
            Assert.Equal(TimeSpan.Zero, audit.Timestamp.Offset);
            Assert.InRange(audit.Timestamp, before, DateTimeOffset.UtcNow);
        });

        Assert.True(await runs.Delete(run.Id.Key));
        Assert.Equal(HardDeleteResult.Rejected, await runs.HardDelete(run.Id.Key));
        Assert.True(await runs.Restore(run.Id.Key));
        Assert.True(await runs.Delete(childRun.Id.Key));
        Assert.True(await runs.Delete(run.Id.Key));
        Assert.Equal(HardDeleteResult.Rejected, await runs.HardDelete(run.Id.Key));
        Assert.True(await runs.Restore(run.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await runs.HardDelete(childRun.Id.Key));
        Assert.True(await graphs.Delete(root.Id.Key));
        Assert.False(await context.OperatorGraphs.OfKey(root.Id.Key).AnyAsync());
        Assert.IsType<VersionedSaveResult.Rejected>(await OperatorGraphMapTestHelper.Save(context, invalid, [child, grandchild], 0));
        Assert.IsType<VersionedSaveResult.NotFound>(await OperatorGraphMapTestHelper.Save(context, invalid, [child, grandchild], 2));
        Assert.Equal(HardDeleteResult.Rejected, await graphs.HardDelete(root.Id.Key));
        Assert.Equal(2, await context.VfsFiles.OfKey(graphFileKey).CountAsync());
        Assert.True(await graphs.Restore(root.Id.Key));
        Assert.Equal(2, await context.OperatorGraphs.OfKey(root.Id.Key).CountAsync());
        Assert.True(await graphs.Delete(child.Id.Key));
        Assert.Equal(HardDeleteResult.Rejected, await graphs.HardDelete(child.Id.Key));
        Assert.True(await graphs.Restore(child.Id.Key));
        Assert.True(await runs.Delete(run.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await runs.HardDelete(run.Id.Key));
        Assert.Empty(await context.VfsFiles.OfKey(runFileKey).ToListAsync());
        Assert.True(await graphs.Delete(root.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await graphs.HardDelete(root.Id.Key));
        Assert.Empty(await context.VfsFiles.OfKey(graphFileKey).ToListAsync());
        Assert.Equal(2, await context.VfsFiles.OfKey(retainedGraphFileKey).CountAsync());
        Assert.Equal(1, await context.VfsFiles.OfKey(otherTypeFileKey).CountAsync());
        Assert.Equal(2, await context.OperatorGraphs.CountAsync());
        await ExerciseDeletionRollback(context);
    }

    private static async Task ExerciseDeletionRollback(OperatorTestContext context)
    {
        var graph = Graph("Rollback graph");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, graph, [], 0));
        var fileKey = Guid.NewGuid();
        AddVfsFile(context, fileKey, 1, OperatorFileTypes.GraphFiles, graph.Id.Key);
        await context.SaveChangesAsync();
        var commands = new OperatorGraphCommands(context, context.ModuleFiles);
        Assert.True(await commands.Delete(graph.Id.Key));

        if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            await using var weakTransaction = await context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => commands.HardDelete(graph.Id.Key));
            await weakTransaction.RollbackAsync();
        }
        context.ChangeTracker.Clear();
        Assert.Equal(1, await context.VfsFiles.OfKey(fileKey).CountAsync());

        var failingFiles = Substitute.For<IModuleFiles>();
        failingFiles.DeleteScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => DeleteThenFail(
                call.ArgAt<string>(0), call.ArgAt<Guid>(1), call.ArgAt<CancellationToken>(2)));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new OperatorGraphCommands(context, failingFiles).HardDelete(graph.Id.Key));
        context.ChangeTracker.Clear();
        using (context.SoftDelete.IncludeDeleted())
        {
            Assert.True(await context.OperatorGraphs.OfKey(graph.Id.Key).AnyAsync());
        }
        Assert.Equal(1, await context.VfsFiles.OfKey(fileKey).CountAsync());
        await context.ContentStore.DidNotReceive().Delete(Arg.Any<string>(), Arg.Any<CancellationToken>());
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(graph.Id.Key));
        Assert.Empty(await context.VfsFiles.OfKey(fileKey).ToListAsync());
        await ExerciseRunIsolation(context);

        async Task DeleteThenFail(string type, Guid parentId, CancellationToken cancellationToken)
        {
            await context.ModuleFiles.DeleteScoped(type, parentId, cancellationToken);
            throw new InvalidOperationException("Simulated failure after transactional VFS cleanup.");
        }
    }

    private static async Task ExerciseRunIsolation(OperatorTestContext context)
    {
        var graph = Graph("Run isolation");
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, graph, [], 0));
        var run = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph,
                new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "hard-delete-isolation", DateTimeOffset.UtcNow))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var commands = new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(run, 0));
        Assert.True(await commands.Delete(run.Id.Key));
        if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            await using var weakTransaction = await context.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => commands.HardDelete(run.Id.Key));
            await weakTransaction.RollbackAsync();
        }
        context.ChangeTracker.Clear();
        using (context.SoftDelete.IncludeDeleted())
        {
            Assert.True(await context.OperatorRuns.OfKey(run.Id.Key).AnyAsync());
        }
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(run.Id.Key));
        Assert.True(await new OperatorGraphCommands(context, context.ModuleFiles).Delete(graph.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted,
            await new OperatorGraphCommands(context, context.ModuleFiles).HardDelete(graph.Id.Key));
    }

    private static void AddVfsFile(
        OperatorTestContext context, Guid key, long version, string type, Guid parentId)
    {
        var file = new VfsFile(type, $"{key:N}.bin", "application/octet-stream", 1, parentId);
        context.VfsFiles.Add(file);
        context.Entry(file).StampVersionedKey(key, version);
    }

    private static OperatorGraph Graph(string name) =>
        new(new VersionedKey<Guid>(Guid.NewGuid(), 1), name,
            [new OperatorNode(Guid.NewGuid(), "Node", new OperatorCapabilityReference("test.node", new Version(1, 0)),
                ImmutableDictionary<string, OperatorInput>.Empty, None)],
            [],
            [new OperatorFixture(Guid.NewGuid(), "Values", new OperatorList(
                [new OperatorNumber(12.5m), new OperatorTextList(["one", "two"]),
                    new OperatorSecretReference("vault", "test-reference")]))],
            [], OperatorErrorPolicy.Stop, None);

    private static OperatorSubgraphInvocation Invocation(OperatorGraph child) =>
        new(Guid.NewGuid(), child.Name, child.Id, ImmutableDictionary<string, OperatorInput>.Empty,
            ImmutableDictionary<string, string>.Empty, None);

}

public sealed class OperatorTestContext(DbContextOptions<OperatorTestContext> options)
    : AbstractCoreContext(options, ModuleCatalog.Create([OperatorDatabase.Module])
        .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)), IOperatorContext
{
    private readonly Lazy<TestRunStorage> _runStorage = new(() => new TestRunStorage());
    private readonly Lazy<IContentStore> _contentStore = new(() =>
    {
        var store = Substitute.For<IContentStore>();
        store.Write(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        store.Copy(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        return store;
    });
    public IOperatorRunStorage RunStorage => _runStorage.Value.Storage;
    public IOperatorDataStorage DataStorage => _runStorage.Value.DataStorage;
    public IModuleFiles ModuleFiles =>
        new ModuleFiles(this, new VfsCommands(this, ContentStore), new VfsQueries(this, ContentStore));
    public IContentStore ContentStore => _contentStore.Value;
    public DbSet<OperatorGraphRecord> OperatorGraphs => Set<OperatorGraphRecord>();
    public DbSet<OperatorEntityRecord> OperatorEntities => Set<OperatorEntityRecord>();
    public DbSet<OperatorRunRecord> OperatorRuns => Set<OperatorRunRecord>();
    public DbSet<OperatorDataKey> OperatorDataKeys => Set<OperatorDataKey>();
    public DbSet<OperatorDataRecord> OperatorDataRecords => Set<OperatorDataRecord>();

    public OperatorRun ReadRun(OperatorRunRecord record)
    {
        var entry = Entry(record);
        return RunStorage.Read(record.State, entry.VersionedId,
            new VersionedKey<Guid>((Guid)entry.Property("GraphKey").CurrentValue!,
                (long)entry.Property("GraphVersion").CurrentValue!));
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        if (_runStorage.IsValueCreated)
        {
            _runStorage.Value.Dispose();
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        if (_runStorage.IsValueCreated)
        {
            _runStorage.Value.Dispose();
        }
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.AddInterceptors(new AuditSaveChangesInterceptor(
            () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System));
    }

    internal sealed class TestRunStorage : IDisposable
    {
        private readonly string _directory = Directory.CreateTempSubdirectory("behind-operator-tests-").FullName;
        private readonly ServiceProvider _provider;

        public TestRunStorage()
        {
            var services = new ServiceCollection();
            services.AddCertificateProtectedDataProtection("Behind.Operator.Tests", Path.Combine(_directory, "keys"),
                Path.Combine(_directory, "certificate.pfx"), "test-password");
            _provider = services.BuildServiceProvider();
            Protection = new OperatorPayloadProtection(_provider);
            Storage = new OperatorRunSnapshotProtection(Protection);
            DataStorage = new OperatorDataProtection(Protection);
        }

        public OperatorPayloadProtection Protection { get; }
        public IOperatorRunStorage Storage { get; }
        public IOperatorDataStorage DataStorage { get; }

        public void Dispose()
        {
            _provider.Dispose();
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        if (Database.IsSqlite())
        {
            modelBuilder.ApplySqliteCoreProviderConventions();
        }
        else
        {
            modelBuilder.ApplyCoreProviderConventions();
        }
    }
}
