using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Settings;

public static class SerilogSettings
{
    private static readonly string[] Paths =
        ["Serilog:Using", "Serilog:Enrich", "Serilog:WriteTo", "Serilog:AuditTo", "Serilog:Filter", "Serilog:Destructure"];
    private static readonly Lazy<JsonObject> Defaults = new(() =>
    {
        using var stream = typeof(SerilogExtensions).Assembly.GetManifestResourceStream(SerilogExtensions.DefaultsResourceName)
            ?? throw new InvalidOperationException("The Serilog defaults resource is missing.");
        return JsonNode.Parse(stream)!.AsObject();
    });

    public static bool IsCollection(string file, string path) =>
        string.Equals(file, ConfigurationFileCatalog.AppSettingsFile, StringComparison.OrdinalIgnoreCase)
        && Paths.Contains(path, StringComparer.OrdinalIgnoreCase);

    public static IEnumerable<KnownSettings.Field> Fields(JsonObject root)
    {
        var serilog = KnownSettings.FindNode(root, "Serilog");
        if (serilog.Match(() => false, value => value is not JsonObject))
        {
            yield break;
        }

        foreach (var name in Paths)
        {
            var path = KnownSettings.ActualPath(root, name);
            var current = KnownSettings.FindNode(root, path);
            if (current.Match(() => true, value => value is JsonArray))
            {
                var value = current
                    .OrElse(() => KnownSettings.FindNode(Defaults.Value, name))
                    .GetOrElse(new JsonArray());
                yield return new KnownSettings.Field(path, value.DeepClone());
            }
        }
    }

    public static JsonNode Mask(JsonNode value) => Transform(value, string.Empty, (path, scalar) =>
        path.IsSensitiveConfigurationPath ? JsonValue.Create(Text(scalar).MaskSensitiveValue())! : scalar.DeepClone());

    public static Option<JsonNode> Merge(JsonNode existing, JsonElement incoming, string path = "Serilog:WriteTo")
    {
        if (incoming.ValueKind != JsonValueKind.Array || !HasUniqueProperties(incoming)
            || !ValidEntries(path, incoming))
        {
            return None;
        }

        var secrets = new Dictionary<string, List<JsonValue>>(StringComparer.OrdinalIgnoreCase);
        CollectSecrets(existing.ToOption(), string.Empty, secrets);
        var ambiguous = false;
        var parsed = JsonNode.Parse(incoming.GetRawText())!;
        var result = Transform(parsed, string.Empty, (path, scalar) =>
        {
            if (!path.IsSensitiveConfigurationPath || !scalar.TryGetValue<string>(out var text)
                || !secrets.TryGetValue(path.Split(':')[^1], out var values))
            {
                return scalar.DeepClone();
            }

            if (string.IsNullOrWhiteSpace(text))
            {
                var previous = SamePositionSecret(existing, parsed, path);
                return previous.Match(
                    () =>
                    {
                        ambiguous = true;
                        return scalar.DeepClone();
                    },
                    value => value.DeepClone());
            }

            var matches = values.Where(value => Text(value).MaskSensitiveValue() == text)
                .DistinctBy(value => value.ToJsonString(), StringComparer.Ordinal).ToArray();
            if (matches.Length > 1)
            {
                ambiguous = true;
            }
            if (matches.Length == 0 && IsSensitiveMask(text))
            {
                ambiguous = true;
            }
            return matches.Length == 1 ? matches[0].DeepClone() : scalar.DeepClone();
        });
        return ambiguous ? None : Some(result);
    }

    private static bool ValidEntries(string path, JsonElement incoming)
    {
        if (string.Equals(path, "Serilog:Using", StringComparison.OrdinalIgnoreCase))
        {
            return incoming.EnumerateArray().All(item =>
                item.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(item.GetString()));
        }

        return incoming.EnumerateArray().All(item =>
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                return !string.IsNullOrWhiteSpace(item.GetString());
            }
            if (item.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            foreach (var property in item.EnumerateObject())
            {
                if (string.Equals(property.Name, "Name", StringComparison.OrdinalIgnoreCase))
                {
                    return property.Value.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(property.Value.GetString());
                }
            }
            return false;
        });
    }

    private static Option<JsonValue> SamePositionSecret(JsonNode existing, JsonNode incoming, string path)
    {
        var before = Some<JsonNode>(existing);
        var after = Some<JsonNode>(incoming);
        foreach (var segment in path.Split(':'))
        {
            var next = before.Bind(beforeNode => after.Bind(afterNode =>
            {
                if (beforeNode is JsonObject beforeObject && afterNode is JsonObject afterObject)
                {
                    return Some((
                        Before: beforeObject.FirstOrDefault(pair =>
                            string.Equals(pair.Key, segment, StringComparison.OrdinalIgnoreCase)).Value.ToOption(),
                        After: afterObject.FirstOrDefault(pair =>
                            string.Equals(pair.Key, segment, StringComparison.OrdinalIgnoreCase)).Value.ToOption()));
                }
                if (beforeNode is JsonArray beforeArray && afterNode is JsonArray afterArray
                    && int.TryParse(segment, out var index) && index >= 0
                    && index < beforeArray.Count && index < afterArray.Count
                    && SameUniqueIdentity(beforeArray, afterArray, index))
                {
                    return Some((
                        Before: beforeArray[index].ToOption(),
                        After: afterArray[index].ToOption()));
                }
                return None;
            }));
            if (!next.Match(
                    () => false,
                    pair =>
                    {
                        before = pair.Before;
                        after = pair.After;
                        return true;
                    }))
            {
                return None;
            }
        }
        return before.Bind(node => node is JsonValue value ? Some(value) : None);
    }

    private static bool SameUniqueIdentity(JsonArray before, JsonArray after, int index)
    {
        var name = EntryName(before[index].ToOption());
        return name.Match(
            () => false,
            beforeName => EntryName(after[index].ToOption()).Match(
                () => false,
                afterName => string.Equals(beforeName, afterName, StringComparison.OrdinalIgnoreCase)
                    && before.Count(item => EntryName(item.ToOption()).Match(
                        () => false,
                        candidate => string.Equals(beforeName, candidate, StringComparison.OrdinalIgnoreCase))) == 1
                    && after.Count(item => EntryName(item.ToOption()).Match(
                        () => false,
                        candidate => string.Equals(beforeName, candidate, StringComparison.OrdinalIgnoreCase))) == 1));
    }

    private static Option<string> EntryName(Option<JsonNode> node) =>
        node.Bind(value => (value as JsonObject).ToOption())
            .Bind(obj => obj.FirstOrDefault(pair =>
                string.Equals(pair.Key, "Name", StringComparison.OrdinalIgnoreCase)).Value.ToOption())
            .Bind(name => name is JsonValue value && value.TryGetValue<string>(out var text)
                && !string.IsNullOrWhiteSpace(text) ? Some(text) : None);

    private static bool IsSensitiveMask(string text)
    {
        if (text == "....")
        {
            return true;
        }
        if (text.Length is >= 3 and <= 5)
        {
            return text[0] != '.'
                && text[^1] != '.'
                && text[1..^1].All(character => character == '.');
        }
        return text.Length >= 6
            && text[0..2].All(character => character != '.')
            && text[^2..].All(character => character != '.')
            && text[2..^2].All(character => character == '.');
    }

    private static void CollectSecrets(Option<JsonNode> node, string path, Dictionary<string, List<JsonValue>> secrets)
    {
        node.Match(
            () => { },
            value =>
            {
                switch (value)
                {
                    case JsonObject obj:
                        foreach (var (key, child) in obj)
                        {
                            CollectSecrets(child.ToOption(), Join(path, key), secrets);
                        }
                        break;
                    case JsonArray array:
                        for (var index = 0; index < array.Count; index++)
                        {
                            CollectSecrets(array[index].ToOption(), Join(path, index.ToString()), secrets);
                        }
                        break;
                    case JsonValue scalar when path.IsSensitiveConfigurationPath:
                        var name = path.Split(':')[^1];
                        if (!secrets.TryGetValue(name, out var values))
                        {
                            values = [];
                            secrets.Add(name, values);
                        }
                        values.Add(scalar);
                        break;
                }
            });
    }

    private static JsonNode Transform(JsonNode node, string path, Func<string, JsonValue, JsonNode> transform) =>
        node switch
        {
            JsonObject obj => new JsonObject(obj.Select(pair =>
                KeyValuePair.Create(pair.Key, pair.Value is null ? null : Transform(pair.Value, Join(path, pair.Key), transform)))),
            JsonArray array => new JsonArray([..array.Select((value, index) =>
                value is null ? null : Transform(value, Join(path, index.ToString()), transform))]),
            JsonValue value => transform(path, value),
            _ => node.DeepClone()
        };

    private static string Text(JsonValue value) =>
        value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();

    private static bool HasUniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Array)
        {
            return value.EnumerateArray().All(HasUniqueProperties);
        }
        if (value.ValueKind != JsonValueKind.Object)
        {
            return true;
        }
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return value.EnumerateObject().All(property => names.Add(property.Name) && HasUniqueProperties(property.Value));
    }

    private static string Join(string path, string segment) => path.Length == 0 ? segment : $"{path}:{segment}";
}
