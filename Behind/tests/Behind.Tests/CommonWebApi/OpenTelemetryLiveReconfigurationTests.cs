using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Net;
using System.Text;
using System.Text.Json;
using Behind.Common.WebApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Exporter;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Behind.Tests.CommonWebApi;

public sealed class OpenTelemetryLiveReconfigurationTests : IDisposable
{
    private const string SourceName = "Behind.Tests.LiveOpenTelemetry";
    private readonly List<string> _directories = [];

    public void Dispose()
    {
        foreach (var directory in _directories)
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Reload_EnablesChangesAndDisablesSignals()
    {
        var file = CreateConfigurationFile(Configuration("disabled", enabled: false));
        var requests = new ConcurrentQueue<CapturedRequest>();
        var builder = CreateBuilder(file, requests);
        await using var app = builder.Build();
        await app.StartAsync();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("LiveReload");
        using var source = new ActivitySource(SourceName);
        using var meter = new Meter(SourceName);
        var counter = meter.CreateCounter<long>("reload.count");

        Emit(source, counter, logger, "initially-disabled");
        Flush(app.Services);
        Assert.DoesNotContain(requests, request => request.Text.Contains("initially-disabled", StringComparison.Ordinal));

        await ReloadAsync(builder.Configuration, file, Configuration("service-one", enabled: true));
        await WaitForLogAsync(requests, app.Services, logger, "/one/logs", "service-one", "ready-one");
        Emit(source, counter, logger, "active-one");
        Flush(app.Services);
        await WaitForPayloadAsync(requests, "/one/traces", "active-one");
        await WaitForPayloadAsync(requests, "/one/metrics", "active-one");
        var firstLog = await WaitForPayloadAsync(requests, "/one/logs", "active-one");
        Assert.Contains("service-one", firstLog.Text);
        Assert.Contains("scope-active-one", firstLog.Text);
        Assert.Contains("rendered-active-one-7", firstLog.Text);
        Assert.Contains("state.marker", firstLog.Text);

        await ReloadAsync(builder.Configuration, file, Configuration(
            "service-two", enabled: true, suffix: "two",
            tracesProtocol: "Grpc", tracesEndpoint: "http://otel.test",
            metricsEnabled: false, includeFormattedMessage: false, includeScopes: false, parseStateValues: false));
        await WaitForLogAsync(requests, app.Services, logger, "/two/logs", "service-two", "ready-two");
        Emit(source, counter, logger, "active-two");
        Flush(app.Services);
        var secondLog = await WaitForPayloadAsync(requests, "/two/logs", "active-two");
        Assert.Contains("service-two", secondLog.Text);
        Assert.DoesNotContain("scope-active-two", secondLog.Text);
        Assert.DoesNotContain("rendered-active-two-7", secondLog.Text);
        Assert.Contains("state.marker", secondLog.Text);
        var grpcTrace = await WaitForPayloadAsync(requests,
            "/opentelemetry.proto.collector.trace.v1.TraceService/Export", "active-two");
        Assert.Equal("application/grpc", grpcTrace.ContentType);
        Assert.Contains("service-two", grpcTrace.Text);
        Assert.DoesNotContain(requests, request =>
            request.Uri.AbsolutePath == "/one/traces" && request.Text.Contains("active-two", StringComparison.Ordinal));
        Assert.DoesNotContain(requests, request =>
            request.Uri.AbsolutePath.EndsWith("/metrics", StringComparison.Ordinal)
            && request.Text.Contains("active-two", StringComparison.Ordinal));

        await ReloadAsync(builder.Configuration, file, Configuration(
            "service-three", enabled: true, suffix: "three", loggingEnabled: false));
        await WaitForTraceAsync(requests, app.Services, source, "/three/traces", "ready-three");
        Emit(source, counter, logger, "logging-disabled");
        Flush(app.Services);
        await WaitForPayloadAsync(requests, "/three/traces", "logging-disabled");
        Assert.DoesNotContain(requests, request =>
            request.Uri.AbsolutePath.EndsWith("/logs", StringComparison.Ordinal)
            && request.Text.Contains("logging-disabled", StringComparison.Ordinal));

        await ReloadAsync(builder.Configuration, file, Configuration("disabled-again", enabled: false));
        await WaitUntilAsync(() => !source.HasListeners());
        Emit(source, counter, logger, "globally-disabled");
        Flush(app.Services);
        Assert.DoesNotContain(requests, request => request.Text.Contains("globally-disabled", StringComparison.Ordinal));

        await ReloadAsync(builder.Configuration, file, Configuration("service-four", enabled: true, suffix: "four"));
        await WaitForLogAsync(requests, app.Services, logger, "/four/logs", "service-four", "ready-four");
        Emit(source, counter, logger, "reenabled");
        Flush(app.Services);
        var trace = await WaitForPayloadAsync(requests, "/four/traces", "reenabled");
        var metric = await WaitForPayloadAsync(requests, "/four/metrics", "reenabled");
        var log = await WaitForPayloadAsync(requests, "/four/logs", "reenabled");
        Assert.Contains("service-four", trace.Text);
        Assert.Contains("service-four", metric.Text);
        Assert.Contains("service-four", log.Text);
        Assert.Contains("scope-reenabled", log.Text);
        Assert.Contains("rendered-reenabled-7", log.Text);
        Assert.Contains("state.marker", log.Text);
    }

    [Fact]
    public async Task Reload_EnablesAndDisablesHttpClientInstrumentation()
    {
        var file = CreateConfigurationFile(Configuration("instrumentation-off", true, instruments: ["OtlpExporter"]));
        var requests = new ConcurrentQueue<CapturedRequest>();
        var builder = CreateBuilder(file, requests);
        await using var app = builder.Build();
        await app.StartAsync();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("LiveInstrumentation");

        var serverBuilder = WebApplication.CreateSlimBuilder();
        serverBuilder.Logging.ClearProviders();
        serverBuilder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = serverBuilder.Build();
        server.MapGet("/{marker}", () => "ok");
        await server.StartAsync();
        var address = Assert.Single(server.Services.GetRequiredService<IServer>().Features
            .Get<IServerAddressesFeature>()!.Addresses);
        using var client = new HttpClient { BaseAddress = new Uri(address) };

        await WaitForLogAsync(requests, app.Services, logger, "/one/logs", "instrumentation-off", "ready-off");
        using (var response = await client.GetAsync("/instrumentation-disabled-one"))
        {
            response.EnsureSuccessStatusCode();
        }
        Flush(app.Services);
        Assert.DoesNotContain(requests, request =>
            request.Uri.AbsolutePath.EndsWith("/traces", StringComparison.Ordinal)
            && request.Text.Contains("instrumentation-disabled-one", StringComparison.Ordinal));

        await ReloadAsync(builder.Configuration, file, Configuration(
            "instrumentation-on", true, suffix: "on",
            instruments: ["HttpClientInstrumentation", "OtlpExporter"]));
        await WaitForLogAsync(requests, app.Services, logger, "/on/logs", "instrumentation-on", "ready-on");
        using (var response = await client.GetAsync("/instrumentation-enabled"))
        {
            response.EnsureSuccessStatusCode();
        }
        Flush(app.Services);
        var trace = await WaitForPayloadAsync(requests, "/on/traces", "instrumentation-enabled");
        Assert.Contains("instrumentation-on", trace.Text);

        await ReloadAsync(builder.Configuration, file, Configuration(
            "instrumentation-off-again", true, suffix: "off", instruments: ["OtlpExporter"]));
        await WaitForLogAsync(requests, app.Services, logger, "/off/logs", "instrumentation-off-again", "ready-off-again");
        using (var response = await client.GetAsync("/instrumentation-disabled-two"))
        {
            response.EnsureSuccessStatusCode();
        }
        Flush(app.Services);
        Assert.DoesNotContain(requests, request =>
            request.Uri.AbsolutePath.EndsWith("/traces", StringComparison.Ordinal)
            && request.Text.Contains("instrumentation-disabled-two", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Reload_InvalidConfigurationKeepsLastWorkingPipeline()
    {
        var file = CreateConfigurationFile(Configuration("valid-service", true));
        var requests = new ConcurrentQueue<CapturedRequest>();
        var builder = CreateBuilder(file, requests);
        await using var app = builder.Build();
        await app.StartAsync();
        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("InvalidReload");
        using var source = new ActivitySource(SourceName);
        using var meter = new Meter(SourceName);
        var counter = meter.CreateCounter<long>("reload.count");
        await WaitForLogAsync(requests, app.Services, logger, "/one/logs", "valid-service", "valid-ready");

        await ReloadAsync(builder.Configuration, file, Configuration("invalid-service", true, tracesEndpoint: null));
        await WaitForFailureAsync(requests, app.Services);
        Emit(source, counter, logger, "after-invalid");
        Flush(app.Services);
        var trace = await WaitForPayloadAsync(requests, "/one/traces", "after-invalid");
        var log = await WaitForPayloadAsync(requests, "/one/logs", "after-invalid");
        Assert.Contains("valid-service", trace.Text);
        Assert.Contains("valid-service", log.Text);
        Assert.DoesNotContain("invalid-service", trace.Text);
        Assert.DoesNotContain("invalid-service", log.Text);
    }

    private static WebApplicationBuilder CreateBuilder(string file, ConcurrentQueue<CapturedRequest> requests)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddJsonFile(file, optional: false, reloadOnChange: true);
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddOpenTelemetry();
        builder.Services.Configure<OtlpExporterOptions>(options =>
            options.HttpClientFactory = () => new HttpClient(new CapturingHandler(requests)));
        builder.Services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddSource(SourceName));
        builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddMeter(SourceName));
        return builder;
    }

    private string CreateConfigurationFile(string contents)
    {
        var directory = Path.GetFullPath($"opentelemetry-reload-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        _directories.Add(directory);
        var file = Path.Combine(directory, "appsettings.json");
        File.WriteAllText(file, contents);
        return file;
    }

    private static string Configuration(
        string service,
        bool enabled,
        string suffix = "one",
        bool tracesEnabled = true,
        string? tracesEndpoint = "default",
        string tracesProtocol = "HttpProtobuf",
        string[]? instruments = null,
        bool metricsEnabled = true,
        bool loggingEnabled = true,
        bool includeFormattedMessage = true,
        bool includeScopes = true,
        bool parseStateValues = true) =>
        JsonSerializer.Serialize(new
        {
            OpenTelemetry = new
            {
                ServiceName = service,
                IsEnabled = enabled,
                Traces = new
                {
                    IsEnabled = tracesEnabled,
                    Endpoint = tracesEndpoint == "default" ? $"http://otel.test/{suffix}/traces" : tracesEndpoint,
                    Protocol = tracesProtocol,
                    Instruments = instruments ?? ["OtlpExporter"]
                },
                Metrics = new
                {
                    IsEnabled = metricsEnabled,
                    Endpoint = $"http://otel.test/{suffix}/metrics",
                    Protocol = "HttpProtobuf",
                    Instruments = new[] { "OtlpExporter" }
                },
                Logging = new
                {
                    IsEnabled = loggingEnabled,
                    Endpoint = $"http://otel.test/{suffix}/logs",
                    Protocol = "HttpProtobuf",
                    Instruments = new[] { "OtlpExporter" },
                    IncludeFormattedMessage = includeFormattedMessage,
                    IncludeScopes = includeScopes,
                    ParseStateValues = parseStateValues
                }
            }
        });

    private static async Task ReloadAsync(IConfiguration configuration, string file, string contents)
    {
        var reloaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var registration = configuration.GetReloadToken().RegisterChangeCallback(_ => reloaded.TrySetResult(), null);
        var replacement = Path.Combine(Path.GetDirectoryName(file)!, $"appsettings.{Guid.NewGuid():N}.replacement");
        try
        {
            await File.WriteAllTextAsync(replacement, contents);
            File.Move(replacement, file, overwrite: true);
        }
        finally
        {
            if (File.Exists(replacement))
            {
                File.Delete(replacement);
            }
        }
        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(20));
    }

    private static void Emit(ActivitySource source, Counter<long> counter, ILogger logger, string marker)
    {
        using (var activity = source.StartActivity($"activity-{marker}"))
        {
            activity?.SetTag("event.marker", marker);
        }
        using (logger.BeginScope(new Dictionary<string, object?> { ["scope.marker"] = $"scope-{marker}" }))
        {
            logger.LogInformation("rendered-{Marker}-{Number}", marker, 7);
            logger.LogInformation("state marker {state.marker}", $"state-{marker}");
        }
        counter.Add(1, new KeyValuePair<string, object?>("event.marker", marker));
    }

    private static async Task WaitForLogAsync(
        ConcurrentQueue<CapturedRequest> requests, IServiceProvider services, ILogger logger,
        string path, string service, string marker)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!requests.Any(request => request.Uri.AbsolutePath == path
                   && request.Text.Contains(service, StringComparison.Ordinal)
                   && request.Text.Contains(marker, StringComparison.Ordinal)))
        {
            logger.LogInformation("pipeline marker {Marker}", marker);
            Flush(services);
            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task WaitForTraceAsync(
        ConcurrentQueue<CapturedRequest> requests, IServiceProvider services, ActivitySource source,
        string path, string marker)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!requests.Any(request => request.Uri.AbsolutePath == path
                   && request.Text.Contains(marker, StringComparison.Ordinal)))
        {
            using (source.StartActivity(marker))
            {
            }
            Flush(services);
            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task WaitForFailureAsync(ConcurrentQueue<CapturedRequest> requests, IServiceProvider services)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!requests.Any(request => request.Uri.AbsolutePath == "/one/logs"
                   && request.Text.Contains("previous configuration remains active", StringComparison.Ordinal)))
        {
            Flush(services);
            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task<CapturedRequest> WaitForPayloadAsync(
        ConcurrentQueue<CapturedRequest> requests, string path, string marker)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (true)
        {
            var request = requests.FirstOrDefault(item => item.Uri.AbsolutePath == path
                && item.Text.Contains(marker, StringComparison.Ordinal));
            if (request is not null)
            {
                return request;
            }
            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!predicate())
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    private static void Flush(IServiceProvider services) =>
        Assert.True(services.GetRequiredService<IOpenTelemetryFlush>().ForceFlush(5000));

    private sealed record CapturedRequest(Uri Uri, byte[] Payload, string? ContentType)
    {
        public string Text => Encoding.UTF8.GetString(Payload);
    }

    private sealed class CapturingHandler(ConcurrentQueue<CapturedRequest> requests) : HttpMessageHandler
    {
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Enqueue(new CapturedRequest(
                request.RequestUri!, request.Content!.ReadAsByteArrayAsync(cancellationToken).GetAwaiter().GetResult(),
                request.Content.Headers.ContentType?.MediaType));
            return Response();
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            requests.Enqueue(new CapturedRequest(
                request.RequestUri!, await request.Content!.ReadAsByteArrayAsync(cancellationToken),
                request.Content.Headers.ContentType?.MediaType));
            return Response();
        }

        private static HttpResponseMessage Response()
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
            response.TrailingHeaders.Add("grpc-status", "0");
            return response;
        }
    }
}
