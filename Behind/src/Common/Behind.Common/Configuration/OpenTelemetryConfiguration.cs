using System.ComponentModel;
using System.Text.Json.Serialization;
using Behind.Common.Converters;
using OpenTelemetry.Exporter;

namespace Behind.Common.Configuration;

public sealed record OpenTelemetryConfiguration(
    string ServiceName,
    bool IsEnabled,
    OpenTelemetryConfiguration.OtlpExporterConfiguration? Traces,
    OpenTelemetryConfiguration.OtlpExporterConfiguration? Metrics,
    OpenTelemetryConfiguration.LoggingConfiguration? Logging
)
{
    public const string SectionName = "OpenTelemetry";

    public record OtlpExporterConfiguration(
        bool IsEnabled,
        Uri? Endpoint,
        OtlpExportProtocol? Protocol,
        IEnumerable<Instrumentation>? Instruments
    );

    public record LoggingConfiguration(
        bool IsEnabled,
        Uri? Endpoint,
        OtlpExportProtocol? Protocol,
        IEnumerable<Instrumentation>? Instruments,
        bool? IncludeFormattedMessage,
        bool? IncludeScopes,
        bool? ParseStateValues,
        LoggingFilterConfiguration? Filter = null
    );

    public sealed record LoggingFilterConfiguration(
        string? Default = null,
        IReadOnlyList<LoggingFilterOverride>? Overrides = null);

    public sealed record LoggingFilterOverride(string Source, string Level);

    [TypeConverter(typeof(OpenTelemetryInstrumentationTypeConverter))]
    [JsonConverter(typeof(OpenTelemetryInstrumentationJsonConverter))]
    public abstract record Instrumentation
    {
        public static readonly Instrumentation AspNetCoreInstrumentation =
            (NamedInstrumentation)nameof(AspNetCoreInstrumentation);

        public static readonly Instrumentation HttpClientInstrumentation =
            (NamedInstrumentation)nameof(HttpClientInstrumentation);

        public static readonly Instrumentation RuntimeInstrumentation =
            (NamedInstrumentation)nameof(RuntimeInstrumentation);

        public static readonly Instrumentation OtlpExporter =
            (NamedInstrumentation)nameof(OtlpExporter);

        sealed record NamedInstrumentation(string Name) : Instrumentation
        {
            public static implicit operator string(NamedInstrumentation self) => self.Name;
            public static implicit operator NamedInstrumentation(string name) => new(name);
        }
    }
}