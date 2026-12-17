using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public static class CachingSettings
{
    public const string ProviderPath = "Caching:Provider";
    public const string KeyPath = "Caching:Key";

    public static bool IsCachingFile(string file) =>
        string.Equals(file, ConfigurationFileCatalog.CachingFile, StringComparison.OrdinalIgnoreCase);

    public static Option<IReadOnlyList<SettingsOption>> OptionsFor(string file, string path) =>
        IsCachingFile(file) && string.Equals(path, ProviderPath, StringComparison.OrdinalIgnoreCase)
            ? Some<IReadOnlyList<SettingsOption>>(
                [new(nameof(Memory), nameof(Memory)), new(nameof(RedisCompatible), nameof(RedisCompatible))])
            : None;

    public static bool IsValid(string file, string path, JsonElement value)
    {
        if (!IsCachingFile(file))
        {
            return true;
        }

        if (string.Equals(path, ProviderPath, StringComparison.OrdinalIgnoreCase))
        {
            return value.ValueKind == JsonValueKind.String
                && (string.Equals(value.GetString(), nameof(Memory), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(value.GetString(), nameof(RedisCompatible), StringComparison.OrdinalIgnoreCase));
        }

        if (string.Equals(path, KeyPath, StringComparison.OrdinalIgnoreCase))
        {
            return value.ValueKind == JsonValueKind.String;
        }

        if (string.Equals(path, "ConnectionStrings", StringComparison.OrdinalIgnoreCase))
        {
            return value.ValueKind == JsonValueKind.Object;
        }

        return path.StartsWith("ConnectionStrings:", StringComparison.OrdinalIgnoreCase)
            && value.ValueKind == JsonValueKind.String;
    }

    public static Option<JsonValue> DefaultValue(JsonObject root, string file, string path)
    {
        if (!IsCachingFile(file) || root["Caching"] is not null and not JsonObject)
        {
            return None;
        }

        return path switch
        {
            ProviderPath => Some<JsonValue>(JsonValue.Create(nameof(Memory))!),
            KeyPath => Some<JsonValue>(JsonValue.Create(string.Empty)!),
            _ => None
        };
    }

    public static IEnumerable<SettingsFieldResponse> Missing(JsonObject root, string file)
    {
        var fields = new List<SettingsFieldResponse>();
        foreach (var path in new[] { ProviderPath, KeyPath })
        {
            if (root.Fields().Any(field => string.Equals(field.Path, path, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            DefaultValue(root, file, path).Match(
                () => { },
                value => fields.Add(new SettingsFieldResponse(
                    path, "string", value.GetValue<string>(), false, true, null,
                    OptionsFor(file, path).Match<IReadOnlyList<SettingsOption>?>(
                        () => null, options => options))));
        }
        return fields;
    }
}
