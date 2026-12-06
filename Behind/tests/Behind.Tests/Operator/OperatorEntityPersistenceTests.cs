using System.Collections.Immutable;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database;
using Behind.Core.Database.Queries;
using Behind.Core.Database.Sqlite;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Converters;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace Behind.Tests.Operator;

public sealed class OperatorEntityPersistenceTests
{
    [Fact]
    public async Task GraphMapCreationRejectsRevisionAfterOne()
    {
        await using var database = await OperatorManualExecutionHttpTests.TestDatabase.Create();
        var document = new OperatorGraphMapDocument(new OperatorGraphMap(
            new VersionedKey<Guid>(Guid.NewGuid(), 2), "Invalid initial revision",
            [], [], [], [], [], [], [], OperatorErrorPolicy.Stop, None));

        Assert.IsType<VersionedSaveResult.Rejected>(
            await new OperatorGraphCommands(database.Context, database.Context.ModuleFiles).Save(document, 0));
        Assert.False(await database.Context.OperatorGraphs.OfKey(document.Graph.Id.Key).AnyAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqliteEntityPersistenceOnFreshAndUpgradedDatabase(bool upgrade)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var core = new CoreContextSqlite(
            new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(connection).Options);
        await core.Database.MigrateAsync();
        await using var versioning = new VersioningContextSqlite(
            new DbContextOptionsBuilder<VersioningContextSqlite>().UseSqlite(connection,
                provider => provider.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();
        await using var migration = new OperatorContextSqlite(
            new DbContextOptionsBuilder<OperatorContextSqlite>().UseSqlite(connection,
                provider => provider.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        if (upgrade)
        {
            await SeedLegacySchema(migration);
        }
        await migration.Database.MigrateAsync();
        if (upgrade)
        {
            await AssertLegacyPreserved(migration);
        }
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connection).Options);
        await ExerciseEntities(context);
        await ExerciseGraphMaps(context);
        await migration.Database.MigrateAsync();
        Assert.False(migration.Database.HasPendingModelChanges());
    }

    internal static async Task SeedLegacySchema(DbContext migration)
    {
        var first = migration.Database.GetMigrations().First();
        await migration.GetService<IMigrator>().MigrateAsync(first);
        await migration.Database.ExecuteSqlRawAsync(
            """INSERT INTO "OperatorGraphs" ("Key", "Version", "DocumentJson") VALUES ('00000000-0000-0000-0000-000000000001', 1, 'legacy');""");
    }

    internal static async Task AssertLegacyPreserved(DbContext migration)
    {
        Assert.Equal("legacy", await migration.Database.SqlQueryRaw<string>(
            """SELECT "DocumentJson" AS "Value" FROM "OperatorGraphs" WHERE "Version" = 1""").SingleAsync());
        await migration.Database.ExecuteSqlRawAsync("""DELETE FROM "OperatorGraphs" WHERE "DocumentJson" = 'legacy'""");
    }

    internal static async Task ExerciseEntities(OperatorTestContext context)
    {
        var commands = new OperatorEntityCommands(context, context.RunStorage);
        var key = Guid.NewGuid();
        var node = new OperatorEntityDocument(new VersionedKey<Guid>(key, 1), "Node",
            new OperatorNodeDefinition(new OperatorCapabilityReference("test.node", new Version(1, 0)))
            {
                Configuration = ImmutableDictionary<string, OperatorValue>.Empty
                    .Add("defaults", new OperatorList([new OperatorText("value"), new OperatorNumber(5)]))
            });
        OperatorEntityDefinition[] definitions =
        [
            node.Definition,
            new OperatorFixtureDefinition(new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("list", new OperatorList([new OperatorText("secret"), new OperatorBoolean(true)])))),
            new OperatorPortDefinition(OperatorDataType.Text, true),
            new OperatorTriggerDefinition(OperatorTriggerKind.Schedule, ImmutableDictionary<string, OperatorValue>.Empty
                .Add("argument", new OperatorNumber(42)))
        ];
        var before = DateTimeOffset.UtcNow;
        for (var index = 0; index < definitions.Length; index++)
        {
            var document = node with { Id = new VersionedKey<Guid>(key, index + 1), Name = $"Version {index + 1}", Definition = definitions[index] };
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(document, index));
            context.ChangeTracker.Clear();
            var stored = await context.OperatorEntities.OfVersion(document.Id).SingleAsync();
            Assert.Equal(OperatorEntityValueConverter.Serialize(document), OperatorEntityValueConverter.Serialize(stored.Document));
            Assert.IsType(definitions[index].GetType(), stored.Document.Definition);
            if (stored.Document.Definition is OperatorNodeDefinition storedNode)
            {
                Assert.IsType<OperatorList>(storedNode.Configuration["defaults"]);
                Assert.Empty(new OperatorNodeDefinition(storedNode.Capability).Configuration);
            }

        }

        Assert.Equal(4, (await commands.ResolveActive(key)).Match(() => 0, document => document.Id.Version));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Activate(node.Id));
        Assert.Equal(1, (await commands.ResolveActive(key)).Match(() => 0, document => document.Id.Version));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.Activate(new VersionedKey<Guid>(key, 100)));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.Save(
            node with { Id = new VersionedKey<Guid>(key, 4) }, 3));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(
            node with { Id = new VersionedKey<Guid>(key, 5), Name = "Version 5" }, 4));
        Assert.Equal(1, (await commands.ResolveActive(key)).Match(() => 0, document => document.Id.Version));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Save(
            node with { Id = new VersionedKey<Guid>(Guid.NewGuid(), 2) }, 0));
        var invalid = node with { Id = new VersionedKey<Guid>(key, 6), Name = " " };
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Save(invalid, 5));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Save(
            invalid with { Name = "invalid", Definition = new OperatorPortDefinition((OperatorDataType)999, false) }, 5));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Save(
            invalid with { Name = "invalid", Definition = new OperatorFixtureDefinition(new OperatorList(default)) }, 5));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Save(
            invalid with { Name = "invalid", Definition = new UnknownDefinition() }, 5));
        Assert.Equal(5, await context.OperatorEntities.OfKey(key).CountAsync());
        Assert.Throws<JsonException>(() => OperatorEntityValueConverter.Deserialize("{}"));
        var labels = await context.ResolveAuditLabelsAsync([key], [new OperatorAuditLabelSource(context)]);
        Assert.Equal("Version 5", labels.Label(key.ToString()));
        var audits = await context.AuditLogEntries.Where(item => item.EntityName == nameof(OperatorEntityRecord)).ToListAsync();
        Assert.Equal(5, audits.Count);
        Assert.All(audits, audit =>
        {
            Assert.Equal(TimeSpan.Zero, audit.Timestamp.Offset);
            Assert.InRange(audit.Timestamp, before, DateTimeOffset.UtcNow);
        });

        Assert.True(await commands.Delete(key));
        Assert.False((await commands.ResolveActive(key)).Match(() => false, _ => true));

        var modelKey = Guid.NewGuid();
        var model = new OperatorEntityDocument(new VersionedKey<Guid>(modelKey, 1), "Dataset",
            new OperatorDataModelDefinition([new OperatorDataField("id", OperatorDataType.Text, true, true)]));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(model, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Activate(model.Id));
        var revised = model with
        {
            Id = new VersionedKey<Guid>(modelKey, 2),
            Definition = new OperatorDataModelDefinition([
                new OperatorDataField("id", OperatorDataType.Text, true, true),
                new OperatorDataField("value", OperatorDataType.Number, false, false)])
        };
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(revised, 1));
        context.ChangeTracker.Clear();
        var activeModel = (await commands.ResolveActive(modelKey)).Match(
            () => throw new InvalidOperationException("Missing data model."), value => value);
        Assert.Single(Assert.IsType<OperatorDataModelDefinition>(activeModel.Definition).Fields);
        Assert.Equal(2, Assert.IsType<OperatorDataModelDefinition>(
            (await context.OperatorEntities.OfVersion(revised.Id).SingleAsync()).Document.Definition).Fields.Length);
        Assert.True(await commands.Delete(modelKey));
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(modelKey));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.Activate(node.Id));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.Save(invalid with { Name = "valid" }, 5));
        Assert.True(await commands.Restore(key));
        Assert.Equal(1, (await commands.ResolveActive(key)).Match(() => 0, document => document.Id.Version));
        Assert.True(await commands.Delete(key));
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(key));
        Assert.Empty(await context.ActiveVersionsAsync(OperatorEntityCommands.ActiveEntityType, [key.ToString()]));
        Assert.False((await commands.ResolveActive(key)).Match(() => false, _ => true));
    }

    internal static async Task ExerciseGraphMaps(OperatorTestContext context)
    {
        var entityCommands = new OperatorEntityCommands(context, context.RunStorage);
        var graphCommands = new OperatorGraphCommands(context, context.ModuleFiles);
        var materializer = new OperatorGraphMaterializer(context, entityCommands);
        var entityKey = Guid.NewGuid();
        var fixtureId = Guid.NewGuid();
        var fixture = new OperatorEntityDocument(new VersionedKey<Guid>(entityKey, 1), "Shared",
            new OperatorFixtureDefinition(new OperatorText("first")));
        Assert.IsType<VersionedSaveResult.Saved>(await entityCommands.Save(fixture, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await entityCommands.Activate(fixture.Id));
        Assert.IsType<VersionedSaveResult.Saved>(await entityCommands.Save(fixture with
        {
            Id = new VersionedKey<Guid>(entityKey, 2),
            Definition = new OperatorFixtureDefinition(new OperatorText("second"))
        }, 1));
        var map = new OperatorGraphMap(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Map",
            [], [new OperatorMappedFixture(fixtureId, entityKey)], [], [], [], [], [],
            OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(await graphCommands.Save(new OperatorGraphMapDocument(map), 0));
        Assert.True(await entityCommands.Delete(entityKey));
        Assert.Equal(HardDeleteResult.Rejected, await entityCommands.HardDelete(entityKey));
        Assert.True(await entityCommands.Restore(entityKey));
        context.ChangeTracker.Clear();
        var stored = await context.OperatorGraphs.OfVersion(map.Id).SingleAsync();
        Assert.Equal(map.Id, Assert.IsType<OperatorGraphMapDocument>(stored.Content).Graph.Id);
        var first = (await materializer.Resolve(map.Id)).Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(new OperatorText("first"), Assert.Single(first.Document.Graph.Fixtures).Value);
        Assert.Equal(fixture.Id, Assert.Single(first.EntityRevisions));
        var runId = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        var runContext = new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "map-test", DateTimeOffset.UtcNow);
        var initial = OperatorRun.Start(runId, first.Document.Graph, runContext).Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)),
            value => value with
            {
                EntityRevisions = first.EntityRevisions,
                Inputs = ImmutableDictionary<string, OperatorValue>.Empty
            });
        var runCommands = new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles);
        Assert.IsType<VersionedSaveResult.Saved>(await runCommands.Save(initial, 0));
        Assert.IsType<VersionedSaveResult.Saved>(await entityCommands.Activate(new VersionedKey<Guid>(entityKey, 2)));
        context.ChangeTracker.Clear();
        var second = (await materializer.Resolve(map.Id)).Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(new OperatorText("second"), Assert.Single(second.Document.Graph.Fixtures).Value);
        Assert.Equal(2, Assert.Single(second.EntityRevisions).Version);
        Assert.Equal(new OperatorText("first"), Assert.Single(first.Document.Graph.Fixtures).Value);
        var engine = new OperatorExecutionEngine([], Substitute.For<IOperatorExecutionAuthorization>(),
            NullLogger<OperatorExecutionEngine>.Instance);
        var executed = (await engine.ExecuteAsync(runId, first.Document.Graph, first.Document.ChildGraphs,
            runContext, ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web, default, first.EntityRevisions))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(fixture.Id, Assert.Single(executed.Run.EntityRevisions));
        Assert.IsType<VersionedSaveResult.Saved>(await runCommands.Save(
            executed.Run with { Id = new VersionedKey<Guid>(runId.Key, 2) }, 1));
        Assert.True(await entityCommands.Delete(entityKey));
        Assert.Equal(HardDeleteResult.Rejected, await entityCommands.HardDelete(entityKey));
        Assert.False((await materializer.Resolve(map.Id)).IsValid);
        Assert.True(await entityCommands.Restore(entityKey));
        Assert.True((await materializer.Resolve(map.Id)).IsValid);
    }

    private sealed record UnknownDefinition : OperatorEntityDefinition;
}
