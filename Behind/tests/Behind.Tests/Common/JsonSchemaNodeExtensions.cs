using System.Text.Json;
using System.Text.Json.Nodes;

namespace Json.Schema;

internal static class JsonSchemaTestHelper
{
    public static JsonSchema FromText(string jsonText) =>
        JsonSchema.FromText(jsonText, new BuildOptions { SchemaRegistry = new SchemaRegistry() });

    extension(JsonSchema schema)
    {
        public EvaluationResults Evaluate(JsonNode? instance) =>
            schema.Evaluate(JsonSerializer.SerializeToElement(instance));
    }
}
