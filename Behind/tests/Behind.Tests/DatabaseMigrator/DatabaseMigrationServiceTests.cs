using System.Text.Json;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.Core.WebApi.Scheduling;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Behind.Tests.DatabaseMigrator;

public sealed class DatabaseMigrationServiceTests
{
    [Fact]
    public async Task EndpointsRejectDuplicateStartsAndAbortsWhileQueued()
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);

        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(DatabaseMigratorEndpoints.Abort(service)).StatusCode);
        Assert.Equal(202, Assert.IsAssignableFrom<IStatusCodeHttpResult>(DatabaseMigratorEndpoints.Start(service)).StatusCode);
        Assert.Equal(MigrationState.Queued, service.Progress.State);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(DatabaseMigratorEndpoints.Start(service)).StatusCode);
        Assert.Equal(202, Assert.IsAssignableFrom<IStatusCodeHttpResult>(DatabaseMigratorEndpoints.Abort(service)).StatusCode);
        Assert.Equal(MigrationState.Aborting, service.Progress.State);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(DatabaseMigratorEndpoints.Abort(service)).StatusCode);

        await service.StartAsync(CancellationToken.None);
        await WaitForState(service, MigrationState.Aborted);
        Assert.False(operation.Started.Task.IsCompleted);
        await service.StopAsync(CancellationToken.None);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(DatabaseMigratorEndpoints.Start(service)).StatusCode);
    }

    [Fact]
    public async Task MigratorRoutesKeepAuthorizationAndExposeModuleMetadata()
    {
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation, FailingOperation>()
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await using var application = WebApplication.CreateBuilder().Build();

        application.MapDatabaseMigratorEndpoints(service);

        var routes = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<ModuleEndpoint>() is not null)
            .ToArray();
        Assert.Equal(3, routes.Length);
        Assert.All(routes, endpoint =>
        {
            Assert.Equal(
                DatabaseMigratorModule.Descriptor.Key,
                endpoint.Metadata.GetMetadata<ModuleEndpoint>()!.Key);
            var authorization = endpoint.Metadata.GetMetadata<AuthorizeAttribute>();
            Assert.NotNull(authorization);
            Assert.Equal("RawDatabase.Manage", authorization.Policy);
        });
    }

    [Fact]
    public async Task ScheduledMigrationRejectsDisabledModule()
    {
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation, FailingOperation>()
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);
        var action = new DatabaseMigratorScheduledAction(
            service,
            CreateModuleAvailability(
                ("Backend:Modules:database-migrator", "false")));

        var result = await action.Run(
            new ScheduledActionInvocation(Guid.NewGuid(), "migration", DateTimeOffset.UtcNow,
                new Dictionary<string, string>()),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("Database migration module is disabled.", result.Summary);
        Assert.Equal(MigrationState.Idle, service.Progress.State);
        await service.StopAsync(CancellationToken.None);
    }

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
    public async Task UnexpectedCancellationExceptionIsReportedAsFailure()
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
        operation.Complete.TrySetException(new OperationCanceledException("unexpected cancellation"));
        await WaitForState(service, MigrationState.Failed);

        Assert.Equal("The migration failed. Check server logs for details.",
            service.Progress.Error.GetOrElse(string.Empty));
        Assert.Equal(3, service.Progress.RowsCopied);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AlreadyCancelledIncrementalRunDoesNotInvokeOperation()
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var completion = Assert.Single(service.TryStartIncremental(cancellation.Token).AsEnumerable());

        await service.StartAsync(CancellationToken.None);
        var result = await completion.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.True(result.Cancelled);
        Assert.Equal(MigrationState.Aborted, result.Progress.State);
        Assert.False(operation.Started.Task.IsCompleted);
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

    [Fact]
    public async Task ScheduledActionReportsItsRunAfterAReplacementStarts()
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);
        var action = new DatabaseMigratorScheduledAction(service, CreateModuleAvailability());
        var actionTask = action.Run(
            new ScheduledActionInvocation(Guid.NewGuid(), "migration", DateTimeOffset.UtcNow, new Dictionary<string, string>()),
            CancellationToken.None);

        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(service.Abort());
        await WaitForState(service, MigrationState.Aborted);
        Assert.True(service.TryStart());
        await WaitForState(service, MigrationState.Running);

        var result = await actionTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(result.Succeeded);
        Assert.Equal("Database migration was aborted.", result.Summary);
        Assert.Equal(MigrationState.Running, service.Progress.State);
        Assert.True(service.Abort());
        await WaitForState(service, MigrationState.Aborted);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ScheduledActionCancellationCancelsItsMigrationRun()
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var action = new DatabaseMigratorScheduledAction(service, CreateModuleAvailability());
        var actionTask = action.Run(
            new ScheduledActionInvocation(Guid.NewGuid(), "migration", DateTimeOffset.UtcNow, new Dictionary<string, string>()),
            cancellation.Token);

        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();

        var result = await actionTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(result.Succeeded);
        Assert.Equal("Database migration was cancelled.", result.Summary);
        await WaitForState(service, MigrationState.Aborted);
        Assert.True(service.TryStart());
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task ScheduledActionAwaitsCancelledRunCleanup()
    {
        var operation = new CleanupOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var action = new DatabaseMigratorScheduledAction(service, CreateModuleAvailability());
        var actionTask = action.Run(
            new ScheduledActionInvocation(Guid.NewGuid(), "migration", DateTimeOffset.UtcNow, new Dictionary<string, string>()),
            cancellation.Token);

        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        cancellation.Cancel();
        await operation.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(actionTask.IsCompleted);
        Assert.False(service.TryStart());
        operation.AllowCleanup.TrySetResult();
        var result = await actionTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(result.Succeeded);
        Assert.Equal("Database migration was cancelled.", result.Summary);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task AbortingMigrationIgnoresProgressReportedDuringCleanup()
    {
        var operation = new CleanupOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);
        Assert.True(service.TryStart());
        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        operation.Progress!.Report(new MigrationProgress(MigrationState.Running, "copy", 3));

        Assert.True(service.Abort());
        await operation.CancellationObserved.Task.WaitAsync(TimeSpan.FromSeconds(10));
        operation.Progress.Report(new MigrationProgress(MigrationState.Running, "late", 100));
        Assert.Equal(new MigrationProgress(MigrationState.Aborting, "copy", 3), service.Progress);
        operation.AllowCleanup.TrySetResult();
        await WaitForState(service, MigrationState.Aborted);
        Assert.Equal(new MigrationProgress(MigrationState.Aborted, "copy", 3), service.Progress);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task CompletedMigrationCannotOverwriteAReplacementRunsProgress()
    {
        var operation = new ReplacementOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);
        Assert.True(service.TryStart());
        var previous = await operation.FirstStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        operation.FirstComplete.TrySetResult();
        await WaitForState(service, MigrationState.Succeeded);
        Assert.True(service.TryStart());
        await operation.SecondStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));

        previous.Report(new MigrationProgress(MigrationState.Running, "old", 999));

        Assert.Equal(new MigrationProgress(MigrationState.Running, "current", 2), service.Progress);
        operation.SecondComplete.TrySetResult();
        await WaitForState(service, MigrationState.Succeeded);
        Assert.Equal(2, service.Progress.RowsCopied);
        await service.StopAsync(CancellationToken.None);
    }

    [Theory]
    [InlineData(MigrationState.Succeeded, true, "Copied 3 incremental database row(s).")]
    [InlineData(MigrationState.Failed, false, "Database migration failed.")]
    [InlineData(MigrationState.Aborted, false, "Database migration was aborted.")]
    public async Task CompletedRunOutcomeWinsOverLaterCancellation(
        MigrationState state, bool succeeded, string summary)
    {
        var operation = new ControlledOperation();
        await using var services = new ServiceCollection()
            .AddSingleton<IDatabaseMigrationOperation>(operation)
            .BuildServiceProvider();
        using var service = new DatabaseMigrationService(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<DatabaseMigrationService>.Instance);
        await service.StartAsync(CancellationToken.None);
        using var cancellation = new CancellationTokenSource();
        var action = new DatabaseMigratorScheduledAction(service, CreateModuleAvailability());
        Task<ScheduledActionResult> actionTask;
        Task<Action> continuation;
        using (var context = new DeferredSynchronizationContext())
        {
            continuation = context.Continuation.Task;
            actionTask = action.Run(
                new ScheduledActionInvocation(Guid.NewGuid(), "migration", DateTimeOffset.UtcNow, new Dictionary<string, string>()),
                cancellation.Token);
        }

        await operation.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (state == MigrationState.Aborted)
        {
            Assert.True(service.Abort());
        }
        else if (state == MigrationState.Failed)
        {
            operation.Complete.TrySetException(new InvalidOperationException("failure"));
        }
        else
        {
            operation.Complete.TrySetResult();
        }

        var resume = await continuation.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(state, service.Progress.State);
        Assert.False(actionTask.IsCompleted);
        cancellation.Cancel();
        resume();

        var result = await actionTask.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(succeeded, result.Succeeded);
        Assert.Equal(summary, result.Summary);
        await service.StopAsync(CancellationToken.None);
    }

    private static ModuleAvailability CreateModuleAvailability(
        params (string Key, string Value)[] values)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(
                value => value.Key,
                value => (string?)value.Value))
            .Build();
        return new ModuleAvailability(configuration);
    }

    private sealed class DeferredSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly SynchronizationContext? _previous = Current;

        public DeferredSynchronizationContext()
        {
            SetSynchronizationContext(this);
        }

        public TaskCompletionSource<Action> Continuation { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override void Post(SendOrPostCallback callback, object? state)
        {
            if (!Continuation.TrySetResult(() => callback(state)))
            {
                ThreadPool.QueueUserWorkItem(_ => callback(state));
            }
        }

        public void Dispose()
        {
            SetSynchronizationContext(_previous);
        }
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

    private sealed class CleanupOperation : IDatabaseMigrationOperation
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CancellationObserved { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowCleanup { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IProgress<MigrationProgress>? Progress { get; private set; }

        public async Task ExecuteAsync(IProgress<MigrationProgress> progress, bool incremental, CancellationToken cancellationToken)
        {
            Progress = progress;
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            finally
            {
                CancellationObserved.TrySetResult();
                await AllowCleanup.Task;
            }
        }
    }

    private sealed class ReplacementOperation : IDatabaseMigrationOperation
    {
        private int _runs;
        public TaskCompletionSource<IProgress<MigrationProgress>> FirstStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstComplete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource SecondComplete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task ExecuteAsync(IProgress<MigrationProgress> progress, bool incremental, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _runs) == 1)
            {
                progress.Report(new MigrationProgress(MigrationState.Running, "first", 1));
                FirstStarted.TrySetResult(progress);
                await FirstComplete.Task.WaitAsync(cancellationToken);
            }
            else
            {
                progress.Report(new MigrationProgress(MigrationState.Running, "current", 2));
                SecondStarted.TrySetResult();
                await SecondComplete.Task.WaitAsync(cancellationToken);
            }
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
