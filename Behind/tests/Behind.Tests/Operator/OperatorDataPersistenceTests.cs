using System.Collections.Immutable;
using System.Security.Cryptography;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Common.Configuration;
using Behind.Core.Database.Sqlite;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.Operator;

public sealed class OperatorDataPersistenceTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DatasetStorageWorksOnFreshAndUpgradedSqlite(bool upgrade)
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
            await OperatorEntityPersistenceTests.SeedLegacySchema(migration);
        }
        await migration.Database.MigrateAsync();
        if (upgrade)
        {
            await OperatorEntityPersistenceTests.AssertLegacyPreserved(migration);
        }
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connection).Options);
        await ExerciseDataStorage(context);
        await migration.Database.MigrateAsync();
        Assert.False(migration.Database.HasPendingModelChanges());
    }

    internal static async Task ExerciseDataStorage(OperatorTestContext context)
    {
        var entityCommands = new OperatorEntityCommands(context, context.RunStorage);
        var model = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Dataset",
            new OperatorDataModelDefinition(
            [
                new OperatorDataField("tenant", OperatorDataType.Text, true, true),
                new OperatorDataField("id", OperatorDataType.Number, true, true),
                new OperatorDataField("value", OperatorDataType.Text, true, false)
            ]));
        Assert.IsType<VersionedSaveResult.Saved>(await entityCommands.Save(model, 0));
        var commands = new OperatorDataCommands(context, context.DataStorage);
        var values = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("tenant", new OperatorText("private-tenant"))
            .Add("id", new OperatorNumber(42))
            .Add("value", new OperatorText("private-value"));
        var identifiers = values.Remove("value");
        Assert.IsType<OperatorDataReadResult.Invalid>(await commands.Find(model.Id, values));
        Assert.IsType<OperatorDataReadResult.NotFound>(await commands.Find(model.Id, identifiers));
        Assert.IsType<OperatorDataSaveResult.Invalid>(await commands.Save(model.Id, values.Remove("id")));
        Assert.Empty(await context.OperatorDataKeys.ToListAsync());
        var first = Assert.IsType<OperatorDataSaveResult.Saved>(await commands.Save(model.Id, values));
        Assert.True(first.Changed);
        Assert.Equal(1, first.Id.Version);
        context.ChangeTracker.Clear();
        var key = await context.OperatorDataKeys.SingleAsync(item => item.ModelKey == model.Id.Key);
        var stored = await context.OperatorDataRecords.OfVersion(first.Id).SingleAsync();
        Assert.StartsWith("operator-data-key:v1:", key.ProtectedKey);
        Assert.StartsWith("operator-data-record:v1:", stored.ProtectedValues);
        Assert.True(JsonSchemas.IsValid("operator-data-storage-1.0.0", System.Text.Json.Nodes.JsonValue.Create(key.ProtectedKey)));
        Assert.True(JsonSchemas.IsValid("operator-data-storage-1.0.0", System.Text.Json.Nodes.JsonValue.Create(stored.ProtectedValues)));
        Assert.DoesNotContain("private", stored.ProtectedValues);
        Assert.DoesNotContain("private", stored.IdentityFingerprint);
        Assert.DoesNotContain("private", stored.DataFingerprint);
        Assert.Equal(values, context.DataStorage.UnprotectValues(first.Id, model.Id, stored.ProtectedValues));
        using (var differentKeyRing = new OperatorTestContext.TestRunStorage())
        {
            var inaccessible = new OperatorDataCommands(context, differentKeyRing.DataStorage);
            await Assert.ThrowsAnyAsync<CryptographicException>(() => inaccessible.Save(model.Id, values));
        }
        Assert.ThrowsAny<CryptographicException>(() => context.DataStorage.UnprotectValues(
            first.Id with { Version = 2 }, model.Id, stored.ProtectedValues));
        Assert.ThrowsAny<CryptographicException>(() => context.DataStorage.UnprotectKey(Guid.NewGuid(), key.ProtectedKey));
        var same = Assert.IsType<OperatorDataSaveResult.Saved>(await commands.Save(model.Id, values));
        Assert.False(same.Changed);
        Assert.Equal(first.Id, same.Id);
        var secondValues = values.SetItem("value", new OperatorText("changed-private-value"));
        var second = Assert.IsType<OperatorDataSaveResult.Saved>(await commands.Save(model.Id, secondValues));
        Assert.True(second.Changed);
        Assert.Equal(first.Id.Key, second.Id.Key);
        Assert.Equal(2, second.Id.Version);

        var nextModel = model with { Id = model.Id with { Version = 2 } };
        Assert.IsType<VersionedSaveResult.Saved>(await entityCommands.Save(nextModel, 1));
        var unchanged = Assert.IsType<OperatorDataSaveResult.Saved>(await commands.Save(nextModel.Id, secondValues));
        Assert.False(unchanged.Changed);
        Assert.Equal(second.Id, unchanged.Id);
        var thirdValues = secondValues.SetItem("value", new OperatorText("third-private-value"));
        var third = Assert.IsType<OperatorDataSaveResult.Saved>(await commands.Save(nextModel.Id, thirdValues));
        Assert.Equal(3, third.Id.Version);
        var found = Assert.IsType<OperatorDataReadResult.Found>(await commands.Find(nextModel.Id, identifiers));
        Assert.Equal(third.Id, found.Record.Id);
        Assert.Equal(nextModel.Id, found.Record.ModelId);
        Assert.Equal(thirdValues, found.Record.Values);
        var old = Assert.IsType<OperatorDataReadResult.Found>(await commands.Get(first.Id));
        Assert.Equal(model.Id, old.Record.ModelId);
        Assert.Equal(values, old.Record.Values);
        var separate = Assert.IsType<OperatorDataSaveResult.Saved>(
            await commands.Save(nextModel.Id, thirdValues.SetItem("id", new OperatorNumber(43))));
        Assert.NotEqual(first.Id.Key, separate.Id.Key);
        context.ChangeTracker.Clear();
        var revisions = await context.OperatorDataRecords.OfKey(first.Id.Key)
            .OrderBy(row => EF.Property<long>(row, "Version")).ToListAsync();
        Assert.Equal(new long[] { 1, 1, 2 }, revisions.Select(row => row.ModelVersion));
        Assert.Equal(values, context.DataStorage.UnprotectValues(first.Id, model.Id, revisions[0].ProtectedValues));
        Assert.Equal(thirdValues, context.DataStorage.UnprotectValues(third.Id, nextModel.Id, revisions[2].ProtectedValues));
        var savedFingerprint = revisions[2].DataFingerprint;
        await context.Database.ExecuteSqlAsync(
            $"""UPDATE "OperatorDataRecords" SET "DataFingerprint" = {"tampered"} WHERE "Key" = {third.Id.Key} AND "Version" = {third.Id.Version}""");
        context.ChangeTracker.Clear();
        await Assert.ThrowsAsync<InvalidDataException>(() => commands.Get(third.Id));
        await Assert.ThrowsAsync<InvalidDataException>(() => commands.Save(nextModel.Id, thirdValues));
        await context.Database.ExecuteSqlAsync(
            $"""UPDATE "OperatorDataRecords" SET "DataFingerprint" = {savedFingerprint} WHERE "Key" = {third.Id.Key} AND "Version" = {third.Id.Version}""");
        context.ChangeTracker.Clear();
        Assert.True(await entityCommands.Delete(model.Id.Key));
        Assert.Equal(HardDeleteResult.Rejected, await entityCommands.HardDelete(model.Id.Key));
        Assert.True(await entityCommands.Restore(model.Id.Key));
        Assert.True(await commands.Delete(first.Id.Key));
        Assert.IsType<OperatorDataSaveResult.Conflict>(await commands.Save(nextModel.Id, thirdValues));
        Assert.IsType<OperatorDataReadResult.NotFound>(await commands.Find(nextModel.Id, identifiers));
        Assert.True(await commands.Restore(first.Id.Key));
        Assert.True(await commands.Delete(first.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(first.Id.Key));
        Assert.True(await commands.Delete(separate.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await commands.HardDelete(separate.Id.Key));
        Assert.True(await entityCommands.Delete(model.Id.Key));
        Assert.Equal(HardDeleteResult.Deleted, await entityCommands.HardDelete(model.Id.Key));
        Assert.False(await context.OperatorDataKeys.AnyAsync(item => item.ModelKey == model.Id.Key));
    }
}
