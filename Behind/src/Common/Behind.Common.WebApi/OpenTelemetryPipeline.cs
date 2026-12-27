using System.Diagnostics;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenTelemetry;
using OpenTelemetry.Exporter;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Instrumentation = Behind.Common.Configuration.OpenTelemetryConfiguration.Instrumentation;

namespace Behind.Common.WebApi;

internal sealed class OpenTelemetryPipeline : IDisposable
{
    private readonly ServiceProvider _services;

    private OpenTelemetryPipeline(ServiceProvider services, OpenTelemetryConfiguration? configuration)
    {
        _services = services;
        if (configuration?.IsEnabled == true)
        {
            if (configuration.Traces?.IsEnabled == true)
            {
                Traces = services.GetRequiredService<TracerProvider>();
            }
            if (configuration.Metrics?.IsEnabled == true)
            {
                Metrics = services.GetRequiredService<MeterProvider>();
            }
            if (configuration.Logging?.IsEnabled == true)
            {
                Logs = services.GetRequiredService<LoggerProvider>();
                Logger = services.GetServices<ILoggerProvider>().OfType<OpenTelemetryLoggerProvider>().Single();
            }
        }
    }

    public TracerProvider? Traces { get; }
    public MeterProvider? Metrics { get; }
    public LoggerProvider? Logs { get; }
    public ILoggerProvider? Logger { get; }

    public static void Validate(OpenTelemetryConfiguration? configuration)
    {
        var filter = configuration?.Logging?.Filter;
        if (filter is not null)
        {
            if (!ValidLevel(filter.Default, true)
                || filter.Overrides?.Any(item => item is null || string.IsNullOrWhiteSpace(item.Source)
                    || item.Source != item.Source.Trim()
                    || !ValidLevel(item.Level, false)) == true
                || filter.Overrides?.Select(item => item.Source).Distinct(StringComparer.OrdinalIgnoreCase).Count()
                   != filter.Overrides?.Count)
            {
                throw new InvalidOperationException("The OpenTelemetry logging filter is invalid.");
            }
        }

        if (configuration?.IsEnabled != true)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(configuration.ServiceName))
        {
            throw new InvalidOperationException("OpenTelemetry service name is required when telemetry is enabled.");
        }
        ValidateExporter("Tracing", configuration.Traces?.IsEnabled == true,
            configuration.Traces?.Endpoint, configuration.Traces?.Protocol, configuration.Traces?.Instruments);
        ValidateExporter("Metrics", configuration.Metrics?.IsEnabled == true,
            configuration.Metrics?.Endpoint, configuration.Metrics?.Protocol, configuration.Metrics?.Instruments);
        ValidateExporter("Logging", configuration.Logging?.IsEnabled == true,
            configuration.Logging?.Endpoint, configuration.Logging?.Protocol, configuration.Logging?.Instruments);
    }

    private static bool ValidLevel(string? level, bool optional) =>
        string.IsNullOrEmpty(level) ? optional : Enum.GetNames<LogLevel>().Contains(level, StringComparer.Ordinal);

    private static void ValidateExporter(
        string signal,
        bool enabled,
        Uri? endpoint,
        OtlpExportProtocol? protocol,
        IEnumerable<Instrumentation>? instruments)
    {
        if (!enabled)
        {
            return;
        }
        if (instruments?.Contains(Instrumentation.OtlpExporter) == true && endpoint is null)
        {
            throw new InvalidOperationException($"OpenTelemetry {signal} OTLP exporter endpoint is required when OTLP exporter is enabled.");
        }
        if (protocol.HasValue && !Enum.IsDefined(protocol.Value))
        {
            throw new InvalidOperationException($"OpenTelemetry {signal} OTLP exporter protocol is invalid.");
        }
        if (endpoint is not null && (!endpoint.IsAbsoluteUri
                                     || endpoint.Scheme is not ("http" or "https")))
        {
            throw new InvalidOperationException($"OpenTelemetry {signal} OTLP exporter endpoint must use HTTP or HTTPS.");
        }
    }

    public static OpenTelemetryPipeline Create(
        OpenTelemetryConfiguration? configuration,
        IConfiguration applicationConfiguration,
        IServiceProvider applicationServices,
        IEnumerable<ServiceDescriptor> applicationDescriptors)
    {
        IServiceCollection services = new ServiceCollection();
        services.AddSingleton(applicationConfiguration);
        services.AddLogging();

        var descriptors = applicationDescriptors.ToArray();
        var registration = Array.FindIndex(descriptors, descriptor =>
            descriptor.ServiceType == typeof(ReloadableOpenTelemetry));
        if (registration < 0)
        {
            throw new InvalidOperationException("The OpenTelemetry runtime registration is missing.");
        }
        AddBuilderConfigurations(services, descriptors.Take(registration));

        foreach (var options in applicationServices.GetServices<IConfigureOptions<OtlpExporterOptions>>())
        {
            services.AddSingleton(options);
        }
        foreach (var options in applicationServices.GetServices<IPostConfigureOptions<OtlpExporterOptions>>())
        {
            services.AddSingleton(options);
        }
        foreach (var options in applicationServices.GetServices<IValidateOptions<OtlpExporterOptions>>())
        {
            services.AddSingleton(options);
        }

        var telemetry = services.AddOpenTelemetry();
        configuration.ToOption().ApplyIfEnabled(Configure, telemetry);
        AddBuilderConfigurations(services, descriptors.Skip(registration + 1));
        var provider = services.BuildServiceProvider();
        try
        {
            return new OpenTelemetryPipeline(provider, configuration);
        }
        catch
        {
            provider.Dispose();
            throw;
        }
    }

    private static void AddBuilderConfigurations(
        IServiceCollection services,
        IEnumerable<ServiceDescriptor> descriptors)
    {
        foreach (var descriptor in descriptors.Where(descriptor =>
                     descriptor.ServiceType.Assembly ==
                     typeof(OpenTelemetryDependencyInjectionTracingServiceCollectionExtensions).Assembly
                     || typeof(Sampler).IsAssignableFrom(descriptor.ServiceType)
                     || typeof(BaseProcessor<Activity>).IsAssignableFrom(descriptor.ServiceType)
                     || typeof(BaseProcessor<LogRecord>).IsAssignableFrom(descriptor.ServiceType)))
        {
            services.Add(descriptor);
        }
    }

    private static void Configure(OpenTelemetryConfiguration configuration, OpenTelemetryBuilder telemetry)
    {
        telemetry.ConfigureResource(resource => resource.AddService(configuration.ServiceName));
        configuration.ToOption().ApplyTraces((exporter, instruments) =>
        {
            telemetry.WithTracing(tracing =>
            {
                tracing.AddProcessor<CorrelationIdActivityProcessor>();
                Instrumentation.AspNetCoreInstrumentation.Apply(instruments, () => tracing.AddAspNetCoreInstrumentation());
                Instrumentation.HttpClientInstrumentation.Apply(instruments, () => tracing.AddHttpClientInstrumentation());
                Instrumentation.OtlpExporter.Apply(instruments, () =>
                    exporter.Endpoint.NotNull(endpoint => tracing.AddOtlpExporter(options =>
                    {
                        options.Endpoint = endpoint;
                        exporter.Protocol.NotNull(protocol => options.Protocol = protocol);
                    }), () => throw new InvalidOperationException("OpenTelemetry Tracing OTLP exporter endpoint is required when OTLP exporter is enabled.")));
            });
        }).ApplyMetrics((exporter, instruments) =>
        {
            telemetry.WithMetrics(metrics =>
            {
                Instrumentation.AspNetCoreInstrumentation.Apply(instruments, () => metrics.AddAspNetCoreInstrumentation());
                Instrumentation.HttpClientInstrumentation.Apply(instruments, () => metrics.AddHttpClientInstrumentation());
                Instrumentation.RuntimeInstrumentation.Apply(instruments, () => metrics.AddRuntimeInstrumentation());
                Instrumentation.OtlpExporter.Apply(instruments, () =>
                    exporter.Endpoint.NotNull(endpoint => metrics.AddOtlpExporter(options =>
                    {
                        options.Endpoint = endpoint;
                        exporter.Protocol.NotNull(protocol => options.Protocol = protocol);
                    }), () => throw new InvalidOperationException("OpenTelemetry Metrics OTLP exporter endpoint is required when OTLP exporter is enabled.")));
            });
        }).ApplyLogging((logging, instruments) =>
        {
            telemetry.WithLogging(logs =>
            {
                logs.AddProcessor<CorrelationIdLogRecordProcessor>();
                logs.AddProcessor<SessionLogRecordProcessor>();
                Instrumentation.OtlpExporter.Apply(instruments, () =>
                    logging.Endpoint.NotNull(endpoint => logs.AddOtlpExporter(options =>
                    {
                        options.Endpoint = endpoint;
                        logging.Protocol.NotNull(protocol => options.Protocol = protocol);
                    }), () => throw new InvalidOperationException("OpenTelemetry Logging OTLP exporter endpoint is required when OTLP exporter is enabled.")));
            }, options =>
            {
                options.IncludeFormattedMessage = logging.IncludeFormattedMessage.ToOption().IsTrue();
                options.IncludeScopes = logging.IncludeScopes.ToOption().IsTrue();
                options.ParseStateValues = logging.ParseStateValues.ToOption().IsTrue();
            });
        });
    }

    public void Dispose() => _services.Dispose();
}
