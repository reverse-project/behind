using Behind.Common.Database.Modules;
using Behind.Core.Database.Postgres;
using Behind.Operator.Database;
using Behind.Operator.Database.Migrator;
using Behind.Operator.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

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
        await migration.Database.MigrateAsync();
        await using var context = new OperatorTestContext(new DbContextOptionsBuilder<OperatorTestContext>()
            .UseNpgsql(postgres.GetConnectionString()).Options);

        await OperatorDatabaseTests.ExercisePersistence(context);
        await migration.Database.MigrateAsync();

        Assert.Empty(await migration.Database.GetPendingMigrationsAsync());
        Assert.False(migration.Database.HasPendingModelChanges());
        if (populated)
        {
            Assert.Equal("Existing content", (await core.ContentAgeOptions.SingleAsync(item => item.Age == 99)).Name);
        }
    }
}
