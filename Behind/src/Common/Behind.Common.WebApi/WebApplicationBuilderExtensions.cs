using Behind.Common.Configuration;
using Behind.Common.WebApi.OpenApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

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
            if (builder.Services.Any(service => service.ServiceType == typeof(ReloadableOpenTelemetry)))
            {
                return builder;
            }
            var initial = builder.Configuration.GetSection(OpenTelemetryConfiguration.SectionName)
                .Get<OpenTelemetryConfiguration>(options => options.ErrorOnUnknownConfiguration = true);

            var descriptors = builder.Services;
            builder.Services.AddSingleton(provider =>
                new ReloadableOpenTelemetry(builder.Configuration, provider, descriptors));
            builder.Services.AddHostedService<OpenTelemetryReloadHostedService>();
            builder.Services.AddSingleton<IOpenTelemetryFlush, OpenTelemetryFlush>();
            builder.Services.AddSingleton<ILoggerProvider>(provider =>
            {
                var telemetry = provider.GetRequiredService<ReloadableOpenTelemetry>();
                return new FilteredOpenTelemetryLoggerProvider(
                    new ReloadableOpenTelemetryLoggerProvider(telemetry),
                    () => telemetry.Filter);
            });
            if (initial?.IsEnabled == true && initial.Traces?.IsEnabled == true)
            {
                builder.Services.AddSingleton(provider => provider.GetRequiredService<ReloadableOpenTelemetry>()
                    .Use(pipeline => pipeline.Traces ?? throw new InvalidOperationException("OpenTelemetry tracing is disabled.")));
            }
            if (initial?.IsEnabled == true && initial.Metrics?.IsEnabled == true)
            {
                builder.Services.AddSingleton(provider => provider.GetRequiredService<ReloadableOpenTelemetry>()
                    .Use(pipeline => pipeline.Metrics ?? throw new InvalidOperationException("OpenTelemetry metrics are disabled.")));
            }
            if (initial?.IsEnabled == true && initial.Logging?.IsEnabled == true)
            {
                builder.Services.AddSingleton(provider => provider.GetRequiredService<ReloadableOpenTelemetry>()
                    .Use(pipeline => pipeline.Logs ?? throw new InvalidOperationException("OpenTelemetry logging is disabled.")));
            }
            builder.Services.PostConfigure<LoggerFilterOptions>(options =>
            {
                for (var i = 0; i < options.Rules.Count; i++)
                {
                    var rule = options.Rules[i];
                    if (rule.ProviderName == typeof(OpenTelemetryLoggerProvider).FullName)
                    {
                        options.Rules.Insert(++i, new LoggerFilterRule(
                            typeof(FilteredOpenTelemetryLoggerProvider).FullName,
                            rule.CategoryName,
                            rule.LogLevel,
                            rule.Filter));
                    }
                }
            });
            return builder;
        }
    }
}

internal sealed class OpenTelemetryReloadHostedService(ReloadableOpenTelemetry telemetry) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) => telemetry.StartAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => telemetry.StopAsync(cancellationToken);
}
