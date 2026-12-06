using System.Text.Json;

namespace Behind.Operator.Common;

internal static class OperatorJsonSchemaReferences
{
    public static long Estimate(JsonElement root, int maximumDepth, long maximumWork, CancellationToken cancellationToken)
    {
        var nodes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var anchors = new Dictionary<string, string>(StringComparer.Ordinal);
        Collect(root, "#", true);
        var active = new HashSet<string>(StringComparer.Ordinal);
        var costs = new Dictionary<string, (long Cost, int Height)>(StringComparer.Ordinal);
        return Visit("#", 1).Cost;

        void Collect(JsonElement schema, string path, bool isRoot)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var edges = new List<string>();
            nodes.Add(path, edges);
            if (schema.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            foreach (var property in schema.EnumerateObject())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (property.Name == "$id" && !isRoot)
                {
                    throw new OperatorExecutionException("operator.json.schema.unsupported", "Nested schema identifiers are not supported.");
                }

                if (property.Name == "$anchor")
                {
                    if (property.Value.ValueKind != JsonValueKind.String
                        || !anchors.TryAdd("#" + property.Value.GetString(), path))
                    {
                        throw new OperatorExecutionException("operator.json.schema.invalid", "Schema anchors must be unique text values.");
                    }
                }

                if (property.Name == "$ref")
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        throw new OperatorExecutionException("operator.json.schema.invalid", "A schema reference must be text.");
                    }

                    var reference = property.Value.GetString()!;
                    if (!reference.StartsWith('#'))
                    {
                        throw new OperatorExecutionException("operator.json.schema.unsupported", "External schema references are not supported.");
                    }

                    var fragment = Uri.UnescapeDataString(reference[1..]);
                    edges.Add("#" + fragment);
                }
                else if (property.Name is "properties" or "patternProperties" or "$defs" or "definitions" or "dependentSchemas" or "dependencies")
                {
                    if (property.Value.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var child in property.Value.EnumerateObject())
                        {
                            Add(child.Value, Path(path, property.Name, child.Name));
                        }
                    }
                }
                else if (property.Name is "allOf" or "anyOf" or "oneOf" or "prefixItems")
                {
                    if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        var index = 0;
                        foreach (var child in property.Value.EnumerateArray())
                        {
                            Add(child, Path(path, property.Name, (index++).ToString(System.Globalization.CultureInfo.InvariantCulture)));
                        }
                    }
                }
                else if (property.Name is "items" or "contains" or "additionalProperties" or "additionalItems"
                    or "contentSchema" or "unevaluatedProperties" or "unevaluatedItems" or "propertyNames"
                    or "not" or "if" or "then" or "else")
                {
                    Add(property.Value, Path(path, property.Name));
                }
            }

            void Add(JsonElement child, string childPath)
            {
                if (child.ValueKind is JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False)
                {
                    edges.Add(childPath);
                    Collect(child, childPath, false);
                }
            }
        }

        (long Cost, int Height) Visit(string path, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (path.Length > 1 && path[1] != '/')
            {
                if (!anchors.TryGetValue(path, out var target))
                {
                    throw new OperatorExecutionException("operator.json.schema.invalid", "The JSON Schema reference target is missing or is not a schema.");
                }

                path = target;
            }

            if (depth > maximumDepth)
            {
                throw new OperatorExecutionException("operator.resource.limit", "JSON Schema reference nesting exceeds the configured depth limit.");
            }

            if (costs.TryGetValue(path, out var cached))
            {
                if (cached.Height > maximumDepth - depth + 1)
                {
                    throw new OperatorExecutionException("operator.resource.limit", "JSON Schema reference nesting exceeds the configured depth limit.");
                }

                return cached;
            }

            if (!nodes.TryGetValue(path, out var edges))
            {
                throw new OperatorExecutionException("operator.json.schema.invalid", "The JSON Schema reference target is missing or is not a schema.");
            }

            if (!active.Add(path))
            {
                throw new OperatorExecutionException("operator.json.schema.unsupported", "Cyclic JSON Schema references are not supported.");
            }

            long total = 1;
            var height = 1;
            foreach (var edge in edges)
            {
                var child = Visit(edge, depth + 1);
                if (child.Cost > maximumWork - total)
                {
                    throw new OperatorExecutionException("operator.resource.limit", "JSON Schema evaluation exceeds the configured work limit.");
                }

                total += child.Cost;
                height = Math.Max(height, child.Height + 1);
            }

            active.Remove(path);
            var result = (total, height);
            costs.Add(path, result);
            return result;
        }
    }

    private static string Path(string parent, params string[] segments) =>
        parent + "/" + string.Join("/", segments.Select(segment =>
            segment.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)));
}
