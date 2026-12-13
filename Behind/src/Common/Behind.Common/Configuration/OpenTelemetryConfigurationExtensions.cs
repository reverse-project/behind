using Behind.Common;
using OpenTelemetry;

namespace Behind.Common.Configuration;

public static class OpenTelemetryConfigurationExtensions
{
    extension(Option<OpenTelemetryConfiguration> configuration)
    {
        public void ApplyIfEnabled(Action<OpenTelemetryConfiguration, OpenTelemetryBuilder> action, OpenTelemetryBuilder builder)
        {
            configuration.Match(
                () => { },
                value =>
                {
                    if (value.IsEnabled)
                    {
                        action(value, builder);
                    }
                });
        }

        public Option<OpenTelemetryConfiguration> ApplyTraces(
            Action<OpenTelemetryConfiguration.OtlpExporterConfiguration,
                List<OpenTelemetryConfiguration.Instrumentation>> action)
        {
            configuration.Match(
                () => { },
                value =>
                {
                    if (value.Traces?.IsEnabled == true)
                    {
                        action(value.Traces, value.Traces.Instruments?.Distinct().ToList() ?? []);
                    }
                });

            return configuration;
        }

        public Option<OpenTelemetryConfiguration> ApplyMetrics(
            Action<OpenTelemetryConfiguration.OtlpExporterConfiguration,
                List<OpenTelemetryConfiguration.Instrumentation>> action)
        {
            configuration.Match(
                () => { },
                value =>
                {
                    if (value.Metrics?.IsEnabled == true)
                    {
                        action(value.Metrics, value.Metrics.Instruments?.Distinct().ToList() ?? []);
                    }
                });

            return configuration;
        }

        public Option<OpenTelemetryConfiguration> ApplyLogging(
            Action<OpenTelemetryConfiguration.LoggingConfiguration, List<OpenTelemetryConfiguration.Instrumentation>>
                action)
        {
            configuration.Match(
                () => { },
                value =>
                {
                    if (value.Logging?.IsEnabled == true)
                    {
                        action(value.Logging, value.Logging.Instruments?.Distinct().ToList() ?? []);
                    }
                });

            return configuration;
        }
    }

    extension(OpenTelemetryConfiguration.OtlpExporterConfiguration oec)
    {
        public void Apply(
            Action<OpenTelemetryConfiguration.OtlpExporterConfiguration> action
        )
        {
            if (oec.IsEnabled)
            {
                action(oec);
            }
        }
    }

    extension(OpenTelemetryConfiguration.LoggingConfiguration lc)
    {
        public void Apply(
            Action<OpenTelemetryConfiguration.LoggingConfiguration> action
        )
        {
            if (lc.IsEnabled)
            {
                action(lc);
            }
        }

        public OpenTelemetryConfiguration.LoggingConfiguration Apply<T>(T value, Action<T> action)
        {
            lc.NotNull(_ => action(value));

            return lc;
        }
    }

    extension<T>(T instrumentation) where T : OpenTelemetryConfiguration.Instrumentation
    {
        public void Apply(
            IEnumerable<T> instruments,
            Action action
        )
        {
            if (instruments.Contains(instrumentation))
            {
                action();
            }
        }
    }

    extension(Option<OpenTelemetryConfiguration.Instrumentation> instrumentation)
    {
        public void Apply(
            IEnumerable<OpenTelemetryConfiguration.Instrumentation> instruments,
            Action action
        ) =>
            instrumentation.Match(
                () => { },
                value => value.Apply(instruments, action));

        public Option<OpenTelemetryConfiguration.Instrumentation> ApplyChain(
            IEnumerable<OpenTelemetryConfiguration.Instrumentation> instruments,
            Action action,
            Option<OpenTelemetryConfiguration.Instrumentation> next)
        {
            instrumentation.Apply(instruments, action);
            return next;
        }
    }
}
