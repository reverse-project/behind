using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Behind.Operator.Database.Migrator;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Behind.Tests.Operator;

public sealed class OperatorMigratorTests
{
    [Theory]
    [InlineData("Database:Provider", true)]
    [InlineData("Database:Key", true)]
    [InlineData("ConnectionStrings:OperatorTest", true)]
    [InlineData("ConnectionStrings:OperatorTest", false)]
    [InlineData("Database:Key", false)]
    public void MissingOrEmptyConfigurationIsRejected(string field, bool missing)
    {
        var values = new Dictionary<string, string?>
        {
            ["Database:Provider"] = "Sqlite",
            ["Database:Key"] = "OperatorTest",
            ["ConnectionStrings:OperatorTest"] = "Data Source=:memory:"
        };
        if (missing)
        {
            values.Remove(field);
        }
        else
        {
            values[field] = " ";
        }
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true });
        builder.Configuration.AddInMemoryCollection(values);

        Assert.Throws<InvalidDataException>(() => builder.AddOperatorMigrator());
    }

    [Fact]
    public async Task ConsoleMigratesOnlyOperatorAndRerunsSafelyWithNonzeroExitForBadConfiguration()
    {
        var directory = Directory.CreateTempSubdirectory("behind-operator-migrator-").FullName;
        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(directory, "shared.db"),
                Pooling = false
            }.ToString();
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE ExistingContent (Value TEXT); INSERT INTO ExistingContent VALUES ('keep');";
                await command.ExecuteNonQueryAsync();
            }
            var config = await CreateConfiguration(directory, "Sqlite", connectionString);
            string[] arguments =
            [
                "--config", config, "--Database:Provider", "Sqlite", "--Database:Key", "OperatorTest",
                "--ConnectionStrings:OperatorTest", connectionString
            ];
            var first = await RunConsole(directory, ["--config", config]);
            Assert.True(first.ExitCode == 0, first.Error);
            await CreateConfiguration(directory, "Postgres", "not a connection string");
            var second = await RunConsole(directory, arguments);
            Assert.True(second.ExitCode == 0, second.Error);
            Assert.Contains("Applying 0 pending operator migrations", second.Output);

            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table'";
                await using var reader = await command.ExecuteReaderAsync();
                var tables = new List<string>();
                while (await reader.ReadAsync())
                {
                    tables.Add(reader.GetString(0));
                }
                Assert.Contains("OperatorGraphs", tables);
                Assert.Contains("OperatorRuns", tables);
                Assert.Contains("__operatorMigrationsHistory", tables);
                Assert.DoesNotContain("Users", tables);
                Assert.DoesNotContain("ActiveVersions", tables);
                Assert.DoesNotContain("__EFMigrationsHistory", tables);
            }
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync();
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT Value FROM ExistingContent";
                Assert.Equal("keep", await command.ExecuteScalarAsync());
            }
            var missingKey = Guid.NewGuid().ToString("N");
            var failed = await RunConsole(directory,
                ["--config", config, "--Database:Provider", "Sqlite", "--Database:Key", missingKey]);
            Assert.NotEqual(0, failed.ExitCode);
            Assert.Contains($"ConnectionStrings:{missingKey} is required.", failed.Error);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal static async Task<string> CreateConfiguration(string directory, string provider, string connection)
    {
        var path = Path.Combine(directory, "database.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new
        {
            Database = new { Provider = provider, Key = "OperatorTest" },
            ConnectionStrings = new Dictionary<string, string> { ["OperatorTest"] = connection }
        }));
        return path;
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunConsole(string directory, string[] arguments)
    {
        var solution = new DirectoryInfo(AppContext.BaseDirectory);
        while (solution is not null && !File.Exists(Path.Combine(solution.FullName, "Behind.slnx")))
        {
            solution = solution.Parent;
        }
        Assert.NotNull(solution);
        var configuration = typeof(OperatorMigrator).Assembly.GetCustomAttribute<AssemblyConfigurationAttribute>();
        Assert.NotNull(configuration);
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
                 {
                     "run", "--no-build", "--project",
                     Path.Combine(solution.FullName, "src", "Operator", "Behind.Operator.Database.Migrator",
                         "Behind.Operator.Database.Migrator.csproj"),
                     "--configuration", configuration.Configuration, "--"
                 }.Concat(arguments))
        {
            info.ArgumentList.Add(argument);
        }
        using var process = Process.Start(info) ?? throw new InvalidOperationException("The Operator migrator did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await output, await error);
    }
}
