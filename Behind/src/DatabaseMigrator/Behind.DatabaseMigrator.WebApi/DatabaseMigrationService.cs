using System.Threading.Channels;
using Behind.Common;
using Behind.DatabaseMigrator.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.DatabaseMigrator.WebApi;

public sealed class DatabaseMigrationService(
    IServiceScopeFactory scopes,
    ILogger<DatabaseMigrationService> logger) : BackgroundService
{
    private readonly object _gate = new();
    private readonly Channel<Run> _runs = Channel.CreateUnbounded<Run>(
        new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private MigrationProgress _progress = new(MigrationState.Idle, string.Empty, 0);
    private Option<Run> _current = None;
    private bool _stopping;

    public MigrationProgress Progress
    {
        get
        {
            lock (_gate)
            {
                return _progress;
            }
        }
    }

    public bool TryStart()
    {
        return TryStart(false);
    }

    public bool TryStartIncremental()
    {
        return TryStart(true);
    }

    private bool TryStart(bool incremental)
    {
        lock (_gate)
        {
            if (_stopping || _current.AsEnumerable().Any())
            {
                return false;
            }

            var run = new Run(new CancellationTokenSource(), incremental);
            if (!_runs.Writer.TryWrite(run))
            {
                run.Cancellation.Dispose();
                return false;
            }

            _current = Some(run);
            _progress = new MigrationProgress(MigrationState.Queued, string.Empty, 0);
            return true;
        }
    }

    public bool Abort()
    {
        Option<Run> current;
        lock (_gate)
        {
            current = _current;
            if (!current.AsEnumerable().Any() || _progress.State == MigrationState.Aborting)
            {
                return false;
            }

            _progress = _progress with { State = MigrationState.Aborting };
        }

        foreach (var run in current.AsEnumerable())
        {
            Cancel(run);
        }

        return true;
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _stopping = true;
            _runs.Writer.TryComplete();
        }

        Abort();
        await base.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var run in _runs.Reader.ReadAllAsync())
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(run.Cancellation.Token, stoppingToken);
            try
            {
                linked.Token.ThrowIfCancellationRequested();
                SetProgress(run, new MigrationProgress(MigrationState.Running, "starting", 0));
                await using var scope = scopes.CreateAsyncScope();
                var operation = scope.ServiceProvider.GetRequiredService<IDatabaseMigrationOperation>();
                await operation.ExecuteAsync(
                    new ProgressReporter(progress => SetProgress(run, progress)),
                    run.Incremental,
                    linked.Token);
                Finish(run, MigrationState.Succeeded);
            }
            catch (OperationCanceledException) when (linked.IsCancellationRequested)
            {
                Finish(run, MigrationState.Aborted);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Database migration failed");
                var error = exception is DatabaseMigrationException migrationException
                    ? Some(migrationException.Message)
                    : Some("The migration failed. Check server logs for details.");
                Finish(run, MigrationState.Failed, error);
            }
        }
    }

    private void SetProgress(Run run, MigrationProgress progress)
    {
        lock (_gate)
        {
            if (_current.AsEnumerable().Any(current => ReferenceEquals(current, run))
                && _progress.State != MigrationState.Aborting)
            {
                _progress = progress with { State = MigrationState.Running };
            }
        }
    }

    private void Finish(Run run, MigrationState state, Option<string> error = default)
    {
        lock (_gate)
        {
            if (_current.AsEnumerable().Any(current => ReferenceEquals(current, run)))
            {
                _progress = _progress with { State = state, Error = error };
                _current = None;
            }
        }

        run.Cancellation.Dispose();
    }

    private static void Cancel(Run run)
    {
        try
        {
            run.Cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private sealed record Run(CancellationTokenSource Cancellation, bool Incremental);

    private sealed class ProgressReporter(Action<MigrationProgress> report) : IProgress<MigrationProgress>
    {
        public void Report(MigrationProgress value) => report(value);
    }
}
