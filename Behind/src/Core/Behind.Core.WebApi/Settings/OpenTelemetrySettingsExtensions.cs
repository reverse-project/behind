using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using OpenTelemetry.Exporter;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public static class OpenTelemetrySettingsExtensions
{
    private static readonly IReadOnlyList<string> ProtocolNames = Enum.GetNames<OtlpExportProtocol>();

    private static readonly IReadOnlyList<string> InstrumentNames =
    [
        "AspNetCoreInstrumentation",
        "HttpClientInstrumentation",
        "RuntimeInstrumentation",
        "OtlpExporter"
    ];

    private static readonly OpenTelemetrySettingsRequest EmptyConfiguration =
        new(
            string.Empty,
            false,
            new OpenTelemetryExporterSettingsRequest(false, null, null, []),
            new OpenTelemetryExporterSettingsRequest(false, null, null, []),
            new OpenTelemetryLoggingSettingsRequest(false, null, null, [], null, null, null));

    extension(FileInfo file)
    {
        public async Task<OpenTelemetrySettingsResponse> ReadOpenTelemetrySettingsAsync(
            CancellationToken cancellationToken = default)
        {
            var root = await file.ReadJsonAsync(cancellationToken);
            var configuration = root[OpenTelemetryConfiguration.SectionName]?
                                   .Deserialize<OpenTelemetrySettingsRequest>()
                               ?? EmptyConfiguration;

            return configuration.ToSettings();
        }

        public Task WriteOpenTelemetrySettingsAsync(
            OpenTelemetrySettingsRequest request,
            CancellationToken cancellationToken = default) =>
            file.SetJsonNodesAsync(
                new Dictionary<string, JsonNode?>
                {
                    [OpenTelemetryConfiguration.SectionName] =
                        JsonSerializer.SerializeToNode(request)
                },
                cancellationToken);
    }

    extension(OpenTelemetrySettingsRequest request)
    {
        public Option<OpenTelemetrySettingsRequest> ToNormalizedRequest()
        {
            var normalized = request with
            {
                ServiceName = request.ServiceName?.Trim(),
                Traces = request.Traces is { } traces ? traces.Normalize() : null,
                Metrics = request.Metrics is { } metrics ? metrics.Normalize() : null,
                Logging = request.Logging is { } logging ? logging.Normalize() : null
            };

            return normalized.IsValid ? Some(normalized) : None;
        }

        private OpenTelemetrySettingsResponse ToSettings() =>
            new(
                request.ServiceName ?? string.Empty,
                request.IsEnabled,
                request.Traces.ToSettings(),
                request.Metrics.ToSettings(),
                request.Logging.ToSettings(),
                ProtocolNames,
                InstrumentNames);

        private bool IsValid =>
            (!request.IsEnabled || !string.IsNullOrWhiteSpace(request.ServiceName))
            && request.Traces is not null
            && request.Metrics is not null
            && request.Logging is not null
            && request.Traces.IsValid
            && request.Metrics.IsValid
            && request.Logging.IsValid;
    }

    extension(OpenTelemetryExporterSettingsRequest? exporter)
    {
        private OpenTelemetryExporterSettings ToSettings() =>
            new(
                exporter?.IsEnabled ?? false,
                exporter?.Endpoint,
                exporter?.Protocol,
                exporter?.Instruments ?? []);

        private bool IsValid =>
            exporter is not null
            && exporter.Protocol.ToOption().IsValidProtocol
            && exporter.Endpoint.ToOption().IsValidEndpoint(exporter.IsEnabled && exporter.Instruments?.Contains("OtlpExporter") == true)
            && exporter.Instruments.IsValidInstruments;
    }

    extension(OpenTelemetryExporterSettingsRequest exporter)
    {
        private OpenTelemetryExporterSettingsRequest Normalize() =>
            exporter with
            {
                Endpoint = NormalizeEndpoint(exporter.Endpoint.ToOption()).Match<string?>(() => null, value => value),
                Protocol = NormalizeProtocol(exporter.Protocol.ToOption()).Match<string?>(() => null, value => value),
                Instruments = NormalizeInstruments(exporter.Instruments)
            };
    }

    extension(OpenTelemetryLoggingSettingsRequest? logging)
    {
        private OpenTelemetryLoggingSettings ToSettings() =>
            new(
                logging?.IsEnabled ?? false,
                logging?.Endpoint,
                logging?.Protocol,
                logging?.Instruments ?? [],
                logging?.IncludeFormattedMessage,
                logging?.IncludeScopes,
                logging?.ParseStateValues,
                logging?.Filter);

        private bool IsValid =>
            logging is not null
            && logging.Protocol.ToOption().IsValidProtocol
            && logging.Endpoint.ToOption().IsValidEndpoint(logging.IsEnabled && logging.Instruments?.Contains("OtlpExporter") == true)
            && logging.Instruments.IsValidInstruments
            && IsValidFilter(logging.Filter);
    }

    extension(OpenTelemetryLoggingSettingsRequest logging)
    {
        private OpenTelemetryLoggingSettingsRequest Normalize() =>
            logging with
            {
                Endpoint = NormalizeEndpoint(logging.Endpoint.ToOption()).Match<string?>(() => null, value => value),
                Protocol = NormalizeProtocol(logging.Protocol.ToOption()).Match<string?>(() => null, value => value),
                Instruments = NormalizeInstruments(logging.Instruments),
                Filter = logging.Filter is null ? null : logging.Filter with
                {
                    Default = string.IsNullOrWhiteSpace(logging.Filter.Default) ? null : logging.Filter.Default.Trim(),
                    Overrides = logging.Filter.Overrides?.Select(item => item is null ? null! : item with
                    {
                        Source = item.Source?.Trim() ?? string.Empty,
                        Level = item.Level?.Trim() ?? string.Empty
                    }).ToArray()
                }
            };
    }

    private static bool IsValidFilter(OpenTelemetryConfiguration.LoggingFilterConfiguration? filter) =>
        filter is null ||
        (IsValidLogLevel(filter.Default, true)
         && filter.Overrides is not null
         && filter.Overrides.All(item => item is not null
             && !string.IsNullOrWhiteSpace(item.Source)
             && IsValidLogLevel(item.Level, false))
         && filter.Overrides.Select(item => item.Source).Distinct(StringComparer.OrdinalIgnoreCase).Count() == filter.Overrides.Count);

    private static bool IsValidLogLevel(string? value, bool optional) =>
        string.IsNullOrEmpty(value) ? optional : Enum.GetNames<LogLevel>().Contains(value, StringComparer.Ordinal);

    extension(Option<string> protocol)
    {
        private bool IsValidProtocol =>
            protocol.Match(
                () => true,
                value => string.IsNullOrWhiteSpace(value) || ProtocolNames.Contains(value, StringComparer.Ordinal));

        private static Option<string> NormalizeProtocol(Option<string> value) =>
            value.Map(text => text.Trim()).Where(text => !string.IsNullOrWhiteSpace(text));
    }

    extension(Option<string> endpoint)
    {
        private bool IsValidEndpoint(bool required) =>
            endpoint.Match(
                () => !required,
                value => string.IsNullOrWhiteSpace(value)
                    ? !required
                    : Uri.TryCreate(value, UriKind.Absolute, out var uri)
                      && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps));

        private static Option<string> NormalizeEndpoint(Option<string> value) =>
            value.Map(text => text.Trim()).Where(text => !string.IsNullOrWhiteSpace(text));
    }

    extension(IReadOnlyList<string>? instruments)
    {
        private bool IsValidInstruments =>
            instruments is not null
            && instruments.All(InstrumentNames.Contains)
            && instruments.Distinct(StringComparer.Ordinal).Count() == instruments.Count;

        private static IReadOnlyList<string> NormalizeInstruments(IReadOnlyList<string>? values) =>
            values?.Select(value => value.Trim()).ToArray() ?? [];
    }
}
