using System.Text.Json;
using System.Diagnostics;
using Behind.Common.Modules;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;

namespace Behind.Tests.DatabaseMigrator;

public sealed class DatabaseMigratorFrontendTests
{
    private static readonly ModuleCatalog Catalog =
        ModuleCatalog.Create([DatabaseMigratorModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);

    [Theory]
    [InlineData("en-US")]
    [InlineData("hu-HU")]
    public void LocaleBundles_ExposeMigratorMessages(string code)
    {
        var file = EmbeddedFrontend.CreateFileProvider(null, Catalog)
            .GetFileInfo($"modules/database-migrator/locales/{code}.json");
        Assert.True(file.Exists);

        using var stream = file.CreateReadStream();
        using var document = JsonDocument.Parse(stream);
        var messages = document.RootElement.GetProperty("messages");

        Assert.Equal(JsonValueKind.Object, messages.ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(messages.GetProperty("databaseMigrator.title").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(messages.GetProperty("databaseMigrator.started").GetString()));
        foreach (var state in Enum.GetNames<MigrationState>())
        {
            Assert.False(string.IsNullOrWhiteSpace(messages.GetProperty($"databaseMigrator.state.{state}").GetString()));
        }
        foreach (var stage in new[] { "starting", "open-connections", "align-migrations", "full-copy", "incremental-copy", "complete" })
        {
            Assert.False(string.IsNullOrWhiteSpace(messages.GetProperty($"databaseMigrator.stage.{stage}").GetString()));
        }
        Assert.Contains("{0}", messages.GetProperty("databaseMigrator.copyTable").GetString());
        Assert.Contains("{0}", messages.GetProperty("databaseMigrator.incrementalTable").GetString());
        foreach (var name in new[] { "SourceKey", "TargetKey", "SourceProvider", "TargetProvider" })
        {
            Assert.False(string.IsNullOrWhiteSpace(messages.GetProperty($"settings.fields.DatabaseMigrator.{name}").GetString()));
        }
    }

    [Fact]
    public async Task StatusPollingDisplaysFailureFromTheSharedResponse()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Behind.Tests.csproj")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var start = new ProcessStartInfo("node")
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add(Path.Combine(directory.FullName, "DatabaseMigrator", "DatabaseMigratorFrontend.test.js"));
        start.ArgumentList.Add(Path.GetFullPath(Path.Combine(directory.FullName, "../../src/Core/Behind.Core.WebApi/Frontend")));
        start.ArgumentList.Add(Path.GetFullPath(Path.Combine(directory.FullName,
            "../../src/DatabaseMigrator/Behind.DatabaseMigrator.WebApi/Frontend/modules/database-migrator")));
        using var process = Process.Start(start);
        Assert.NotNull(process);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, (await output) + (await error));
    }
}
