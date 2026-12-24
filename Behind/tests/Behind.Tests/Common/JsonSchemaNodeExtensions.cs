using System.Text.Json;
using System.Text.Json.Nodes;

namespace Json.Schema;

internal static class JsonSchemaTestHelper
{
    public static JsonSchema FromText(string jsonText) =>
        JsonSchema.FromText(jsonText, new BuildOptions { SchemaRegistry = new SchemaRegistry() });

    public static EvaluationResults Evaluate(this JsonSchema schema, JsonNode? instance) =>
        schema.Evaluate(JsonSerializer.SerializeToElement(instance));
}
