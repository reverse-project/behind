using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Logging;
using Serilog.Events;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public static class LoggingSettingsExtensions
{
    private static readonly JsonSerializerOptions WriteOptions = new();

    extension(FileInfo file)
    {
        public async Task<MinimumLevelConfiguration> ReadMinimumLevelAsync(CancellationToken cancellationToken = default)
        {
            var root = await file.ReadJsonAsync(cancellationToken);

            return root.FindNode(MinimumLevelConfiguration.SectionPath)
                .Bind(node => node.Deserialize<MinimumLevelConfiguration>().ToOption())
                .GetOrElse(MinimumLevelConfiguration.Empty);
        }

        public Task WriteMinimumLevelAsync(MinimumLevelConfiguration configuration, CancellationToken cancellationToken = default) =>
            file.SetJsonNodesAsync(
                new Dictionary<string, JsonNode?>
                {
                    [MinimumLevelConfiguration.SectionPath] = configuration.IsEmpty
                        ? null
                        : JsonSerializer.SerializeToNode(configuration, WriteOptions)
                },
                cancellationToken);

        public Task WriteAppSettingsAsync(
            MinimumLevelConfiguration logging,
            OpenTelemetrySettingsRequest openTelemetry,
            CancellationToken cancellationToken = default,
            IReadOnlyDictionary<string, JsonNode?>? additional = null)
        {
            var values = new Dictionary<string, JsonNode?>
                {
                    [MinimumLevelConfiguration.SectionPath] = logging.IsEmpty
                        ? null
                        : JsonSerializer.SerializeToNode(logging, WriteOptions),
                    [OpenTelemetryConfiguration.SectionName] = JsonSerializer.SerializeToNode(openTelemetry, WriteOptions)
                };
            foreach (var (path, node) in additional ?? new Dictionary<string, JsonNode?>())
            {
                values[path] = node;
            }
            return file.SetJsonNodesAsync(values, cancellationToken);
        }
    }

    extension(MinimumLevelConfiguration configuration)
    {
        public LoggingSettingsResponse ToSettings() =>
            new(
                configuration.Default.Match<string?>(() => null, level => level.ToString()),
                [..MinimumLevelConfiguration.Levels.Select(level => level.ToString())],
                [
                    ..configuration.Overrides
                        .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(pair => new LoggingOverrideSettings(pair.Key, pair.Value.ToString()))
                ]);
    }

    extension(LoggingSettingsRequest request)
    {
        public Option<MinimumLevelConfiguration> ToConfiguration()
        {
            var overrides = request.Overrides
                .Select(item => (Source: item.Source?.Trim() ?? string.Empty, Level: item.Level.ToOption().ToLevel()))
                .ToList();

            var isValid = IsValidDefault(request.Default.ToOption())
                          && overrides.All(item => item.Source != string.Empty && item.Level != None)
                          && overrides.Select(item => item.Source).Distinct(StringComparer.OrdinalIgnoreCase).Count() == overrides.Count;

            return isValid
                ? Some(new MinimumLevelConfiguration(
                    request.Default.ToOption().ToLevel(),
                    overrides.ToDictionary(
                        item => item.Source,
                        item => item.Level.Match(() => default, level => level))))
                : None;
        }
    }

    extension(JsonObject root)
    {
        private Option<JsonNode> FindNode(string path) =>
            path.Split(':').Aggregate(
                Some<JsonNode>(root),
                (current, segment) => current.Bind(node =>
                    node is JsonObject container ? container[segment].ToOption() : None));
    }

    extension(Option<string> value)
    {
        private Option<LogEventLevel> ToLevel() =>
            MinimumLevelConfiguration.TryParseLevel(value, out var level) ? Some(level) : None;
    }

    private static bool IsValidDefault(Option<string> value) =>
        value.Match(
            () => true,
            text => string.IsNullOrWhiteSpace(text) || MinimumLevelConfiguration.TryParseLevel(text.ToOption(), out _));
}
