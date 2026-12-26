using Behind.Common.Modules;
using Behind.Core.Database.Sqlite;
using Behind.Core.Tools;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using Behind.Tests.Helpers;
using System.CommandLine;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Behind.Tests.Tools;

[Trait("Category", "Integration")]
public sealed class DatabaseMigratorCommandRunnerIntegrationTests
{
    [Fact]
    public async Task RunAsync_CopiesSqliteToPostgres()
    {
        using var testConfiguration = new ConfigurationManager();
        testConfiguration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = testConfiguration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = PostgresTestContainer.Builder(image)
            .WithLabel("behind.test", "database-migrator-command-success")
            .Build();
        await postgres.StartAsync();

        var root = CreateTestDirectory();
        try
        {
            var sourceConnectionString = $"Data Source={Path.Combine(root, "source.db")}";
            await using (var source = new CoreContextSqlite(
                             new DbContextOptionsBuilder<CoreContextSqlite>()
                                 .UseSqlite(sourceConnectionString)
                                 .Options))
            {
                await source.Database.MigrateAsync();
                await source.Database.ExecuteSqlRawAsync("""
                    INSERT INTO "ArticleCategories" ("Key", "Version", "Name", "HeaderImageId")
                    VALUES ('A0000000-0000-0000-0000-000000000001', 1, 'runner source', NULL);
                    """);
            }

            var sourceVersioningOptions = new DbContextOptionsBuilder<VersioningContextSqlite>();
            sourceVersioningOptions.UseVersioningSqlite(sourceConnectionString);
            await using (var sourceVersioning = new VersioningContextSqlite(sourceVersioningOptions.Options))
            {
                await sourceVersioning.Database.MigrateAsync();
            }

            var configDirectory = CreateConfigurationDirectory(root);
            var catalog = CreateCatalog();
            var runner = new DatabaseMigratorCommandRunner(catalog);
            var exitCode = await InvokeRunnerAsync(
                runner, sourceConnectionString, "Sqlite", postgres.GetConnectionString(), "Postgres", configDirectory);

            Assert.Equal(0, exitCode);
            await using var target = new NpgsqlConnection(postgres.GetConnectionString());
            await target.OpenAsync();
            await using var read = target.CreateCommand();
            read.CommandText = """
                SELECT "Name" FROM "ArticleCategories"
                WHERE "Key" = 'a0000000-0000-0000-0000-000000000001'
                """;
            Assert.Equal("runner source", await read.ExecuteScalarAsync());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RunAsync_ReturnsFailureWhenPostgresSourceCannotBeOpened()
    {
        using var testConfiguration = new ConfigurationManager();
        testConfiguration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = testConfiguration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = PostgresTestContainer.Builder(image)
            .WithLabel("behind.test", "database-migrator-command-failure")
            .Build();
        await postgres.StartAsync();

        var root = CreateTestDirectory();
        try
        {
            var missingDatabaseConnectionString = new NpgsqlConnectionStringBuilder(postgres.GetConnectionString())
            {
                Database = $"missing_{Guid.NewGuid():N}"
            }.ConnectionString;
            var targetConnectionString = $"Data Source={Path.Combine(root, "target.db")}";
            var runner = new DatabaseMigratorCommandRunner(CreateCatalog());

            var exitCode = await InvokeRunnerAsync(
                runner, missingDatabaseConnectionString, "Postgres", targetConnectionString, "Sqlite",
                CreateConfigurationDirectory(root));

            Assert.Equal(1, exitCode);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static ModuleCatalog CreateCatalog() =>
        ModuleCatalog.Create([CoreModule.Descriptor, DatabaseMigratorModule.Descriptor]).Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)),
            catalog => catalog);

    private static string CreateTestDirectory()
    {
        var root = Path.Combine(Path.GetTempPath(), $"database-migrator-command-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    private static string CreateConfigurationDirectory(string root)
    {
        var directory = Path.Combine(root, "config");
        Directory.CreateDirectory(directory);
        foreach (var file in new[] { "database.json", "backend.json", "email.json" })
        {
            File.WriteAllText(Path.Combine(directory, file), "{}");
        }
        File.WriteAllText(
            Path.Combine(directory, "databasemigrator.json"),
            """
            {
              "DatabaseMigrator": {
                "IncrementalEnabled": true,
                "IncrementalMappings": [
                  {
                    "Table": "ArticleCategories",
                    "SequenceColumn": "Version"
                  }
                ]
              }
            }
            """);

        return directory;
    }

    private static async Task<int> InvokeRunnerAsync(
        IDatabaseMigratorCommand runner,
        string sourceConnectionString,
        string sourceProvider,
        string targetConnectionString,
        string targetProvider,
        string configDirectory)
    {
        var root = new RootCommand().AddDatabaseMigratorCommand(runner);
        return await root.Parse([
            "database-migrator",
            "--source-connection-string", sourceConnectionString,
            "--source-provider", sourceProvider,
            "--target-connection-string", targetConnectionString,
            "--target-provider", targetProvider,
            "--config-directory", configDirectory
        ]).InvokeAsync();
    }
}
