using Behind.Common.Database.Modules;
using Behind.Contact.Database.Sqlite;
using Behind.Contact.WebApi;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Sqlite;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.DatabaseMigrator;

public sealed class DatabaseMigratorOperationTests
{
    [Fact]
    public async Task FullMigrationCopiesDataWhenIncrementalModeIsEnabledButNoMappingsExist()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"], appliedMigration: true);
            await CreateDatabase(targetPath, ["stale"]);
            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, coreMigrator) = CreateOperation(
                sourcePath,
                targetPath,
                new DatabaseMigratorConfiguration
                {
                    SourceKey = "Source",
                    TargetKey = "Target",
                    IncrementalEnabled = true
                },
                versioningContext);
            var progress = new List<MigrationProgress>();

            await operation.ExecuteAsync(
                new InlineProgress(progress.Add),
                incremental: false,
                CancellationToken.None);

            Assert.Equal(["source"], await ReadValues(targetPath));
            Assert.Equal("complete", progress[^1].Stage);
            Assert.Equal(1, progress[^1].RowsCopied);
            await coreMigrator.Received(1).MigrateToAsync(
                $"Data Source={targetPath}",
                "001_Initial",
                Arg.Any<CancellationToken>());
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task FullMigrationCreatesVersioningSchemaOnAnEmptyTargetBeforeCopying()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"], includeVersioning: true);
            await CreateDatabase(targetPath, ["stale"]);
            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath,
                targetPath,
                new DatabaseMigratorConfiguration
                {
                    SourceKey = "Source",
                    TargetKey = "Target"
                },
                versioningContext);

            await operation.ExecuteAsync(
                new Progress<MigrationProgress>(_ => { }),
                incremental: false,
                CancellationToken.None);

            Assert.Equal(
                ("Site", "source-key", 4L),
                await ReadActiveVersion(targetPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task IncrementalMigrationRejectsAnEmptyMappingList()
    {
        await using var versioningContext = CreateVersioningContext("unused-target.db");
        var (operation, _) = CreateOperation(
            "unused-source.db",
            "unused-target.db",
            new DatabaseMigratorConfiguration
            {
                SourceKey = "Source",
                TargetKey = "Target",
                IncrementalEnabled = true
            },
            versioningContext);

        var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
            operation.ExecuteAsync(
                new Progress<MigrationProgress>(_ => { }),
                incremental: true,
                CancellationToken.None));

        Assert.Contains("at least one table mapping", exception.Message);
    }

    [Fact]
    public async Task FullMigrationExcludesSpecifiedHistoryAndTablesWithoutChangingTargetTables()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"]);
            await CreateDatabase(targetPath, ["stale"]);
            foreach (var path in new[] { sourcePath, targetPath })
            {
                await using var connection = new SqliteConnection($"Data Source={path}");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    CREATE TABLE "__operatorMigrationsHistory" ("MigrationId" TEXT NOT NULL PRIMARY KEY, "ProductVersion" TEXT NOT NULL);
                    INSERT INTO "__operatorMigrationsHistory" VALUES ('001_Operator', '1.0');
                    CREATE TABLE "OperatorGraphs" ("Value" TEXT NOT NULL);
                    """;
                await command.ExecuteNonQueryAsync();
                command.CommandText = "INSERT INTO OperatorGraphs VALUES ($value)";
                command.Parameters.AddWithValue("$value", path == sourcePath ? "source" : "target");
                await command.ExecuteNonQueryAsync();
            }

            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath,
                targetPath,
                new DatabaseMigratorConfiguration
                {
                    SourceKey = "Source",
                    TargetKey = "Target",
                    ExcludedMigrationHistories = ["__operatorMigrationsHistory"],
                    ExcludedTables = ["OperatorGraphs"]
                },
                versioningContext);

            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);

            Assert.Equal(["source"], await ReadValues(targetPath));
            await using var target = new SqliteConnection($"Data Source={targetPath}");
            await target.OpenAsync();
            await using var read = target.CreateCommand();
            read.CommandText = "SELECT Value FROM OperatorGraphs";
            Assert.Equal("target", await read.ExecuteScalarAsync());
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task IncrementalMigrationRejectsExcludedTableMapping()
    {
        await using var versioningContext = CreateVersioningContext("unused-target.db");
        var (operation, _) = CreateOperation(
            "unused-source.db",
            "unused-target.db",
            new DatabaseMigratorConfiguration
            {
                SourceKey = "Source",
                TargetKey = "Target",
                IncrementalEnabled = true,
                IncrementalMappings = [new("OperatorGraphs", "Sequence")],
                ExcludedTables = ["OperatorGraphs"]
            },
            versioningContext);

        var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
            operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), true, CancellationToken.None));

        Assert.Contains("excluded table", exception.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MigrationRejectsMissingSourceColumnsBeforeChangingTarget(bool incremental)
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"]);
            await CreateDatabase(targetPath, ["target"]);
            await ExecuteSql(sourcePath, "ALTER TABLE Items ADD COLUMN Extra TEXT");
            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(sourcePath, targetPath,
                new DatabaseMigratorConfiguration
                {
                    SourceKey = "Source",
                    TargetKey = "Target",
                    IncrementalEnabled = true,
                    IncrementalMappings = [new("Items", "Id")]
                }, versioningContext);

            var error = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                operation.ExecuteAsync(new InlineProgress(_ => { }), incremental, CancellationToken.None));

            Assert.Contains("missing source columns", error.Message);
            Assert.Equal(["target"], await ReadValues(targetPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task IncrementalMigrationCountsInsertedRowsAndRejectsChangedSequenceColumn()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["new", "duplicate"]);
            await CreateDatabase(targetPath, []);
            await ExecuteSql(targetPath, "INSERT INTO Items (Id, Value) VALUES (2, 'existing')");
            await ExecuteSql(sourcePath, "ALTER TABLE Items ADD COLUMN Alternative INTEGER NOT NULL DEFAULT 10");
            await ExecuteSql(targetPath, "ALTER TABLE Items ADD COLUMN Alternative INTEGER NOT NULL DEFAULT 10");
            await using var versioningContext = CreateVersioningContext(targetPath);
            var settings = new DatabaseMigratorConfiguration
            {
                SourceKey = "Source",
                TargetKey = "Target",
                IncrementalEnabled = true,
                IncrementalMappings = [new("Items", "Id")]
            };
            var (operation, _) = CreateOperation(sourcePath, targetPath, settings, versioningContext);
            var progress = new List<MigrationProgress>();

            await operation.ExecuteAsync(new InlineProgress(progress.Add), true, CancellationToken.None);
            Assert.Equal(1, progress[^1].RowsCopied);
            Assert.Equal(["new", "existing"], await ReadValues(targetPath));
            Assert.Equal(2L, await ReadScalar(targetPath,
                "SELECT LastSequence FROM BehindDatabaseMigratorIncrementalState WHERE TableName = 'Items'"));

            await operation.ExecuteAsync(new InlineProgress(progress.Add), true, CancellationToken.None);
            Assert.Equal(0, progress[^1].RowsCopied);

            var (changed, _) = CreateOperation(sourcePath, targetPath,
                settings with { IncrementalMappings = [new("Items", "Alternative")] }, versioningContext);
            var error = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                changed.ExecuteAsync(new InlineProgress(_ => { }), true, CancellationToken.None));
            Assert.Contains("reset the checkpoint", error.Message);
            Assert.Equal(2L, await ReadScalar(targetPath,
                "SELECT LastSequence FROM BehindDatabaseMigratorIncrementalState WHERE TableName = 'Items'"));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    public async Task IncrementalMigrationRollsBackOnNonUniqueConstraintFailures(string? value)
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, []);
            await CreateDatabase(targetPath, []);
            await ExecuteSql(sourcePath, """
                CREATE TABLE Events (Id INTEGER PRIMARY KEY, Sequence INTEGER NOT NULL, Value TEXT);
                INSERT INTO Events VALUES (1, 1, 'valid');
                """);
            await using (var source = new SqliteConnection($"Data Source={sourcePath}"))
            {
                await source.OpenAsync();
                await using var command = source.CreateCommand();
                command.CommandText = "INSERT INTO Events VALUES (2, 2, $value)";
                command.Parameters.AddWithValue("$value", (object?)value ?? DBNull.Value);
                await command.ExecuteNonQueryAsync();
            }
            await ExecuteSql(targetPath, """
                CREATE TABLE Events (Id INTEGER PRIMARY KEY, Sequence INTEGER NOT NULL, Value TEXT NOT NULL CHECK (Value != 'invalid'));
                CREATE TABLE BehindDatabaseMigratorIncrementalState (TableName TEXT NOT NULL PRIMARY KEY, SequenceColumn TEXT NOT NULL, LastSequence INTEGER NOT NULL);
                INSERT INTO BehindDatabaseMigratorIncrementalState VALUES ('Events', 'Sequence', 0);
                """);
            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(sourcePath, targetPath,
                new DatabaseMigratorConfiguration
                {
                    SourceKey = "Source",
                    TargetKey = "Target",
                    IncrementalEnabled = true,
                    IncrementalMappings = [new("Events", "Sequence")]
                }, versioningContext);

            await Assert.ThrowsAsync<SqliteException>(() =>
                operation.ExecuteAsync(new InlineProgress(_ => { }), true, CancellationToken.None));
            Assert.Equal(0L, await ReadScalar(targetPath, "SELECT COUNT(*) FROM Events"));
            Assert.Equal(0L, await ReadScalar(targetPath,
                "SELECT LastSequence FROM BehindDatabaseMigratorIncrementalState WHERE TableName = 'Events'"));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task FullMigrationCopiesParentsBeforeChildrenAndDeletesInReverseOrder()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"]);
            await CreateDatabase(targetPath, ["stale"]);
            foreach (var path in new[] { sourcePath, targetPath })
            {
                await using var connection = new SqliteConnection($"Data Source={path};Foreign Keys=True");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    CREATE TABLE ZParents (Id INTEGER PRIMARY KEY, Value TEXT NOT NULL);
                    CREATE TABLE AChildren (Id INTEGER PRIMARY KEY, ParentId INTEGER NOT NULL REFERENCES ZParents(Id));
                    INSERT INTO ZParents VALUES (1, $value);
                    INSERT INTO AChildren VALUES (1, 1);
                    """;
                command.Parameters.AddWithValue("$value", path == sourcePath ? "source" : "target");
                await command.ExecuteNonQueryAsync();
            }

            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath, targetPath,
                new DatabaseMigratorConfiguration { SourceKey = "Source", TargetKey = "Target" },
                versioningContext, enforceForeignKeys: true);

            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);

            await using var target = new SqliteConnection($"Data Source={targetPath}");
            await target.OpenAsync();
            await using var read = target.CreateCommand();
            read.CommandText = "SELECT ZParents.Value FROM AChildren JOIN ZParents ON AChildren.ParentId = ZParents.Id";
            Assert.Equal("source", await read.ExecuteScalarAsync());
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task FullMigrationRejectsExcludedTargetTableReferencingCopiedTable()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"]);
            await CreateDatabase(targetPath, ["target"]);
            await using (var target = new SqliteConnection($"Data Source={targetPath}"))
            {
                await target.OpenAsync();
                await using var command = target.CreateCommand();
                command.CommandText =
                    "CREATE TABLE Excluded (ItemId INTEGER REFERENCES Items(Id) ON DELETE CASCADE)";
                await command.ExecuteNonQueryAsync();
            }

            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath, targetPath,
                new DatabaseMigratorConfiguration { SourceKey = "Source", TargetKey = "Target" },
                versioningContext);

            var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None));

            Assert.Contains("Excluded", exception.Message);
            Assert.Equal(["target"], await ReadValues(targetPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task FullMigrationRejectsTargetViewInPlaceOfSourceTableBeforeCopying()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"]);
            await CreateDatabase(targetPath, ["target"]);
            foreach (var path in new[] { sourcePath, targetPath })
            {
                await using var connection = new SqliteConnection($"Data Source={path}");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = path == sourcePath
                    ? "CREATE TABLE ServiceUsers (Id INTEGER PRIMARY KEY)"
                    : "CREATE VIEW ServiceUsers AS SELECT Id FROM Items";
                await command.ExecuteNonQueryAsync();
            }

            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath, targetPath,
                new DatabaseMigratorConfiguration { SourceKey = "Source", TargetKey = "Target" },
                versioningContext);

            var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None));

            Assert.Contains("target table ServiceUsers is missing", exception.Message);
            Assert.Equal(["target"], await ReadValues(targetPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FullMigrationConvertsLegacyServiceUsersAndPreservesActiveVersions(bool hasActiveVersion)
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        const string id = "a0000000-0000-0000-0000-000000000001";
        try
        {
            await CreateLegacyServiceUserDatabases(sourcePath, targetPath);
            if (hasActiveVersion)
            {
                await using var source = new SqliteConnection($"Data Source={sourcePath}");
                await source.OpenAsync();
                await using var command = source.CreateCommand();
                command.CommandText = "INSERT INTO ActiveVersions VALUES ('ServiceUser', $id, 3)";
                command.Parameters.AddWithValue("$id", id);
                await command.ExecuteNonQueryAsync();
            }

            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath, targetPath,
                new DatabaseMigratorConfiguration { SourceKey = "Source", TargetKey = "Target" },
                versioningContext, enforceForeignKeys: true);

            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);

            await using var target = new SqliteConnection($"Data Source={targetPath}");
            await target.OpenAsync();
            await using var read = target.CreateCommand();
            read.CommandText = "SELECT Id, Name, ApiKeyHash, Enabled, Version FROM ServiceUsers";
            await using (var reader = await read.ExecuteReaderAsync())
            {
                Assert.True(await reader.ReadAsync());
                Assert.Equal(Guid.Parse(id), Guid.Parse(reader.GetString(0)));
                Assert.Equal("legacy", reader.GetString(1));
                Assert.Equal("test-hash", reader.GetString(2));
                Assert.Equal(1L, reader.GetInt64(3));
                Assert.Equal(3L, reader.GetInt64(4));
                Assert.False(await reader.ReadAsync());
            }
            read.CommandText = "SELECT Version FROM ActiveVersions WHERE EntityType = 'ServiceUser' AND EntityKey = $id";
            read.Parameters.AddWithValue("$id", id);
            Assert.Equal(3L, await read.ExecuteScalarAsync());
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task FullMigrationRejectsConflictingLegacyServiceUserVersionAndRollsBack()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateLegacyServiceUserDatabases(sourcePath, targetPath);
            await using (var source = new SqliteConnection($"Data Source={sourcePath}"))
            {
                await source.OpenAsync();
                await using var command = source.CreateCommand();
                command.CommandText =
                    "INSERT INTO ActiveVersions VALUES ('ServiceUser', 'a0000000-0000-0000-0000-000000000001', 2)";
                await command.ExecuteNonQueryAsync();
            }

            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath, targetPath,
                new DatabaseMigratorConfiguration { SourceKey = "Source", TargetKey = "Target" },
                versioningContext);

            var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None));

            Assert.Contains("active version", exception.Message);
            Assert.Equal(["target"], await ReadValues(targetPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task FullMigrationRejectsCircularDependenciesBeforeCopying()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            await CreateDatabase(sourcePath, ["source"]);
            await CreateDatabase(targetPath, ["target"]);
            foreach (var path in new[] { sourcePath, targetPath })
            {
                await using var connection = new SqliteConnection($"Data Source={path}");
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE Nodes (Id INTEGER PRIMARY KEY, ParentId INTEGER REFERENCES Nodes(Id))";
                await command.ExecuteNonQueryAsync();
            }

            await using var versioningContext = CreateVersioningContext(targetPath);
            var (operation, _) = CreateOperation(
                sourcePath, targetPath,
                new DatabaseMigratorConfiguration { SourceKey = "Source", TargetKey = "Target" },
                versioningContext);

            var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None));

            Assert.Contains("circular foreign-key", exception.Message);
            Assert.Equal(["target"], await ReadValues(targetPath));
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    [Fact]
    public async Task FullMigrationInitializesAndCopiesContactModuleOnEmptyTarget()
    {
        var sourcePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        var targetPath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            var sourceOptions = new DbContextOptionsBuilder<ContactContextSqlite>()
                .UseSqlite($"Data Source={sourcePath}", sqlite =>
                    sqlite.MigrationsHistoryTable(ContactModule.Descriptor.MigrationsHistoryTable))
                .Options;
            await using (var sourceContext = new ContactContextSqlite(sourceOptions))
            {
                await sourceContext.Database.MigrateAsync();
                await sourceContext.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "ContactForms" ("Key", "Version", "Name", "Description", "Recipient", "SubjectMode", "SubjectsJson", "FieldsJson")
                    VALUES ('A0000000-0000-0000-0000-000000000001', 1, 'source form', '', 'test@example.invalid', 'Free', '[]', '[]')
                    """);
            }

            var builder = WebApplication.CreateSlimBuilder();
            builder.Configuration["ConnectionStrings:Test"] = $"Data Source={sourcePath}";
            var database = new DatabaseConfiguration(
                Some<Provider>(new Behind.Core.Common.Configuration.Sqlite()),
                Some(new DatabaseKey("Test")));
            database.RegisterSqliteModule<ContactContextSqlite>(builder, ContactModule.Descriptor);
            await using var services = builder.Services.BuildServiceProvider();
            await using var scope = services.CreateAsyncScope();
            var migrators = scope.ServiceProvider.GetServices<IModuleMigrator>().ToArray();
            Assert.Single(migrators);
            await using var versioningContext = CreateVersioningContext(targetPath);
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Source"] = $"Data Source={sourcePath}",
                ["ConnectionStrings:Target"] = $"Data Source={targetPath}"
            }).Build();
            var options = Substitute.For<IOptionsMonitor<DatabaseMigratorConfiguration>>();
            options.CurrentValue.Returns(new DatabaseMigratorConfiguration { SourceKey = "Source", TargetKey = "Target" });
            var coreMigrator = Substitute.For<ICoreDatabaseMigrator>();
            coreMigrator.ProviderName.Returns("Microsoft.EntityFrameworkCore.Sqlite");
            var unregistered = new DatabaseMigratorOperation(configuration, options, coreMigrator, versioningContext, [],
                scope.ServiceProvider, [], []);
            var exception = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                unregistered.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None));
            Assert.Contains("__contactMigrationsHistory", exception.Message);
            var operation = new DatabaseMigratorOperation(configuration, options, coreMigrator, versioningContext, migrators,
                scope.ServiceProvider, [], []);

            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);

            await using var target = new SqliteConnection($"Data Source={targetPath}");
            await target.OpenAsync();
            await using var command = target.CreateCommand();
            command.CommandText = "SELECT Name FROM ContactForms";
            Assert.Equal("source form", await command.ExecuteScalarAsync());
            command.CommandText = "SELECT COUNT(*) FROM \"__contactMigrationsHistory\"";
            Assert.Equal(1L, await command.ExecuteScalarAsync());
        }
        finally
        {
            File.Delete(sourcePath);
            File.Delete(targetPath);
        }
    }

    private static (DatabaseMigratorOperation Operation, ICoreDatabaseMigrator CoreMigrator) CreateOperation(
        string sourcePath,
        string targetPath,
        DatabaseMigratorConfiguration settings,
        AbstractVersioningContext versioningContext,
        bool enforceForeignKeys = false)
    {
        var foreignKeys = enforceForeignKeys ? ";Foreign Keys=True" : string.Empty;
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Source"] = $"Data Source={sourcePath}{foreignKeys}",
                ["ConnectionStrings:Target"] = $"Data Source={targetPath}{foreignKeys}"
            })
            .Build();
        var options = Substitute.For<IOptionsMonitor<DatabaseMigratorConfiguration>>();
        options.CurrentValue.Returns(settings);
        var coreMigrator = Substitute.For<ICoreDatabaseMigrator>();
        coreMigrator.ProviderName.Returns("Microsoft.EntityFrameworkCore.Sqlite");
        coreMigrator.MigrationsAsync(Arg.Any<string>()).Returns(["001_Initial"]);
        coreMigrator.AppliedMigrationsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<string>>([]));
        coreMigrator.MigrateToAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);

        return (
            new DatabaseMigratorOperation(configuration, options, coreMigrator, versioningContext, [],
                Substitute.For<IServiceProvider>(), [], []),
            coreMigrator);
    }

    private static VersioningContextSqlite CreateVersioningContext(string path) =>
        new(new DbContextOptionsBuilder<VersioningContextSqlite>()
            .UseSqlite(
                $"Data Source={path}",
                sqlite => sqlite.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable))
            .Options);

    private sealed class InlineProgress(Action<MigrationProgress> report) : IProgress<MigrationProgress>
    {
        public void Report(MigrationProgress value) => report(value);
    }

    private static async Task ExecuteSql(string path, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ReadScalar(string path, string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync();
    }

    private static async Task CreateLegacyServiceUserDatabases(string sourcePath, string targetPath)
    {
        await CreateDatabase(sourcePath, ["source"], includeVersioning: true);
        await CreateDatabase(targetPath, ["target"], includeVersioning: true);
        await using (var source = new SqliteConnection($"Data Source={sourcePath}"))
        {
            await source.OpenAsync();
            await using var command = source.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE ServiceUsers (Id TEXT NOT NULL PRIMARY KEY, Name TEXT NOT NULL, ApiKeyHash TEXT NOT NULL, Enabled INTEGER NOT NULL, Version INTEGER NOT NULL);
                INSERT INTO ServiceUsers VALUES ('A0000000-0000-0000-0000-000000000001', 'legacy', 'test-hash', 1, 3);
                """;
            await command.ExecuteNonQueryAsync();
        }
        await using (var target = new SqliteConnection($"Data Source={targetPath}"))
        {
            await target.OpenAsync();
            await using var command = target.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE ServiceUserVersions ("Key" TEXT NOT NULL, Version INTEGER NOT NULL, Name TEXT NOT NULL, ApiKeyHash TEXT NOT NULL, Enabled INTEGER NOT NULL, PRIMARY KEY ("Key", Version));
                CREATE VIEW ServiceUsers AS SELECT "Key" AS Id, Name, ApiKeyHash, Enabled, Version FROM ServiceUserVersions;
                """;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task CreateDatabase(
        string path,
        IReadOnlyList<string> values,
        bool appliedMigration = false,
        bool includeVersioning = false)
    {
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            CREATE TABLE "__EFMigrationsHistory" ("MigrationId" TEXT NOT NULL PRIMARY KEY, "ProductVersion" TEXT NOT NULL);
            CREATE TABLE "Items" ("Id" INTEGER NOT NULL PRIMARY KEY, "Value" TEXT NOT NULL);
            """;
        await command.ExecuteNonQueryAsync();
        if (appliedMigration)
        {
            command.CommandText =
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('001_Initial', '1.0')";
            await command.ExecuteNonQueryAsync();
        }
        if (includeVersioning)
        {
            command.CommandText =
                """
                CREATE TABLE "__VersioningMigrationsHistory" ("MigrationId" TEXT NOT NULL PRIMARY KEY, "ProductVersion" TEXT NOT NULL);
                CREATE TABLE "ActiveVersions" ("EntityType" TEXT NOT NULL, "EntityKey" TEXT NOT NULL, "Version" INTEGER NOT NULL, PRIMARY KEY ("EntityType", "EntityKey"));
                INSERT INTO "__VersioningMigrationsHistory" (MigrationId, ProductVersion) VALUES ('20261101143401_AddActiveVersions', '1.0');
                INSERT INTO "ActiveVersions" (EntityType, EntityKey, Version) VALUES ('Site', 'source-key', 4);
                """;
            await command.ExecuteNonQueryAsync();
        }

        foreach (var value in values)
        {
            command.CommandText = "INSERT INTO Items (Value) VALUES ($value)";
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$value", value);
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task<IReadOnlyList<string>> ReadValues(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Value FROM Items ORDER BY Id";
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync())
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    private static async Task<(string EntityType, string EntityKey, long Version)> ReadActiveVersion(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EntityType, EntityKey, Version FROM ActiveVersions";
        await using var reader = await command.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetString(1), reader.GetInt64(2));
    }
}
