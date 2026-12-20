using System.Text.Json;
using Behind.Common.Configuration;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Modules;

public sealed record ModuleConfigurationField(string File, string Path, JsonElement DefaultValue, Func<JsonElement, bool> IsValid)
{
    public Option<Func<string, JsonElement>> StartupDefault { get; init; } = None;

    public Option<IReadOnlyList<string>> Choices { get; init; } = None;

    public bool ConnectionStringKeys { get; init; }

    public bool Accepts(JsonElement value) =>
        !Path.IsSensitiveConfigurationPath && !ContainsSensitive(value, Path) && IsValid(value);

    private static bool ContainsSensitive(JsonElement value, string path) =>
        value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject().Any(property =>
                $"{path}:{property.Name}".IsSensitiveConfigurationPath
                || ContainsSensitive(property.Value, $"{path}:{property.Name}")),
            JsonValueKind.Array => value.EnumerateArray().Any(item => ContainsSensitive(item, path)),
            _ => false
        };
}
