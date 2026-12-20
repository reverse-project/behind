using Behind.Common.Database.Modules;
using System.Data.Common;
using Behind.Common.Storage;
using Behind.Contact.Database.Postgres;
using Behind.Contact.Database.Sqlite;
using Behind.Contact.WebApi;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using NSubstitute;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.DatabaseMigrator;

[Trait("Category", "Integration")]
public sealed class DatabaseMigratorPostgresIntegrationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InitializesPostgresTargetFromCurrentSqliteCoreAndVersioningMigrations(bool outdated)
    {
        using var testConfiguration = new ConfigurationManager();
        testConfiguration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = testConfiguration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "database-migrator-schema").Build();
        await postgres.StartAsync();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-source.db");
        try
        {
            var sourceConnectionString = $"Data Source={path}";
            var targetConnectionString = postgres.GetConnectionString();
            await using var source = new CoreContextSqlite(
                new DbContextOptionsBuilder<CoreContextSqlite>().UseSqlite(sourceConnectionString).Options);
            if (outdated)
            {
                var previous = source.Database.GetMigrations().SkipLast(1).Last();
                await source.GetService<IMigrator>().MigrateAsync(previous);
            }
            else
            {
                await source.Database.MigrateAsync();
            }
            await source.Database.ExecuteSqlRawAsync("""
                INSERT INTO "ArticleCategories" ("Key", "Version", "Name", "HeaderImageId")
                VALUES ('A0000000-0000-0000-0000-000000000001', 1, 'source category', NULL);
                INSERT INTO "AuditLogEntries" ("Id", "EntityName", "EntityKey", "Action", "Timestamp", "UserId", "BehalfOfId")
                VALUES ('A0000000-0000-0000-0000-000000000003', 'ArticleCategory',
                    'a0000000-0000-0000-0000-000000000001:1', 'Created', 638000000001234567, NULL, NULL);
                INSERT INTO "AuditLogEntries" ("Id", "EntityName", "EntityKey", "Action", "Timestamp", "UserId", "BehalfOfId")
                VALUES ('A0000000-0000-0000-0000-000000000004', 'ArticleCategory',
                    'a0000000-0000-0000-0000-000000000001:1', 'Updated', '2026-01-02 03:04:05.123+00:00', NULL, NULL);
                """);
            var sourceVersioningOptions = new DbContextOptionsBuilder<VersioningContextSqlite>();
            sourceVersioningOptions.UseVersioningSqlite(sourceConnectionString);
            await using var sourceVersioning = new VersioningContextSqlite(sourceVersioningOptions.Options);
            await sourceVersioning.Database.MigrateAsync();
            await using var sourceContact = new ContactContextSqlite(
                new DbContextOptionsBuilder<ContactContextSqlite>().UseSqlite(sourceConnectionString,
                    sqlite => sqlite.MigrationsHistoryTable(ContactModule.Descriptor.MigrationsHistoryTable)).Options);
            await sourceContact.Database.MigrateAsync();
            await sourceContact.Database.ExecuteSqlRawAsync("""
                INSERT INTO "ContactForms" ("Key", "Version", "Name", "Description", "Recipient", "SubjectMode", "SubjectsJson", "FieldsJson")
                VALUES ('A0000000-0000-0000-0000-000000000002', 1, 'source form', '', 'test@example.invalid', 'Free', '[]', '[]')
                """);
            await using var target = new CoreContextPostgres(
                new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(targetConnectionString).Options);
            await using var targetContact = new ContactContextPostgres(
                new DbContextOptionsBuilder<ContactContextPostgres>().UseNpgsql(targetConnectionString,
                    postgres => postgres.MigrationsHistoryTable(ContactModule.Descriptor.MigrationsHistoryTable)).Options);
            var targetVersioningOptions = new DbContextOptionsBuilder<VersioningContextPostgres>();
            targetVersioningOptions.UseVersioningPostgres(targetConnectionString);
            await using var targetVersioning = new VersioningContextPostgres(targetVersioningOptions.Options);

            var builder = WebApplication.CreateSlimBuilder();
            var database = new DatabaseConfiguration(Some<Provider>(new Behind.Core.Common.Configuration.Sqlite()),
                Some(new DatabaseKey("Host")));
            builder.Configuration["ConnectionStrings:Host"] = sourceConnectionString;
            database.RegisterSqlite(builder);
            database.RegisterPostgres(builder);
            database.RegisterSqliteModule<ContactContextSqlite>(builder, ContactModule.Descriptor);
            database.RegisterPostgresModule<ContactContextPostgres>(builder, ContactModule.Descriptor);
            await using var services = builder.Services.BuildServiceProvider();
            await using var scope = services.CreateAsyncScope();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Source"] = sourceConnectionString,
                ["ConnectionStrings:Target"] = targetConnectionString
            }).Build();
            var settings = Substitute.For<IOptionsMonitor<DatabaseMigratorConfiguration>>();
            settings.CurrentValue.Returns(new DatabaseMigratorConfiguration
            {
                SourceKey = "Source",
                TargetKey = "Target",
                SourceProvider = DatabaseMigratorProvider.Sqlite,
                TargetProvider = DatabaseMigratorProvider.Postgres
            });
            var hostMigrator = Substitute.For<ICoreDatabaseMigrator>();
            hostMigrator.ProviderName.Returns("Microsoft.EntityFrameworkCore.Sqlite");
            var operation = new DatabaseMigratorOperation(configuration, settings, hostMigrator, sourceVersioning,
                scope.ServiceProvider.GetServices<IModuleMigrator>(),
                scope.ServiceProvider, scope.ServiceProvider.GetServices<TransferMigrationProvider>(),
                scope.ServiceProvider.GetServices<TransferModuleMigrationProvider>());

            if (outdated)
            {
                var error = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                    operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None));
                Assert.Contains("cannot be aligned", error.Message);
                Assert.Empty(await target.Database.GetAppliedMigrationsAsync());
                return;
            }

            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);
            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);
            await using var connection = new NpgsqlConnection(targetConnectionString);
            await connection.OpenAsync();
            await using var read = connection.CreateCommand();
            read.CommandText = """SELECT "Name" FROM "ArticleCategories" WHERE "Key" = 'a0000000-0000-0000-0000-000000000001'""";
            Assert.Equal("source category", await read.ExecuteScalarAsync());
            read.CommandText = """SELECT "Name" FROM "ContactForms" WHERE "Key" = 'a0000000-0000-0000-0000-000000000002'""";
            Assert.Equal("source form", await read.ExecuteScalarAsync());
            read.CommandText = """SELECT "Timestamp" FROM "AuditLogEntries" WHERE "Id" = 'a0000000-0000-0000-0000-000000000003'""";
            Assert.Equal(638000000001234567L, await read.ExecuteScalarAsync());
            read.CommandText = """SELECT "Timestamp" FROM "AuditLogEntries" WHERE "Id" = 'a0000000-0000-0000-0000-000000000004'""";
            Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, 123, TimeSpan.Zero).UtcTicks, await read.ExecuteScalarAsync());
            Assert.Empty(await target.Database.GetPendingMigrationsAsync());
            Assert.Empty(await targetVersioning.Database.GetPendingMigrationsAsync());
            Assert.Empty(await targetContact.Database.GetPendingMigrationsAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task InitializesSqliteTargetFromCurrentPostgresCoreAndVersioningMigrations()
    {
        using var testConfiguration = new ConfigurationManager();
        testConfiguration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = testConfiguration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "database-migrator-reverse").Build();
        await postgres.StartAsync();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-target.db");
        try
        {
            var sourceConnectionString = postgres.GetConnectionString();
            var targetConnectionString = $"Data Source={path}";
            await using var source = new CoreContextPostgres(
                new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(sourceConnectionString).Options);
            await source.Database.MigrateAsync();
            await source.Database.ExecuteSqlRawAsync("""
                INSERT INTO "ArticleCategories" ("Key", "Version", "Name", "HeaderImageId")
                VALUES ('a0000000-0000-0000-0000-000000000001', 1, 'postgres category', NULL);
                INSERT INTO "AuditLogEntries" ("Id", "EntityName", "EntityKey", "Action", "Timestamp", "UserId", "BehalfOfId")
                VALUES ('a0000000-0000-0000-0000-000000000003', 'ArticleCategory',
                    'a0000000-0000-0000-0000-000000000001:1', 'Created', 638000000001234567, NULL, NULL);
                """);
            var sourceVersioningOptions = new DbContextOptionsBuilder<VersioningContextPostgres>();
            sourceVersioningOptions.UseVersioningPostgres(sourceConnectionString);
            await using var sourceVersioning = new VersioningContextPostgres(sourceVersioningOptions.Options);
            await sourceVersioning.Database.MigrateAsync();

            var builder = WebApplication.CreateSlimBuilder();
            builder.Services.AddSingleton(Substitute.For<IContentStore>());
            var database = new DatabaseConfiguration(Some<Provider>(new Behind.Core.Common.Configuration.Postgres()),
                Some(new DatabaseKey("Host")));
            builder.Configuration["ConnectionStrings:Host"] = sourceConnectionString;
            database.RegisterSqlite(builder);
            database.RegisterPostgres(builder);
            await using var services = builder.Services.BuildServiceProvider();
            await using var scope = services.CreateAsyncScope();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Source"] = sourceConnectionString,
                ["ConnectionStrings:Target"] = targetConnectionString
            }).Build();
            var settings = Substitute.For<IOptionsMonitor<DatabaseMigratorConfiguration>>();
            settings.CurrentValue.Returns(new DatabaseMigratorConfiguration
            {
                SourceKey = "Source",
                TargetKey = "Target",
                SourceProvider = DatabaseMigratorProvider.Postgres,
                TargetProvider = DatabaseMigratorProvider.Sqlite
            });
            var hostMigrator = Substitute.For<ICoreDatabaseMigrator>();
            hostMigrator.ProviderName.Returns("Npgsql.EntityFrameworkCore.PostgreSQL");
            var operation = new DatabaseMigratorOperation(configuration, settings, hostMigrator, sourceVersioning, [],
                scope.ServiceProvider, scope.ServiceProvider.GetServices<TransferMigrationProvider>(),
                scope.ServiceProvider.GetServices<TransferModuleMigrationProvider>());

            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);
            await operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), false, CancellationToken.None);
            await using var target = new SqliteConnection(targetConnectionString);
            await target.OpenAsync();
            await using var read = target.CreateCommand();
            read.CommandText = """SELECT "Name" FROM "ArticleCategories" WHERE "Key" = 'A0000000-0000-0000-0000-000000000001'""";
            Assert.Equal("postgres category", await read.ExecuteScalarAsync());
            read.CommandText = """SELECT "Timestamp" FROM "AuditLogEntries" WHERE "Id" = 'A0000000-0000-0000-0000-000000000003'""";
            Assert.Equal(638000000001234567L, await read.ExecuteScalarAsync());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, true)]
    public async Task CopiesBetweenDifferentProvidersRegardlessOfApplicationProvider(
        bool postgresTarget, bool incremental, bool invalidBoolean, bool missingColumn)
    {
        using var testConfiguration = new ConfigurationManager();
        testConfiguration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = testConfiguration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "database-migrator").Build();
        await postgres.StartAsync();
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}-migrator.db");
        try
        {
            var sqliteConnectionString = $"Data Source={path}";
            var postgresConnectionString = postgres.GetConnectionString();
            await using (var sqlite = new SqliteConnection(sqliteConnectionString))
            {
                await sqlite.OpenAsync();
                await using var command = sqlite.CreateCommand();
                command.CommandText = """
                    CREATE TABLE "Items" ("Key" TEXT PRIMARY KEY, "Sequence" INTEGER NOT NULL,
                        "Enabled" INTEGER NOT NULL, "Payload" BLOB NOT NULL, "Note" TEXT NULL, "Birthday" TEXT NOT NULL);
                    """;
                await command.ExecuteNonQueryAsync();
                if (postgresTarget)
                {
                    command.CommandText = """
                        INSERT INTO "Items" VALUES ('A0000000-0000-0000-0000-000000000001', 1, 1, X'010203', NULL, '2001-02-03');
                        """;
                    await command.ExecuteNonQueryAsync();
                    if (invalidBoolean)
                    {
                        command.CommandText = """UPDATE "Items" SET "Enabled" = 2""";
                        await command.ExecuteNonQueryAsync();
                    }
                }
            }
            await using (var connection = new NpgsqlConnection(postgresConnectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = """
                    CREATE TABLE "Items" ("Key" uuid PRIMARY KEY, "Sequence" bigint NOT NULL,
                        "Enabled" boolean NOT NULL, "Payload" bytea NOT NULL, "Note" text NULL, "Birthday" date NOT NULL);
                    """;
                await command.ExecuteNonQueryAsync();
                if (!postgresTarget)
                {
                    command.CommandText = """
                        INSERT INTO "Items" VALUES ('a0000000-0000-0000-0000-000000000001', 1, true, decode('010203', 'hex'), NULL, '2001-02-03');
                        """;
                    await command.ExecuteNonQueryAsync();
                }
                else if (invalidBoolean || missingColumn)
                {
                    command.CommandText = """
                        INSERT INTO "Items" VALUES ('b0000000-0000-0000-0000-000000000001', 5, true, decode('ff', 'hex'), NULL, '2000-01-01');
                        """;
                    await command.ExecuteNonQueryAsync();
                }
                if (missingColumn)
                {
                    command.CommandText = """ALTER TABLE "Items" DROP COLUMN "Note" """;
                    await command.ExecuteNonQueryAsync();
                }
            }

            var builder = WebApplication.CreateSlimBuilder();
            var database = new DatabaseConfiguration(Some<Provider>(new Behind.Core.Common.Configuration.Sqlite()),
                Some(new DatabaseKey("Host")));
            builder.Configuration["ConnectionStrings:Host"] = sqliteConnectionString;
            database.RegisterSqlite(builder);
            database.RegisterPostgres(builder);
            await using var services = builder.Services.BuildServiceProvider();
            await using var scope = services.CreateAsyncScope();
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Source"] = postgresTarget ? sqliteConnectionString : postgresConnectionString,
                ["ConnectionStrings:Target"] = postgresTarget ? postgresConnectionString : sqliteConnectionString
            }).Build();
            var settings = Substitute.For<IOptionsMonitor<DatabaseMigratorConfiguration>>();
            settings.CurrentValue.Returns(new DatabaseMigratorConfiguration
            {
                SourceKey = "Source",
                TargetKey = "Target",
                SourceProvider = postgresTarget ? DatabaseMigratorProvider.Sqlite : DatabaseMigratorProvider.Postgres,
                TargetProvider = postgresTarget ? DatabaseMigratorProvider.Postgres : DatabaseMigratorProvider.Sqlite,
                IncrementalEnabled = incremental,
                IncrementalMappings = [new("Items", "Sequence")]
            });
            var hostMigrator = Substitute.For<ICoreDatabaseMigrator>();
            hostMigrator.ProviderName.Returns(postgresTarget
                ? "Microsoft.EntityFrameworkCore.Sqlite" : "Npgsql.EntityFrameworkCore.PostgreSQL");
            await using var hostVersioning = new VersioningContextSqlite(
                new DbContextOptionsBuilder<VersioningContextSqlite>().UseSqlite(sqliteConnectionString).Options);
            var operation = new DatabaseMigratorOperation(configuration, settings, hostMigrator, hostVersioning,
                [], scope.ServiceProvider, scope.ServiceProvider.GetServices<TransferMigrationProvider>(),
                scope.ServiceProvider.GetServices<TransferModuleMigrationProvider>());

            if (invalidBoolean || missingColumn)
            {
                var error = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                    operation.ExecuteAsync(new Progress<MigrationProgress>(_ => { }), incremental, CancellationToken.None));
                if (missingColumn)
                {
                    Assert.Contains("missing source columns", error.Message);
                }
                await using var target = new NpgsqlConnection(postgresConnectionString);
                await target.OpenAsync();
                await using var command = target.CreateCommand();
                command.CommandText = """SELECT "Key" FROM "Items" """;
                Assert.Equal(Guid.Parse("b0000000-0000-0000-0000-000000000001"), await command.ExecuteScalarAsync());
                return;
            }

            var progress = new List<MigrationProgress>();
            await operation.ExecuteAsync(new InlineProgress(progress.Add), incremental, CancellationToken.None);
            if (incremental)
            {
                Assert.Equal(1, progress[^1].RowsCopied);
                await using DbConnection target = postgresTarget
                    ? new NpgsqlConnection(postgresConnectionString)
                    : new SqliteConnection(sqliteConnectionString);
                await target.OpenAsync();
                await using var checkpoint = target.CreateCommand();
                checkpoint.CommandText = """
                    UPDATE "BehindDatabaseMigratorIncrementalState" SET "LastSequence" = 0 WHERE "TableName" = 'Items'
                    """;
                await checkpoint.ExecuteNonQueryAsync();
                await operation.ExecuteAsync(new InlineProgress(progress.Add), true, CancellationToken.None);
                Assert.Equal(0, progress[^1].RowsCopied);
                checkpoint.CommandText = """
                    SELECT "LastSequence" FROM "BehindDatabaseMigratorIncrementalState" WHERE "TableName" = 'Items'
                    """;
                Assert.Equal(1L, await checkpoint.ExecuteScalarAsync());
                settings.CurrentValue.Returns(settings.CurrentValue with
                {
                    IncrementalMappings = [new("Items", "Enabled")]
                });
                var error = await Assert.ThrowsAsync<DatabaseMigrationException>(() =>
                    operation.ExecuteAsync(new InlineProgress(_ => { }), true, CancellationToken.None));
                Assert.Contains("reset the checkpoint", error.Message);
            }
            if (postgresTarget)
            {
                await using var target = new NpgsqlConnection(postgresConnectionString);
                await target.OpenAsync();
                await using var command = target.CreateCommand();
                command.CommandText = """SELECT "Key", "Enabled", "Payload", "Note", "Birthday" FROM "Items" """;
                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal(Guid.Parse("a0000000-0000-0000-0000-000000000001"), reader.GetGuid(0));
                Assert.True(reader.GetBoolean(1));
                Assert.Equal(new byte[] { 1, 2, 3 }, reader.GetFieldValue<byte[]>(2));
                Assert.True(reader.IsDBNull(3));
                Assert.Equal(new DateOnly(2001, 2, 3), reader.GetFieldValue<DateOnly>(4));
            }
            else
            {
                await using var target = new SqliteConnection(sqliteConnectionString);
                await target.OpenAsync();
                await using var command = target.CreateCommand();
                command.CommandText = """SELECT "Key", "Enabled", "Payload", "Note", "Birthday" FROM "Items" """;
                await using var reader = await command.ExecuteReaderAsync();
                Assert.True(await reader.ReadAsync());
                Assert.Equal(Guid.Parse("a0000000-0000-0000-0000-000000000001"), reader.GetGuid(0));
                Assert.True(reader.GetBoolean(1));
                Assert.Equal(new byte[] { 1, 2, 3 }, (byte[])reader.GetValue(2));
                Assert.True(reader.IsDBNull(3));
                Assert.Equal("2001-02-03", reader.GetString(4));
            }

        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class InlineProgress(Action<MigrationProgress> report) : IProgress<MigrationProgress>
    {
        public void Report(MigrationProgress value) => report(value);
    }
}
