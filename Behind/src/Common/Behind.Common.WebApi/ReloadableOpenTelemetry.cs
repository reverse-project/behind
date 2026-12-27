using System.Diagnostics;
using System.Text.Json;
using Behind.Common.Configuration;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Behind.Common.WebApi;

internal sealed class ReloadableOpenTelemetry : IDisposable
{
    private readonly IConfiguration _configuration;
    private readonly IServiceProvider _services;
    private readonly IServiceCollection _descriptors;
    private readonly ReaderWriterLockSlim _lock = new();
    private readonly Lock _signalLock = new();
    private readonly SemaphoreSlim _changes = new(0, 1);
    private readonly CancellationTokenSource _stopping = new();
    private readonly IDisposable _subscription;
    private readonly Task _worker;
    private OpenTelemetryPipeline? _pipeline;
    private OpenTelemetryConfiguration.LoggingFilterConfiguration? _filter;
    private string? _configurationJson;
    private IExternalScopeProvider? _scopes;
    private int _pending;
    private bool _stopped;

    public OpenTelemetryConfiguration.LoggingFilterConfiguration? Filter
    {
        get
        {
            EnsureInitialized();
            return Volatile.Read(ref _filter);
        }
    }

    public ReloadableOpenTelemetry(
        IConfiguration configuration,
        IServiceProvider services,
        IServiceCollection descriptors)
    {
        _configuration = configuration;
        _services = services;
        _descriptors = descriptors;
        _subscription = ChangeToken.OnChange(configuration.GetReloadToken, RequestReload);
        _worker = Task.Run(ProcessChangesAsync);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        EnsureInitialized();
        RequestReload();
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_signalLock)
        {
            _stopped = true;
        }
        _subscription.Dispose();
        await _stopping.CancelAsync();
        await _worker.WaitAsync(cancellationToken);
    }

    public T Use<T>(Func<OpenTelemetryPipeline, T> action)
    {
        EnsureInitialized();
        _lock.EnterReadLock();
        try
        {
            return action(_pipeline!);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public IDisposable? BeginScope<T>(T state) where T : notnull
    {
        _lock.EnterReadLock();
        try
        {
            return _scopes?.Push(state);
        }
        finally
        {
            _lock.ExitReadLock();
        }
    }

    public void SetScopeProvider(IExternalScopeProvider scopes)
    {
        _lock.EnterWriteLock();
        try
        {
            _scopes = scopes;
            if (_pipeline?.Logger is ISupportExternalScope logging)
            {
                logging.SetScopeProvider(scopes);
            }
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private void EnsureInitialized()
    {
        if (Volatile.Read(ref _pipeline) is not null)
        {
            return;
        }

        _lock.EnterUpgradeableReadLock();
        try
        {
            if (_pipeline is null)
            {
                var configuration = ReadConfiguration();
                var pipeline = OpenTelemetryPipeline.Create(configuration, _configuration, _services, _descriptors);
                _lock.EnterWriteLock();
                try
                {
                    if (_scopes is not null && pipeline.Logger is ISupportExternalScope logging)
                    {
                        logging.SetScopeProvider(_scopes);
                    }
                    Volatile.Write(ref _pipeline, pipeline);
                    Volatile.Write(ref _filter, configuration?.Logging?.Filter);
                    _configurationJson = PipelineConfigurationJson(configuration);
                    RequestReload();
                }
                finally
                {
                    _lock.ExitWriteLock();
                }
            }
        }
        finally
        {
            _lock.ExitUpgradeableReadLock();
        }
    }

    private OpenTelemetryConfiguration? ReadConfiguration()
    {
        var configuration = _configuration.GetSection(OpenTelemetryConfiguration.SectionName)
            .Get<OpenTelemetryConfiguration>(options => options.ErrorOnUnknownConfiguration = true);
        OpenTelemetryPipeline.Validate(configuration);
        return configuration;
    }

    private void RequestReload()
    {
        lock (_signalLock)
        {
            if (!_stopped && Interlocked.Exchange(ref _pending, 1) == 0)
            {
                _changes.Release();
            }
        }
    }

    private async Task ProcessChangesAsync()
    {
        while (true)
        {
            try
            {
                await _changes.WaitAsync(_stopping.Token);
            }
            catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
            {
                return;
            }

            Interlocked.Exchange(ref _pending, 0);
            try
            {
                Reload();
            }
            catch (Exception exception)
            {
                ReportFailure(exception, "Reloading OpenTelemetry failed; the previous configuration remains active");
            }
        }
    }

    private void Reload()
    {
        var configuration = ReadConfiguration();
        var json = PipelineConfigurationJson(configuration);
        _lock.EnterReadLock();
        try
        {
            if (_pipeline is null)
            {
                return;
            }
            if (json == _configurationJson)
            {
                Volatile.Write(ref _filter, configuration?.Logging?.Filter);
                return;
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }

        var replacement = OpenTelemetryPipeline.Create(configuration, _configuration, _services, _descriptors);
        OpenTelemetryPipeline previous;
        _lock.EnterWriteLock();
        try
        {
            if (_scopes is not null && replacement.Logger is ISupportExternalScope logging)
            {
                logging.SetScopeProvider(_scopes);
            }
            previous = _pipeline!;
            Volatile.Write(ref _pipeline, replacement);
            Volatile.Write(ref _filter, configuration?.Logging?.Filter);
            _configurationJson = json;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
        try
        {
            previous.Dispose();
        }
        catch (Exception exception)
        {
            ReportFailure(exception, "The new OpenTelemetry configuration is active, but the previous provider could not be disposed");
        }
    }

    private void ReportFailure(Exception exception, string message)
    {
        try
        {
            _services.GetRequiredService<ILoggerFactory>()
                .CreateLogger<ReloadableOpenTelemetry>()
                .LogError(exception, "{Message}", message);
        }
        catch (Exception loggingException)
        {
            Console.Error.WriteLine($"{message}: {exception}. Logging also failed: {loggingException}");
        }
    }

    private static string PipelineConfigurationJson(OpenTelemetryConfiguration? configuration) =>
        JsonSerializer.Serialize(configuration?.Logging is { } logging
            ? configuration with { Logging = logging with { Filter = null } }
            : configuration);

    public void Dispose()
    {
        lock (_signalLock)
        {
            _stopped = true;
        }
        _subscription.Dispose();
        _stopping.Cancel();
        _worker.GetAwaiter().GetResult();
        _lock.EnterWriteLock();
        try
        {
            _pipeline?.Dispose();
            _pipeline = null;
        }
        finally
        {
            _lock.ExitWriteLock();
        }
        _lock.Dispose();
        _changes.Dispose();
        _stopping.Dispose();
    }
}

internal sealed class OpenTelemetryFlush(ReloadableOpenTelemetry telemetry) : IOpenTelemetryFlush
{
    public bool ForceFlush(int timeoutMilliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(timeoutMilliseconds);
        return telemetry.Use(pipeline =>
        {
            var elapsed = Stopwatch.StartNew();
            var succeeded = true;
            int Remaining() => Math.Max(0, timeoutMilliseconds - (int)Math.Min(int.MaxValue, elapsed.ElapsedMilliseconds));
            if (pipeline.Traces is { } traces)
            {
                var remaining = Remaining();
                succeeded &= remaining > 0 && traces.ForceFlush(remaining);
            }
            if (pipeline.Metrics is { } metrics)
            {
                var remaining = Remaining();
                succeeded &= remaining > 0 && metrics.ForceFlush(remaining);
            }
            if (pipeline.Logs is { } logs)
            {
                var remaining = Remaining();
                succeeded &= remaining > 0 && logs.ForceFlush(remaining);
            }
            return succeeded;
        });
    }
}

[ProviderAlias("OpenTelemetry")]
internal sealed class ReloadableOpenTelemetryLoggerProvider(ReloadableOpenTelemetry telemetry)
    : ILoggerProvider, ISupportExternalScope
{
    public ILogger CreateLogger(string categoryName) => new Logger(telemetry, categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) => telemetry.SetScopeProvider(scopeProvider);

    public void Dispose()
    {
    }

    private sealed class Logger(ReloadableOpenTelemetry telemetry, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => telemetry.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) =>
            telemetry.Use(pipeline => pipeline.Logger?.CreateLogger(category).IsEnabled(logLevel) == true);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            telemetry.Use(pipeline =>
            {
                pipeline.Logger?.CreateLogger(category).Log(logLevel, eventId, state, exception, formatter);
                return true;
            });
    }
}
