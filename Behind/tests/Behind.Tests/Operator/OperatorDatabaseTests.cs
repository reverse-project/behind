using System.Collections.Immutable;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Queries;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Converters;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Behind.Tests.Helpers;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
        services.AddOperatorDatabase();
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        Assert.Same(context, scope.ServiceProvider.GetRequiredService<IOperatorContext>());
        Assert.IsType<OperatorGraphCommands>(scope.ServiceProvider.GetRequiredService<OperatorGraphCommands>());
        Assert.IsType<OperatorRunCommands>(scope.ServiceProvider.GetRequiredService<OperatorRunCommands>());
        Assert.IsType<OperatorAuditLabelSource>(Assert.Single(
            scope.ServiceProvider.GetServices<IAuditLabelSource>()));
        foreach (var (name, column) in new[] { ("OperatorGraphs", "DocumentJson"), ("OperatorRuns", "StateJson") })
        {
            var table = context.FindRawTable(name).Match(
                () => throw new InvalidOperationException("An Operator raw table is required."), value => value);
            Assert.Equal(new[] { "Key", "Version" }, table.KeyColumns.Select(key => key.Name));
            Assert.True(context.IsReadOnly(table));
            Assert.True(table.FindColumn(column).Match(
                () => throw new InvalidOperationException("A payload column is required."), value => value.IsSensitive));
        }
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
        var document = Document(root, [child, grandchild]);
        var graphs = new OperatorGraphCommands(context);
        var runs = new OperatorRunCommands(context);
        var before = DateTimeOffset.UtcNow;

        Assert.IsType<VersionedSaveResult.Saved>(await graphs.Save(document, 0));
        Assert.Equal(3, await context.OperatorGraphs.CountAsync());
        Assert.Equal(3, await context.AuditLogEntries.CountAsync(item => item.EntityName == nameof(OperatorGraphRecord)));
        context.ChangeTracker.Clear();
        var stored = await context.OperatorGraphs.OfVersion(root.Id).SingleAsync();
        Assert.Equal(root.Id, stored.Id);
        Assert.Equal(JsonSerializer.Serialize(document), JsonSerializer.Serialize(stored.Document));
        var independentChild = await context.OperatorGraphs.OfVersion(child.Id).SingleAsync();
        Assert.Equal(grandchild.Id, Assert.Single(independentChild.Document.ChildGraphs).Id);

        var run = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), root,
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "database-test",
                new DateTimeOffset(2026, 12, 5, 10, 0, 0, TimeSpan.FromHours(2))))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.IsType<VersionedSaveResult.Saved>(await runs.Save(run, 0));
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
        Assert.IsType<VersionedSaveResult.Saved>(await graphs.Save(Document(updated, [child, grandchild]), 1));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await graphs.Save(Document(updated, [child, grandchild]), 1));
        Assert.Equal(4, await context.OperatorGraphs.CountAsync());
        context.ChangeTracker.Clear();
        var storedRun = await context.OperatorRuns.OfVersion(completed.Id).SingleAsync();
        Assert.Equal(completed.Id, storedRun.Id);
        Assert.Equal(root.Id, storedRun.State.GraphId);
        Assert.Equal(OperatorRunValueConverter.Serialize(completed), OperatorRunValueConverter.Serialize(storedRun.State));
        Assert.Equal(3, await context.OperatorRuns.OfKey(run.Id.Key).CountAsync());
        Assert.Equal(OperatorRunStatus.Running, (await context.OperatorRuns.OfVersion(run.Id).SingleAsync()).State.Status);

        var invalid = updated with { Id = new VersionedKey<Guid>(root.Id.Key, 3) };
        Assert.IsType<VersionedSaveResult.Rejected>(await graphs.Save(new OperatorGraphDocument(invalid, []), 2));
        var changedChild = child with { Name = "Conflicting child" };
        Assert.IsType<VersionedSaveResult.Rejected>(
            await graphs.Save(Document(invalid, [changedChild, grandchild]), 2));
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

        Assert.True(await graphs.Delete(root.Id.Key));
        Assert.False(await context.OperatorGraphs.OfKey(root.Id.Key).AnyAsync());
        Assert.IsType<VersionedSaveResult.VersionConflict>(await graphs.Save(Document(invalid, [child, grandchild]), 0));
        Assert.IsType<VersionedSaveResult.NotFound>(await graphs.Save(Document(invalid, [child, grandchild]), 2));
        Assert.Equal(HardDeleteResult.Rejected, await graphs.HardDelete(root.Id.Key));
        Assert.True(await graphs.Restore(root.Id.Key));
        Assert.Equal(2, await context.OperatorGraphs.OfKey(root.Id.Key).CountAsync());
        Assert.True(await graphs.Delete(child.Id.Key));
        Assert.Equal(HardDeleteResult.Rejected, await graphs.HardDelete(child.Id.Key));
        Assert.True(await graphs.Restore(child.Id.Key));
        Assert.True(await runs.Delete(run.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await runs.HardDelete(run.Id.Key));
        Assert.True(await graphs.Delete(root.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await graphs.HardDelete(root.Id.Key));
        Assert.Equal(2, await context.OperatorGraphs.CountAsync());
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

    private static OperatorGraphDocument Document(OperatorGraph root, ImmutableArray<OperatorGraph> children) =>
        OperatorGraphDocument.Create(root, children)
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
}

public sealed class OperatorTestContext(DbContextOptions<OperatorTestContext> options)
    : AbstractCoreContext(options, ModuleCatalog.Create([OperatorDatabase.Module])
        .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)), IOperatorContext
{
    public DbSet<OperatorGraphRecord> OperatorGraphs => Set<OperatorGraphRecord>();
    public DbSet<OperatorRunRecord> OperatorRuns => Set<OperatorRunRecord>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        base.OnConfiguring(optionsBuilder);
        optionsBuilder.AddInterceptors(new AuditSaveChangesInterceptor(
            () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System));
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
