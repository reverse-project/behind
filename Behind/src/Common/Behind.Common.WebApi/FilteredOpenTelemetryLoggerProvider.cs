using Behind.Common.Configuration;
using Microsoft.Extensions.Logging;

namespace Behind.Common.WebApi;

[ProviderAlias("OpenTelemetry")]
internal sealed class FilteredOpenTelemetryLoggerProvider(
    ILoggerProvider provider,
    Func<OpenTelemetryConfiguration.LoggingFilterConfiguration?> filter) : ILoggerProvider, ISupportExternalScope
{
    public ILogger CreateLogger(string categoryName) =>
        new FilteredLogger(provider.CreateLogger(categoryName), categoryName, filter);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
    {
        if (provider is ISupportExternalScope scoped)
        {
            scoped.SetScopeProvider(scopeProvider);
        }
    }

    public void Dispose() => provider.Dispose();

    private sealed class FilteredLogger(
        ILogger logger,
        string category,
        Func<OpenTelemetryConfiguration.LoggingFilterConfiguration?> getFilter) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => logger.BeginScope(state);

        public bool IsEnabled(LogLevel logLevel) => Allows(logLevel) && logger.IsEnabled(logLevel);

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (Allows(logLevel))
            {
                logger.Log(logLevel, eventId, state, exception, formatter);
            }
        }

        private bool Allows(LogLevel level)
        {
            var filter = getFilter();
            if (filter is null)
            {
                return true;
            }

            var selected = filter.Overrides?
                .Where(item => !string.IsNullOrWhiteSpace(item.Source)
                    && (category.Equals(item.Source, StringComparison.OrdinalIgnoreCase)
                        || category.StartsWith(item.Source + ".", StringComparison.OrdinalIgnoreCase)))
                .OrderByDescending(item => item.Source.Length)
                .FirstOrDefault()?.Level ?? filter.Default;

            if (string.IsNullOrEmpty(selected))
            {
                return true;
            }

            if (!Enum.GetNames<LogLevel>().Contains(selected, StringComparer.Ordinal)
                || !Enum.TryParse<LogLevel>(selected, false, out var minimum)
                || !Enum.IsDefined(minimum))
            {
                throw new InvalidOperationException($"Invalid OpenTelemetry logging filter level '{selected}'.");
            }

            return minimum != LogLevel.None && level >= minimum;
        }
    }

}
