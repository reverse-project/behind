using System.Reflection;
using System.Text.Json.Nodes;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Settings;
using Behind.Common.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.Settings;

public sealed class OpenTelemetrySettingsExtensionsTests : IDisposable
{
    private const string AppSettings = """
        { "AllowedHosts": "*", "OpenTelemetry": { "ServiceName": "test-service", "IsEnabled": true, "Traces": { "IsEnabled": true, "Endpoint": "https://otel.example/traces", "Protocol": "HttpProtobuf", "Instruments": ["AspNetCoreInstrumentation", "OtlpExporter"] }, "Metrics": { "IsEnabled": false, "Endpoint": null, "Protocol": null, "Instruments": ["RuntimeInstrumentation"] }, "Logging": { "IsEnabled": true, "Endpoint": "https://otel.example/logs", "Protocol": "Grpc", "Instruments": ["OtlpExporter"], "IncludeFormattedMessage": true, "IncludeScopes": false, "ParseStateValues": true } } }
        """;

    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;
    private readonly ILogger<SettingsEndpoints> _logger = NullLogger<SettingsEndpoints>.Instance;

    public OpenTelemetrySettingsExtensionsTests()
    {
        File.WriteAllText(PathOf("appsettings.json"), AppSettings);
        File.WriteAllText(PathOf("backend.json"), "{}");
    }

    public void Dispose() => Directory.Delete(_directory, true);

    private string PathOf(string name) => Path.Combine(_directory, name);

    private ConfigurationFileCatalog Catalog => ConfigurationFileCatalog.For(_directory);

    private static IOptions<SecurityConfiguration> Security(bool readOnly = false) =>
        Options.Create(new SecurityConfiguration(readOnly, None, None, None));

    private Task<IResult> Update(OpenTelemetrySettingsRequest request, bool readOnly = false) =>
        SettingsEndpoints.Update(
            "appsettings.json",
            new SettingsUpdateRequest(
                new Dictionary<string, System.Text.Json.JsonElement>(),
                new LoggingSettingsRequest(null, []),
                request),
            Catalog,
            TestLocales.Embedded,
            Security(readOnly),
            _logger,
            CancellationToken.None);

    private static OpenTelemetrySettingsRequest Request(
        string? endpoint = "https://otel.example/trace",
        string? protocol = "HttpProtobuf",
        IReadOnlyList<string>? instruments = null) =>
        new(
            "updated-service",
            true,
            new OpenTelemetryExporterSettingsRequest(true, endpoint, protocol, instruments ?? ["OtlpExporter"]),
            new OpenTelemetryExporterSettingsRequest(false, null, null, []),
            new OpenTelemetryLoggingSettingsRequest(
                true,
                "https://otel.example/logs",
                "Grpc",
                ["OtlpExporter"],
                true,
                true,
                false));

    [Fact]
    public async Task ReadOpenTelemetrySettingsAsync_ReadsAllExporterOptions()
    {
        var file = new FileInfo(PathOf("appsettings.json"));

        var settings = await file.ReadOpenTelemetrySettingsAsync();

        Assert.Equal("test-service", settings.ServiceName);
        Assert.True(settings.IsEnabled);
        Assert.Equal("https://otel.example/traces", settings.Traces.Endpoint);
        Assert.Equal("HttpProtobuf", settings.Traces.Protocol);
        Assert.Equal(["AspNetCoreInstrumentation", "OtlpExporter"], settings.Traces.Instruments);
        Assert.False(settings.Metrics.IsEnabled);
        Assert.Equal("Grpc", settings.Logging.Protocol);
        Assert.True(settings.Logging.IncludeFormattedMessage);
        Assert.False(settings.Logging.IncludeScopes);
        Assert.True(settings.Logging.ParseStateValues);
        Assert.Contains("HttpProtobuf", settings.Protocols);
    }

    [Fact]
    public async Task ReadOpenTelemetrySettingsAsync_MissingSectionReturnsDisabledDefaults()
    {
        File.WriteAllText(PathOf("appsettings.json"), """{ "AllowedHosts": "*" }""");

        var settings = await new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync();

        Assert.False(settings.IsEnabled);
        Assert.Empty(settings.ServiceName);
        Assert.False(settings.Traces.IsEnabled);
        Assert.Empty(settings.Traces.Instruments);
        Assert.Null(settings.Logging.IncludeScopes);
    }

    [Fact]
    public async Task WriteOpenTelemetrySettingsAsync_ReplacesOnlyTheSectionAndKeepsStringNames()
    {
        var file = new FileInfo(PathOf("appsettings.json"));
        var request = Request(instruments: ["AspNetCoreInstrumentation", "OtlpExporter"]);
        var normalized = request.ToNormalizedRequest().Match(
            () => throw new InvalidOperationException("The request was refused."),
            configuration => configuration);

        await file.WriteOpenTelemetrySettingsAsync(normalized);

        var root = JsonNode.Parse(File.ReadAllText(file.FullName))!;
        Assert.Equal("*", (string)root["AllowedHosts"]!);
        Assert.Equal("updated-service", (string)root["OpenTelemetry"]!["ServiceName"]!);
        Assert.Equal("HttpProtobuf", (string)root["OpenTelemetry"]!["Traces"]!["Protocol"]!);
        Assert.Equal("OtlpExporter", (string)root["OpenTelemetry"]!["Traces"]!["Instruments"]![1]!);
    }

    [Fact]
    public void ToNormalizedRequest_TrimsTextAndAcceptsDisabledExporters()
    {
        var request = new OpenTelemetrySettingsRequest(
            "  ",
            false,
            new OpenTelemetryExporterSettingsRequest(false, "  ", " HttpProtobuf ", ["RuntimeInstrumentation"]),
            new OpenTelemetryExporterSettingsRequest(false, null, null, []),
            new OpenTelemetryLoggingSettingsRequest(false, null, null, [], null, null, null));

        var normalized = request.ToNormalizedRequest().Match(
            () => throw new InvalidOperationException("The request was refused."),
            value => value);
        Assert.Equal(string.Empty, normalized.ServiceName);
        Assert.Null(normalized.Traces!.Endpoint);
        Assert.Equal("HttpProtobuf", normalized.Traces.Protocol);
    }

    [Fact]
    public void ToNormalizedRequest_NullInstrumentListsNormalizeToEmptyWhenExportersAreDisabled()
    {
        var request = new OpenTelemetrySettingsRequest(
            null,
            false,
            new OpenTelemetryExporterSettingsRequest(false, null, null, null),
            new OpenTelemetryExporterSettingsRequest(false, null, null, null),
            new OpenTelemetryLoggingSettingsRequest(false, null, null, null, null, null, null));

        var normalized = request.ToNormalizedRequest().Match(
            () => throw new InvalidOperationException("The request was refused."),
            value => value);

        Assert.Empty(normalized.Traces!.Instruments!);
        Assert.Empty(normalized.Metrics!.Instruments!);
        Assert.Empty(normalized.Logging!.Instruments!);
        Assert.Null(normalized.ServiceName);
    }

    [Fact]
    public void ToNormalizedRequest_RejectsMissingSectionsAndNonHttpEndpoints()
    {
        var valid = Request();
        Assert.Equal(None, (valid with { Traces = null }).ToNormalizedRequest());
        Assert.Equal(None, (valid with { Logging = null }).ToNormalizedRequest());
        Assert.Equal(None, Request(endpoint: "ftp://otel.example/traces").ToNormalizedRequest());

        var invalidLoggingEndpoint = valid with
        {
            Logging = valid.Logging! with { Endpoint = "file:///logs" }
        };
        Assert.Equal(None, invalidLoggingEndpoint.ToNormalizedRequest());
    }

    [Fact]
    public async Task LoggingFilter_IsNormalizedValidatedAndRoundTrips()
    {
        var request = Request();
        request = request with
        {
            Logging = request.Logging! with
            {
                Filter = new OpenTelemetryConfiguration.LoggingFilterConfiguration(" Warning ",
                    [new(" Example.Component ", " Error ")])
            }
        };
        var normalized = request.ToNormalizedRequest().Match(
            () => throw new InvalidOperationException("The request was refused."),
            value => value);
        var update = new SettingsUpdateRequest(
            new Dictionary<string, System.Text.Json.JsonElement>(),
            new LoggingSettingsRequest(null, []),
            normalized);
        Assert.True(JsonSchemas.IsValid("settings-update-1.1.0",
            System.Text.Json.JsonSerializer.SerializeToNode(update,
                new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))));
        Assert.IsType<NoContent>(await Update(request));
        var result = await new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync();
        Assert.Equal("Warning", result.Logging.Filter!.Default);
        Assert.Equal("Example.Component", Assert.Single(result.Logging.Filter.Overrides!).Source);
        Assert.Equal("Error", result.Logging.Filter.Overrides![0].Level);

        var invalid = normalized.Logging!.Filter! with
        {
            Overrides = [new("Example", "Error"), new("example", "Warning")]
        };
        Assert.Equal(None, (normalized with { Logging = normalized.Logging with { Filter = invalid } }).ToNormalizedRequest());
        invalid = invalid with { Overrides = [new("Example", "invalid")] };
        Assert.Equal(None, (normalized with { Logging = normalized.Logging with { Filter = invalid } }).ToNormalizedRequest());
    }

    [Fact]
    public void NullExporterSectionsAreInvalidIndividually()
    {
        var validations = typeof(OpenTelemetrySettingsExtensions)
            .GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
            .Where(method => method.Name == "get_IsValid")
            .ToArray();
        var exporterValidation = validations.Single(method =>
            method.GetParameters()[0].ParameterType == typeof(OpenTelemetryExporterSettingsRequest));
        var loggingValidation = validations.Single(method =>
            method.GetParameters()[0].ParameterType == typeof(OpenTelemetryLoggingSettingsRequest));

        Assert.False((bool)exporterValidation.Invoke(null, [null])!);
        Assert.False((bool)loggingValidation.Invoke(null, [null])!);
    }

    [Fact]
    public void ToNormalizedRequest_RequiresServiceNameAndEndpointForEnabledOtlpExporters()
    {
        var request = Request(endpoint: null);
        Assert.Equal(None, (request with { ServiceName = "  " }).ToNormalizedRequest());

        var optionalEndpoint = request with
        {
            Traces = request.Traces! with { IsEnabled = false, Instruments = ["RuntimeInstrumentation"] }
        };
        Assert.NotEqual(None, optionalEndpoint.ToNormalizedRequest());
    }

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public void ToNormalizedRequest_InvalidConfigurationIsRejected(OpenTelemetrySettingsRequest request)
    {
        Assert.Equal(None, request.ToNormalizedRequest());
    }

    public static TheoryData<OpenTelemetrySettingsRequest> InvalidRequests =>
        new()
        {
            Request(endpoint: "not-an-absolute-uri"),
            Request(protocol: "UnknownProtocol"),
            Request(instruments: ["UnknownInstrumentation"]),
            Request(instruments: ["OtlpExporter", "OtlpExporter"]),
            Request(endpoint: null)
        };

    [Fact]
    public async Task ReadOpenTelemetrySettingsAsync_PartialSectionSuppliesEmptyExporterValues()
    {
        File.WriteAllText(PathOf("appsettings.json"), """{"OpenTelemetry":{"IsEnabled":true}}""");

        var result = await new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync();

        Assert.Equal("", result.ServiceName);
        Assert.True(result.IsEnabled);
        Assert.False(result.Traces.IsEnabled);
        Assert.Null(result.Traces.Endpoint);
        Assert.Empty(result.Metrics.Instruments);
        Assert.Empty(result.Logging.Instruments);
        Assert.Contains("OtlpExporter", result.Instruments);
    }

    [Theory]
    [InlineData("""{"OpenTelemetry":null}""")]
    [InlineData("""{"OpenTelemetry":{"Traces":null,"Metrics":null,"Logging":null}}""")]
    [InlineData("""{"OpenTelemetry":{"Traces":{"Instruments":null},"Metrics":{"Instruments":null},"Logging":{"Instruments":null}}}""")]
    public async Task ReadOpenTelemetrySettingsAsync_NullSectionsAndListsReturnEmptyDefaults(string json)
    {
        File.WriteAllText(PathOf("appsettings.json"), json);

        var result = await new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync();

        Assert.False(result.IsEnabled);
        Assert.Empty(result.ServiceName);
        Assert.Empty(result.Traces.Instruments);
        Assert.Empty(result.Metrics.Instruments);
        Assert.Empty(result.Logging.Instruments);
        Assert.Null(result.Logging.IncludeFormattedMessage);
        Assert.Null(result.Logging.IncludeScopes);
        Assert.Null(result.Logging.ParseStateValues);
    }

    [Fact]
    public async Task ReadOpenTelemetrySettingsAsync_MalformedSectionThrows()
    {
        File.WriteAllText(PathOf("appsettings.json"), """{"OpenTelemetry":{"IsEnabled":"wrong"}}""");
        await Assert.ThrowsAsync<System.Text.Json.JsonException>(
            () => new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync());
    }

    [Theory]
    [InlineData("""{"OpenTelemetry":{"Traces":"invalid"}}""")]
    [InlineData("""{"OpenTelemetry":{"Metrics":{"IsEnabled":"wrong"}}}""")]
    [InlineData("""{"OpenTelemetry":{"Logging":{"IncludeScopes":"wrong"}}}""")]
    public async Task ReadOpenTelemetrySettingsAsync_MalformedExporterSectionsThrow(string json)
    {
        File.WriteAllText(PathOf("appsettings.json"), json);

        await Assert.ThrowsAsync<System.Text.Json.JsonException>(
            () => new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync());
    }

    [Fact]
    public void ToNormalizedRequest_NormalizesAllExportersAndValidatesEachSection()
    {
        var valid = Request() with
        {
            ServiceName = " service ",
            Traces = Request().Traces! with { Endpoint = " https://example.test ", Instruments = [" OtlpExporter "] },
            Metrics = new(true, " http://example.test ", " Grpc ", [" RuntimeInstrumentation "]),
            Logging = Request().Logging! with { Endpoint = " https://example.test/log ", Protocol = " HttpProtobuf " }
        };
        var normalized = valid.ToNormalizedRequest().Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("service", normalized.ServiceName);
        Assert.Equal("https://example.test", normalized.Traces!.Endpoint);
        Assert.Equal(["OtlpExporter"], normalized.Traces.Instruments);
        Assert.Equal("Grpc", normalized.Metrics!.Protocol);
        Assert.Equal("HttpProtobuf", normalized.Logging!.Protocol);

        Assert.Equal(None, (valid with { Metrics = null }).ToNormalizedRequest());
        Assert.Equal(None, (valid with { Metrics = valid.Metrics! with { Protocol = "grpc" } }).ToNormalizedRequest());
        Assert.Equal(None, (valid with { Metrics = valid.Metrics! with { Endpoint = "/relative" } }).ToNormalizedRequest());
        Assert.Equal(None, (valid with { Logging = valid.Logging! with { Instruments = ["bad"] } }).ToNormalizedRequest());
        Assert.Equal(None, (valid with { Logging = valid.Logging! with { Instruments = ["OtlpExporter", " OtlpExporter "] } }).ToNormalizedRequest());
        Assert.Equal(None, (valid with { Logging = valid.Logging! with { Endpoint = " " } }).ToNormalizedRequest());
        Assert.NotEqual(None, (valid with { Traces = valid.Traces! with { Endpoint = null, Instruments = [] } }).ToNormalizedRequest());
    }

    [Fact]
    public void ToNormalizedRequest_EnforcesEndpointPerExporterRegardlessOfGlobalSwitch()
    {
        var request = Request() with { IsEnabled = false };
        var noMetricsEndpoint = request with
        {
            Metrics = new(true, "  ", "  ", [" OtlpExporter "])
        };
        var noLoggingEndpoint = request with
        {
            Logging = request.Logging! with { Endpoint = null, Instruments = [" OtlpExporter "] }
        };

        Assert.Equal(None, noMetricsEndpoint.ToNormalizedRequest());
        Assert.Equal(None, noLoggingEndpoint.ToNormalizedRequest());
        var disabled = noMetricsEndpoint with { Metrics = noMetricsEndpoint.Metrics! with { IsEnabled = false } };
        var normalized = disabled.ToNormalizedRequest().Match(() => throw new InvalidOperationException(), value => value);
        Assert.Null(normalized.Metrics!.Endpoint);
        Assert.Null(normalized.Metrics.Protocol);
        Assert.Equal(["OtlpExporter"], normalized.Metrics.Instruments);
    }

    [Fact]
    public async Task GetOpenTelemetry_ReadsOnlyTheAppSettingsEditor()
    {
        var result = await SettingsEndpoints.GetOpenTelemetry("appsettings.json", Catalog, CancellationToken.None);

        var settings = Assert.IsType<JsonHttpResult<OpenTelemetrySettingsResponse>>(result).Value!;
        Assert.Equal("test-service", settings.ServiceName);
    }

    [Fact]
    public async Task GetOpenTelemetry_OtherFilesAreNotFound()
    {
        Assert.IsType<NotFound>(
            await SettingsEndpoints.GetOpenTelemetry("backend.json", Catalog, CancellationToken.None));
    }

    [Fact]
    public async Task UpdateAppSettings_WritesNormalizedOpenTelemetryValues()
    {
        var result = await Update(Request(instruments: ["OtlpExporter"]));

        Assert.IsType<NoContent>(result);
        var settings = await new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync();
        Assert.Equal("updated-service", settings.ServiceName);
        Assert.Equal(["OtlpExporter"], settings.Traces.Instruments);
    }

    [Fact]
    public async Task UpdateAppSettings_InvalidOpenTelemetryConfigurationIsRejectedWithoutWriting()
    {
        var before = File.ReadAllText(PathOf("appsettings.json"));

        var result = await Update(Request(endpoint: null));

        Assert.IsType<BadRequest>(result);
        Assert.Equal(before, File.ReadAllText(PathOf("appsettings.json")));
    }

    [Fact]
    public async Task UpdateAppSettings_ReadOnlyConfigurationIsForbidden()
    {
        var before = File.ReadAllText(PathOf("appsettings.json"));

        var result = await Update(Request(), readOnly: true);

        Assert.Equal(
            StatusCodes.Status403Forbidden,
            Assert.IsType<JsonHttpResult<ConfigurationForbiddenResponse>>(result).StatusCode);
        Assert.Equal(before, File.ReadAllText(PathOf("appsettings.json")));
    }

    [Theory]
    [InlineData("traces")]
    [InlineData("metrics")]
    [InlineData("logging")]
    public void ToNormalizedRequest_ValidatesEachExporterEvenWhenGloballyDisabled(string section)
    {
        var valid = Request() with { IsEnabled = false };
        OpenTelemetrySettingsRequest Change(string? endpoint, string? protocol, IReadOnlyList<string> instruments) =>
            section switch
            {
                "traces" => valid with { Traces = new(true, endpoint, protocol, instruments) },
                "metrics" => valid with { Metrics = new(true, endpoint, protocol, instruments) },
                _ => valid with { Logging = new(true, endpoint, protocol, instruments, null, null, null) }
            };

        Assert.NotEqual(None, Change(" HTTP://example.test:4318 ", " Grpc ", [" OtlpExporter "]).ToNormalizedRequest());
        Assert.Equal(None, Change(null, "Grpc", ["OtlpExporter"]).ToNormalizedRequest());
        Assert.Equal(None, Change("https://example.test", "grpc", []).ToNormalizedRequest());
        Assert.Equal(None, Change("ftp://example.test", null, []).ToNormalizedRequest());
        Assert.Equal(None, Change(null, null, ["RuntimeInstrumentation", " RuntimeInstrumentation "]).ToNormalizedRequest());
        Assert.Equal(None, Change(null, null, ["otlpExporter"]).ToNormalizedRequest());
        Assert.NotEqual(None, Change(null, " ", ["RuntimeInstrumentation"]).ToNormalizedRequest());
    }

    [Theory]
    [InlineData("""{"OpenTelemetry":[]}""")]
    [InlineData("""{"OpenTelemetry":{"Traces":{"Instruments":[true]}}}""")]
    [InlineData("""{"OpenTelemetry":{"Traces":{"Instruments":"OtlpExporter"}}}""")]
    [InlineData("""{"OpenTelemetry":{"Logging":{"ParseStateValues":1}}}""")]
    [InlineData("""{"OpenTelemetry":"invalid"}""")]
    [InlineData("""{"OpenTelemetry":{"ServiceName":42}}""")]
    [InlineData("""{"OpenTelemetry":{"Metrics":[]}}""")]
    [InlineData("""{"OpenTelemetry":{"Metrics":{"Endpoint":false}}}""")]
    [InlineData("""{"OpenTelemetry":{"Logging":{"Instruments":[{}]}}}""")]
    [InlineData("""{"OpenTelemetry":{"Traces":{"Protocol":{}}}}""")]
    public async Task ReadOpenTelemetrySettingsAsync_RejectsMalformedConfigurationShapes(string json)
    {
        File.WriteAllText(PathOf("appsettings.json"), json);

        await Assert.ThrowsAsync<System.Text.Json.JsonException>(
            () => new FileInfo(PathOf("appsettings.json")).ReadOpenTelemetrySettingsAsync());
    }

    [Theory]
    [InlineData("traces")]
    [InlineData("metrics")]
    [InlineData("logging")]
    public void ToNormalizedRequest_HandlesProtocolsEndpointsAndInstrumentListsPerExporter(string section)
    {
        var request = Request();
        OpenTelemetrySettingsRequest With(string? endpoint, string? protocol, IReadOnlyList<string>? instruments, bool enabled = true) =>
            section switch
            {
                "traces" => request with { Traces = new(enabled, endpoint, protocol, instruments) },
                "metrics" => request with { Metrics = new(enabled, endpoint, protocol, instruments) },
                _ => request with { Logging = new(enabled, endpoint, protocol, instruments, null, null, null) }
            };

        Assert.NotEqual(None, With(null, null, null).ToNormalizedRequest());
        Assert.NotEqual(None, With(" https://localhost:4318/path ", " HttpProtobuf ",
            [" AspNetCoreInstrumentation ", " HttpClientInstrumentation ", " RuntimeInstrumentation ", " OtlpExporter "]).ToNormalizedRequest());
        Assert.NotEqual(None, With(null, " Grpc ", ["OtlpExporter"], false).ToNormalizedRequest());
        Assert.Equal(None, With("https://localhost", "HTTPProtobuf", []).ToNormalizedRequest());
        Assert.Equal(None, With("https://localhost", null, [" "]).ToNormalizedRequest());
        Assert.Equal(None, With("https://localhost", null, ["HttpClientInstrumentation", " HttpClientInstrumentation "]).ToNormalizedRequest());
        Assert.Equal(None, With("mailto:collector@example.com", null, []).ToNormalizedRequest());
    }

    [Fact]
    public async Task WriteAndReadOpenTelemetry_PreservesDisabledExporterAndNullableLoggingOptions()
    {
        var request = new OpenTelemetrySettingsRequest(
            "service", false,
            new(false, null, null, ["HttpClientInstrumentation"]),
            new(false, "http://localhost:4318", "Grpc", []),
            new(false, null, null, [], null, false, true));
        var file = new FileInfo(PathOf("appsettings.json"));

        await file.WriteOpenTelemetrySettingsAsync(request);
        var settings = await file.ReadOpenTelemetrySettingsAsync();

        Assert.False(settings.IsEnabled);
        Assert.Equal(["HttpClientInstrumentation"], settings.Traces.Instruments);
        Assert.Equal("http://localhost:4318", settings.Metrics.Endpoint);
        Assert.Equal("Grpc", settings.Metrics.Protocol);
        Assert.Null(settings.Logging.IncludeFormattedMessage);
        Assert.False(settings.Logging.IncludeScopes);
        Assert.True(settings.Logging.ParseStateValues);
        Assert.Equal("*", (string)JsonNode.Parse(File.ReadAllText(file.FullName))!["AllowedHosts"]!);
    }
}
