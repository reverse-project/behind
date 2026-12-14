using Behind.Common.Configuration;
using Behind.Common.Logging;
using Behind.Common.WebApi.OpenApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Instrumentation = Behind.Common.Configuration.OpenTelemetryConfiguration.Instrumentation;

namespace Behind.Common.WebApi;

public static class WebApplicationBuilderExtensions
{
    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddOpenApi()
        {
            builder.Services.AddOpenApi(options =>
            {
                options.AddDocumentTransformer<BearerSecuritySchemeTransformer>();
            });
            return builder;
        }
        
        public WebApplicationBuilder AddOpenTelemetry()
        {
            var openTelemetryBuilder = builder.Services.AddOpenTelemetry();
            builder.Configuration.GetSection(OpenTelemetryConfiguration.SectionName)
                .Get<OpenTelemetryConfiguration>(options => options.ErrorOnUnknownConfiguration = true)
                .ToOption()
                .ApplyIfEnabled((configuration, openTelemetry) =>
                {
                    openTelemetry.ConfigureResource(resource => resource.AddService(configuration.ServiceName));
                    configuration.ToOption().ApplyTraces((exporter, instrumentation) =>
                                exporter.Apply(_ => openTelemetry.WithTracing(tracing =>
                                {
                                    tracing.AddProcessor<CorrelationIdActivityProcessor>();
                                    Instrumentation.AspNetCoreInstrumentation.Apply(
                                        instrumentation,
                                        () => tracing.AddAspNetCoreInstrumentation()
                                    );
                                    Instrumentation.HttpClientInstrumentation.Apply(
                                        instrumentation,
                                        () => tracing.AddHttpClientInstrumentation()
                                    );
                                    Instrumentation.OtlpExporter.Apply(
                                        instrumentation,
                                        () => exporter.Endpoint.NotNull(e => tracing.AddOtlpExporter(options =>
                                            {
                                                options.Endpoint = e;
                                                exporter.Protocol.NotNull(p => options.Protocol = p);
                                            }),
                                            () => throw new InvalidOperationException(
                                                "OpenTelemetry Tracing OTLP exporter endpoint is required when OTLP exporter is enabled."
                                            ))
                                    );
                                })))
                            .ApplyMetrics((exporter, instrumentation) =>
                                exporter.Apply(_ =>
                                    openTelemetry.WithMetrics(metrics =>
                                        Instrumentation.AspNetCoreInstrumentation
                                            .ToOption()
                                            .ApplyChain(
                                                instrumentation,
                                                () => metrics.AddAspNetCoreInstrumentation(),
                                                Instrumentation.HttpClientInstrumentation.ToOption()
                                            )
                                            .ApplyChain(
                                                instrumentation,
                                                () => metrics.AddHttpClientInstrumentation(),
                                                Instrumentation.RuntimeInstrumentation.ToOption()
                                            )
                                            .ApplyChain(
                                                instrumentation,
                                                () => metrics.AddRuntimeInstrumentation(),
                                                Instrumentation.OtlpExporter.ToOption()
                                            ).Apply(
                                                instrumentation,
                                                () => exporter.Endpoint.NotNull(e => metrics.AddOtlpExporter(options =>
                                                    {
                                                        options.Endpoint = e;
                                                        exporter.Protocol.NotNull(p => options.Protocol = p);
                                                    }),
                                                    () => throw new InvalidOperationException(
                                                        "OpenTelemetry Metrics OTLP exporter endpoint is required when OTLP exporter is enabled."
                                                    ))))))
                            .ApplyLogging((loggingConfiguration, instrumentation) =>
                                loggingConfiguration.Apply(_ => openTelemetry.WithLogging(loggingBuilder =>
                                    {
                                        loggingBuilder.AddProcessor<CorrelationIdLogRecordProcessor>();
                                        loggingBuilder.AddProcessor<SessionLogRecordProcessor>();
                                        Instrumentation.OtlpExporter.Apply(
                                            instrumentation,
                                            () => loggingConfiguration.Endpoint.NotNull(e =>
                                                    loggingBuilder.AddOtlpExporter(options =>
                                                    {
                                                        options.Endpoint = e;
                                                        loggingConfiguration.Protocol.NotNull(p =>
                                                            options.Protocol = p);
                                                    }),
                                                () => throw new InvalidOperationException(
                                                    "OpenTelemetry Logging OTLP exporter endpoint is required when OTLP exporter is enabled."
                                                )));
                                    },
                                    logging => loggingConfiguration
                                        .Apply(
                                            loggingConfiguration.IncludeFormattedMessage,
                                            v => logging.IncludeFormattedMessage = v.ToOption().IsTrue()
                                        )
                                        .Apply(
                                            loggingConfiguration.IncludeScopes,
                                            v => logging.IncludeScopes = v.ToOption().IsTrue()
                                        )
                                        .Apply(
                                            loggingConfiguration.ParseStateValues,
                                            v => logging.ParseStateValues = v.ToOption().IsTrue()
                                        ))));
                },
                openTelemetryBuilder
                );

            return builder;
        }
    }
}