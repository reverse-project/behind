using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;

namespace Behind.Common.Configuration;

public static class JsonSchemas
{
    private static readonly ConcurrentDictionary<string, Lazy<JsonSchema>> Validators = new(StringComparer.Ordinal);

    public static JsonObject Describe(string name)
    {
        var resource = $"Behind.Common.Configuration.Schemas.{name}.schema.json";
        using var stream = typeof(JsonSchemas).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"JSON schema resource '{resource}' is missing.");
        return JsonNode.Parse(stream)!.AsObject();
    }

    public static bool IsValid(string name, JsonNode? value) =>
        Validators.GetOrAdd(name, key => new Lazy<JsonSchema>(
            () => JsonSchema.FromText(Describe(key).ToJsonString(),
                new BuildOptions { SchemaRegistry = new SchemaRegistry() }))).Value
            .Evaluate(JsonSerializer.SerializeToElement(value)).IsValid;

    public static void Validate(string name, JsonNode? value)
    {
        if (!IsValid(name, value))
        {
            throw new JsonException($"JSON does not match schema '{name}'.");
        }
    }

    public static void RebaseReferences(JsonNode schema, string prefix)
    {
        if (schema is JsonObject properties)
        {
            if (properties["$ref"] is JsonValue reference && reference.TryGetValue<string>(out var target)
                && target.StartsWith('#'))
            {
                properties["$ref"] = "#" + prefix + target[1..];
            }
            foreach (var child in properties.Select(property => property.Value).OfType<JsonNode>().ToArray())
            {
                RebaseReferences(child, prefix);
            }
        }
        else if (schema is JsonArray items)
        {
            foreach (var child in items.OfType<JsonNode>())
            {
                RebaseReferences(child, prefix);
            }
        }
    }
}
