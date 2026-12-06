using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database;
using Behind.Core.Database.Postgres;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Migrator;
using Behind.Operator.Database.Postgres;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using System.Collections.Immutable;
using Behind.Web.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

[Trait("Category", "Integration")]
public sealed class OperatorDatabasePostgresIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StandaloneMigratorAppliesOnlyOperatorSchemaToPostgres(bool populated)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "operator-migrator").Build();
        await postgres.StartAsync();
        var directory = Directory.CreateTempSubdirectory("behind-operator-migrator-").FullName;
        try
        {
            var connection = postgres.GetConnectionString();
            await using var context = new OperatorContextPostgres(new DbContextOptionsBuilder<OperatorContextPostgres>()
                .UseNpgsql(connection, provider =>
                    provider.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
            if (populated)
            {
                await context.Database.ExecuteSqlRawAsync(
                    """CREATE TABLE "ExistingContent" ("Value" text NOT NULL); INSERT INTO "ExistingContent" VALUES ('keep');""");
            }
            var config = await OperatorMigratorTests.CreateConfiguration(directory, "Postgres", connection);
            string[] arguments =
            [
                "--config", config, "--Database:Provider", "Postgres", "--Database:Key", "OperatorTest",
                "--ConnectionStrings:OperatorTest", connection
            ];
            await OperatorMigrator.RunAsync(arguments);
            await OperatorMigrator.RunAsync(arguments);
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
            Assert.False(context.Database.HasPendingModelChanges());
            var tables = await context.Database.SqlQueryRaw<string>(
                """SELECT table_name AS "Value" FROM information_schema.tables WHERE table_schema = 'public'""")
                .ToListAsync();
            Assert.Contains("OperatorGraphs", tables);
            Assert.Contains("OperatorEntities", tables);
            Assert.Contains("OperatorRuns", tables);
            Assert.Contains("__operatorMigrationsHistory", tables);
            Assert.DoesNotContain("Users", tables);
            Assert.DoesNotContain("ActiveVersions", tables);
            Assert.DoesNotContain("__EFMigrationsHistory", tables);
            if (populated)
            {
                Assert.Equal("keep", await context.Database.SqlQueryRaw<string>(
                    """SELECT "Value" FROM "ExistingContent" """).SingleAsync());
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MigrationsAndRevisionCommandsPreserveFreshAndExistingDatabases(bool populated)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "operator-database").Build();
        await postgres.StartAsync();
        await using var core = new CoreContextPostgres(new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options);
        await core.Database.MigrateAsync();
        await using var versioning = new VersioningContextPostgres(
            new DbContextOptionsBuilder<VersioningContextPostgres>().UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(VersioningContextPostgres.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();
        if (populated)
        {
            await OperatorDatabaseTests.SeedExistingContent(core);
        }
        await using var migration = new OperatorContextPostgres(new DbContextOptionsBuilder<OperatorContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        if (populated)
        {
            await OperatorEntityPersistenceTests.SeedLegacySchema(migration);
        }
        await migration.Database.MigrateAsync();
        if (populated)
        {
            await OperatorEntityPersistenceTests.AssertLegacyPreserved(migration);
        }
        await using var context = new OperatorTestContext(new DbContextOptionsBuilder<OperatorTestContext>()
            .UseNpgsql(postgres.GetConnectionString()).Options);

        await OperatorEntityPersistenceTests.ExerciseEntities(context);
        await OperatorDataPersistenceTests.ExerciseDataStorage(context);
        await ExerciseConcurrentDatasetSaves(postgres.GetConnectionString(), context);
        await ExerciseConcurrentEntitySaves(postgres.GetConnectionString());
        await OperatorDatabaseTests.ExercisePersistence(context);
        await OperatorWebApiTests.ExerciseGraphEndpoints(context);
        await OperatorWebApiTests.ExerciseDraftMapValidation(context);
        await OperatorEntityPersistenceTests.ExerciseGraphMaps(context);
        await OperatorManualExecutionHttpTests.ExerciseScheduledGraph(context);
        await OperatorManualExecutionHttpTests.ExerciseUploadSite(context);
        await OperatorManualExecutionHttpTests.ExerciseMappedSchedule(context);
        await OperatorManualExecutionHttpTests.ExerciseDatasetGraph(context);
        await OperatorManualExecutionHttpTests.ExerciseNestedScopes(context);
        await OperatorReportTests.ExerciseReports(context);
        await OperatorReportRetentionTests.ExerciseRetention(context);
        await OperatorFileLifecycleConcurrencyTests.ExercisePostgres(postgres.GetConnectionString());
        await ExerciseRetentionRace(postgres.GetConnectionString(), context);
        var modules = OperatorWebApiTests.WebModules();
        await using var web = new WebContextPostgres(new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options, modules);
        Assert.True(await web.OperatorGraphs.AnyAsync());
        await migration.Database.MigrateAsync();

        Assert.Empty(await migration.Database.GetPendingMigrationsAsync());
        Assert.False(migration.Database.HasPendingModelChanges());
        if (populated)
        {
            Assert.Equal("Existing content", (await core.ContentAgeOptions.SingleAsync(item => item.Age == 99)).Name);
        }
    }

    private static async Task ExerciseConcurrentEntitySaves(string connectionString)
    {
        var options = new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(connectionString).Options;
        await using var first = new OperatorTestContext(options);
        await using var second = new OperatorTestContext(options);
        var document = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Concurrent",
            new OperatorPortDefinition(OperatorDataType.Text, false));
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorEntityCommands(first, first.RunStorage).Save(document, 0));
        first.ChangeTracker.Clear();
        var revision = document with { Id = new VersionedKey<Guid>(document.Id.Key, 2) };
        var results = await Task.WhenAll(
            new OperatorEntityCommands(first, first.RunStorage).Save(revision with { Name = "First" }, 1),
            new OperatorEntityCommands(second, second.RunStorage).Save(revision with { Name = "Second" }, 1));
        Assert.Single(results, result => result is VersionedSaveResult.Saved);
        Assert.Single(results, result => result is VersionedSaveResult.VersionConflict);
        Assert.Equal(2, await first.OperatorEntities.OfKey(document.Id.Key).CountAsync());
    }

    private static async Task ExerciseRetentionRace(string connectionString, OperatorTestContext owner)
    {
        var child = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Child", [], [], [], [],
            OperatorErrorPolicy.Stop, None);
        var invocation = new OperatorSubgraphInvocation(Guid.NewGuid(), "Child", child.Id,
            ImmutableDictionary<string, OperatorInput>.Empty, ImmutableDictionary<string, string>.Empty, None);
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Root", [], [], [], [],
            OperatorErrorPolicy.Stop, None) { Subgraphs = [invocation] };
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(owner, graph, [child], 0));
        var run = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph,
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "race", DateTimeOffset.UtcNow))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var commands = new OperatorRunCommands(owner, owner.RunStorage, owner.ModuleFiles);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(run, 0));
        var terminal = run.Advance().Bind(value => value.Advance()).Bind(value => value.Complete(None))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(terminal with { Id = run.Id with { Version = 2 } }, 1));
        var childRun = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), child, run.Context)
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)
            with { Scope = new OperatorRunScope(run.Id.Key, [invocation.Id]) };
        var options = new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(connectionString).Options;
        await using var purger = new OperatorTestContext(options);
        await using var writer = new OperatorTestContext(options);
        var order = new PausedCreationOrder(new ModuleCreationOrder(purger), run.Id.Key);
        var retention = new OperatorReportRetention(purger, owner.RunStorage,
            new OperatorRunCommands(purger, owner.RunStorage, purger.ModuleFiles), order);
        var cleanup = retention.Purge(DateTimeOffset.UtcNow.AddMinutes(1), 1);
        await order.Paused.Task.WaitAsync(TimeSpan.FromSeconds(30));
        try
        {
            Assert.IsType<VersionedSaveResult.Saved>(
                await new OperatorRunCommands(writer, owner.RunStorage, writer.ModuleFiles).Save(childRun, 0));
        }
        finally
        {
            order.Resume.TrySetResult();
        }
        try
        {
            await cleanup;
        }
        catch (Npgsql.PostgresException exception) when (exception.SqlState == "40001")
        {
        }
        catch (DbUpdateException exception) when (exception.InnerException is Npgsql.PostgresException { SqlState: "40001" })
        {
        }
        owner.ChangeTracker.Clear();
        using (owner.SoftDelete.IncludeDeleted())
        {
            Assert.True(await owner.OperatorRuns.OfKey(run.Id.Key).AnyAsync());
            Assert.True(await owner.OperatorRuns.OfKey(childRun.Id.Key).AnyAsync());
        }
    }

    private sealed class PausedCreationOrder(IModuleCreationOrder inner, Guid root) : IModuleCreationOrder
    {
        private int _calls;
        public TaskCompletionSource Paused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IOrderedQueryable<TEntity> NewestFirst<TEntity>(IQueryable<TEntity> source) where TEntity : class =>
            inner.NewestFirst(source);

        public async Task<IReadOnlyDictionary<Guid, DateTimeOffset?>> CreatedAtAsync<TEntity>(
            IReadOnlyCollection<Guid> keys, CancellationToken cancellationToken = default) where TEntity : class
        {
            var dates = await inner.CreatedAtAsync<TEntity>(keys.Where(key => key == root).ToArray(), cancellationToken);
            if (Interlocked.Increment(ref _calls) == 2)
            {
                Paused.TrySetResult();
                await Resume.Task.WaitAsync(cancellationToken);
            }
            return dates;
        }
    }

    private static async Task ExerciseConcurrentDatasetSaves(string connectionString, OperatorTestContext owner)
    {
        var model = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Concurrent data",
            new OperatorDataModelDefinition([new OperatorDataField("id", OperatorDataType.Text, true, true)]));
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorEntityCommands(owner, owner.RunStorage).Save(model, 0));
        var options = new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(connectionString).Options;
        await using var first = new OperatorTestContext(options);
        await using var second = new OperatorTestContext(options);
        var values = ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorText("same-id"));
        var results = await Task.WhenAll(
            new OperatorDataCommands(first, owner.DataStorage).Save(model.Id, values),
            new OperatorDataCommands(second, owner.DataStorage).Save(model.Id, values));
        Assert.All(results, result => Assert.True(result is OperatorDataSaveResult.Saved or OperatorDataSaveResult.Conflict));
        Assert.Single(results.OfType<OperatorDataSaveResult.Saved>(), result => result.Changed);
        owner.ChangeTracker.Clear();
        Assert.Single(await owner.OperatorDataKeys.Where(item => item.ModelKey == model.Id.Key).ToListAsync());
        Assert.Single(await owner.OperatorDataRecords.Where(item => item.ModelKey == model.Id.Key).ToListAsync());
    }
}
