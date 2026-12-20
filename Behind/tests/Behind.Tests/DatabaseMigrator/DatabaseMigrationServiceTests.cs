using System.Text.Json;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Behind.Tests.DatabaseMigrator;

public sealed class DatabaseMigrationServiceTests
{
    [Fact]
    public async Task ReportsProgressAndRejectsConcurrentStarts()
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);

        Assert.True(service.TryStart());
        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(new MigrationProgress(MigrationState.Running, "copy", 3), service.Progress);
        Assert.False(service.TryStart());
        operation.Complete.TrySetResult();
        await WaitForState(service, MigrationState.Succeeded);
        Assert.Equal(3, service.Progress.RowsCopied);
        await service.StopAsync(CancellationToken.None);
        Assert.False(service.TryStart());
    }

    [Fact]
    public async Task AbortsTheRunningOperationAndCanRunAgain()
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);

        Assert.True(service.TryStart());
        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(service.Abort());
        await WaitForState(service, MigrationState.Aborted);
        Assert.False(service.Abort());
        operation.Complete.TrySetResult();
        Assert.True(service.TryStart());
        await WaitForState(service, MigrationState.Succeeded);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StopsTheRunningOperationAndRejectsFutureStarts()
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);

        Assert.True(service.TryStart());
        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);
        Assert.Equal(MigrationState.Aborted, service.Progress.State);
        Assert.False(service.TryStart());
    }

    [Fact]
    public async Task RecordsOperationFailureWithoutExposingException()
    {
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation, FailingOperation>()
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);

        Assert.True(service.TryStart());
        await WaitForState(service, MigrationState.Failed);
        Assert.Equal("starting", service.Progress.Stage);
        Assert.Equal(
            "The migration failed. Check server logs for details.",
            service.Progress.Error.GetOrElse(string.Empty));
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task StatusIncludesSafeMigrationError()
    {
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation, SafeFailureOperation>()
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);

        Assert.True(service.TryStart());
        await WaitForState(service, MigrationState.Failed);
        var response = Assert.IsAssignableFrom<IValueHttpResult>(DatabaseMigratorEndpoints.Status(service));
        var json = JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal("Failed", json.GetProperty("state").GetString());
        Assert.Equal("ContactForms is missing.", json.GetProperty("error").GetString());
        await service.StopAsync(CancellationToken.None);
    }

    private static async Task WaitForState(DatabaseMigrationService service, MigrationState state)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (service.Progress.State != state)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private sealed class ControlledOperation : IDatabaseMigrationOperation
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ExecuteAsync(IProgress<MigrationProgress> progress, bool incremental, CancellationToken cancellationToken)
        {
            progress.Report(new MigrationProgress(MigrationState.Running, "copy", 3));
            Started.TrySetResult();
            await Complete.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class FailingOperation : IDatabaseMigrationOperation
    {
        public Task ExecuteAsync(IProgress<MigrationProgress> progress, bool incremental, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("private connection details");
    }

    private sealed class SafeFailureOperation : IDatabaseMigrationOperation
    {
        public Task ExecuteAsync(IProgress<MigrationProgress> progress, bool incremental, CancellationToken cancellationToken) =>
            throw new DatabaseMigrationException("ContactForms is missing.");
    }
}
