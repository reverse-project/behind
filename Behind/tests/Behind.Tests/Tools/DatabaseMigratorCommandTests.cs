using Behind.Common;
using Behind.Core.Tools;
using System.CommandLine;
using Xunit;

namespace Behind.Tests.Tools;

public sealed class DatabaseMigratorCommandTests
{
    [Fact]
    public async Task Invoke_UsesConnectionStringKeysAndProviders()
    {
        var migrator = new CapturingMigrator();
        var root = new RootCommand().AddDatabaseMigratorCommand(migrator);

        var exitCode = await root.Parse([
            "database-migrator",
            "--source", "SourceConnection",
            "--source-provider", "Sqlite",
            "--target", "TargetConnection",
            "--target-provider", "Postgres",
            "--config-directory", "/app/config"
        ]).InvokeAsync();

        Assert.Equal(0, exitCode);
        var request = Assert.Single(migrator.Request.AsEnumerable());
        Assert.Equal("SourceConnection", Assert.Single(request.SourceKey.AsEnumerable()));
        Assert.Empty(request.SourceConnectionString.AsEnumerable());
        Assert.Equal("Sqlite", request.SourceProvider);
        Assert.Equal("TargetConnection", Assert.Single(request.TargetKey.AsEnumerable()));
        Assert.Empty(request.TargetConnectionString.AsEnumerable());
        Assert.Equal("Postgres", request.TargetProvider);
        Assert.Equal("/app/config", request.ConfigurationDirectory);
    }

    [Fact]
    public async Task Invoke_AcceptsConnectionStringsInsteadOfKeys()
    {
        var migrator = new CapturingMigrator();
        var root = new RootCommand().AddDatabaseMigratorCommand(migrator);

        var exitCode = await root.Parse([
            "database-migrator",
            "--source-connection-string", "Data Source=source.db",
            "--source-provider", "Sqlite",
            "--target-connection-string", "Host=database;Database=target",
            "--target-provider", "Postgres"
        ]).InvokeAsync();

        Assert.Equal(0, exitCode);
        var request = Assert.Single(migrator.Request.AsEnumerable());
        Assert.Empty(request.SourceKey.AsEnumerable());
        Assert.Equal("Data Source=source.db", Assert.Single(request.SourceConnectionString.AsEnumerable()));
        Assert.Empty(request.TargetKey.AsEnumerable());
        Assert.Equal("Host=database;Database=target", Assert.Single(request.TargetConnectionString.AsEnumerable()));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Invoke_RejectsConnectionKeyAndConnectionStringForEachEndpoint(
        bool duplicateSource,
        bool duplicateTarget)
    {
        var migrator = new CapturingMigrator();
        var root = new RootCommand().AddDatabaseMigratorCommand(migrator);
        var arguments = new List<string> { "database-migrator" };
        if (duplicateSource)
        {
            arguments.AddRange(["--source", "Source", "--source-connection-string", "Data Source=source.db"]);
        }
        else
        {
            arguments.AddRange(["--source", "Source"]);
        }
        arguments.Add("--source-provider");
        arguments.Add("Sqlite");
        if (duplicateTarget)
        {
            arguments.AddRange(["--target", "Target", "--target-connection-string", "Data Source=target.db"]);
        }
        else
        {
            arguments.AddRange(["--target", "Target"]);
        }
        arguments.AddRange(["--target-provider", "Sqlite"]);

        var exitCode = await root.Parse(arguments).InvokeAsync();

        Assert.Equal(2, exitCode);
        Assert.Empty(migrator.Request.AsEnumerable());
    }

    [Fact]
    public async Task Invoke_RejectsInvalidConnectionOrProviderOptions()
    {
        string[][] invalidArguments =
        [
            ["--source-provider", "Sqlite", "--target-provider", "Postgres"],
            ["--source", "Source", "--source-connection-string", "Data Source=source.db", "--source-provider", "Sqlite",
                "--target", "Target", "--target-provider", "Postgres"],
            ["--source", "Source", "--source-provider", "Sqlite", "--target", "Target"],
            ["--source", "Source", "--source-provider", "Invalid", "--target", "Target", "--target-provider", "Postgres"],
            ["--source", "Source", "--source-provider", "Sqlite", "--target", "Target", "--target-provider", "Invalid"]
        ];

        foreach (var arguments in invalidArguments)
        {
            var migrator = new CapturingMigrator();
            var root = new RootCommand().AddDatabaseMigratorCommand(migrator);
            var exitCode = await root.Parse(["database-migrator", ..arguments]).InvokeAsync();

            Assert.Equal(2, exitCode);
            Assert.Empty(migrator.Request.AsEnumerable());
        }
    }

    private sealed class CapturingMigrator : IDatabaseMigratorCommand
    {
        public Behind.Common.Option<DatabaseMigratorCommandRequest> Request { get; private set; } =
            FunctionalExtensions.None;

        public Task<int> RunAsync(DatabaseMigratorCommandRequest request, CancellationToken cancellationToken)
        {
            Request = FunctionalExtensions.Some(request);
            return Task.FromResult(0);
        }
    }
}
