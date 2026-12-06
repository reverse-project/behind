using System.Collections.Immutable;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Behind.Common;
using Json.Schema;

namespace Behind.Operator.Common;

public static class OperatorJsonNodeExecutors
{
    public static ImmutableArray<IOperatorNodeExecutor> CreateAll(OperatorBuiltInNodeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        ImmutableArray<IOperatorNodeExecutor> executors =
        [
            new JsonValidateExecutor(configuration),
            new JsonSchemaValidateExecutor(configuration),
            new JsonParseExecutor(configuration),
            new JsonFormatExecutor(false, configuration),
            new JsonFormatExecutor(true, configuration)
        ];
        return executors.AddRange(executors.Select(executor => new ExecutionStageNodeExecutor(executor)));
    }
}

internal abstract class JsonExecutor(
    string key, ImmutableArray<OperatorPort> inputs, OperatorDataType output,
    OperatorBuiltInNodeConfiguration configuration, ImmutableArray<OperatorPort> outputs = default)
    : BuiltInExecutor(key, key, OperatorNodeKind.Transformer, OperatorStage.DataCollection,
        inputs, output, configuration, OperatorRetrySafety.Idempotent, outputPorts: outputs)
{
    protected JsonDocument Read(string text, CancellationToken cancellationToken)
    {
        CheckTextLength(text, "JSON");
        byte[] bytes;
        try
        {
            bytes = new UTF8Encoding(false, true).GetBytes(text);
        }
        catch (EncoderFallbackException)
        {
            throw Error("operator.json.invalid", "The JSON text contains invalid Unicode.");
        }
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = int.MaxValue });
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject
                && reader.CurrentDepth >= Configuration.MaximumStructuredDataDepth)
            {
                throw Error("operator.resource.limit", "JSON nesting exceeds the configured depth limit.");
            }
        }

        return JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = Configuration.MaximumStructuredDataDepth });
    }
}

internal sealed class JsonValidateExecutor(OperatorBuiltInNodeConfiguration configuration) : JsonExecutor(
    "operator.transform.validate-json", [Input("value", OperatorDataType.Text)], OperatorDataType.Boolean, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var document = Read(Text(execution, "value").Value, cancellationToken);
            return ValueTask.FromResult(Output(new OperatorBoolean(true)));
        }
        catch (JsonException)
        {
            return ValueTask.FromResult(Output(new OperatorBoolean(false)));
        }
    }
}

internal sealed class JsonSchemaValidateExecutor(OperatorBuiltInNodeConfiguration configuration) : JsonExecutor(
    "operator.transform.validate-json-schema",
    [Input("value", OperatorDataType.Text), Input("schema", OperatorDataType.Text)],
    OperatorDataType.Boolean, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var schemaText = Text(execution, "schema").Value;
        using var schemaDocument = ReadSchema(schemaText, cancellationToken);
        var schemaCount = Count(schemaDocument.RootElement, "operator.json.schema.invalid", cancellationToken);
        long patternCost = 0;
        var quadraticPatterns = false;
        var hasUniqueItems = CheckSchema(schemaDocument.RootElement, true, ref patternCost, ref quadraticPatterns, cancellationToken);
        var referenceCost = OperatorJsonSchemaReferences.Estimate(schemaDocument.RootElement,
            Configuration.MaximumStructuredDataDepth, Configuration.MaximumJsonSchemaEvaluations, cancellationToken);
        if (schemaCount > Configuration.MaximumJsonSchemaEvaluations / schemaCount)
        {
            throw Error("operator.resource.limit", "JSON Schema validation exceeds the configured work limit.");
        }

        var options = new EvaluationOptions { EvaluateAs = SpecVersion.Draft202012, OutputFormat = OutputFormat.Flag };
        try
        {
            if (!MetaSchemas.Draft202012.Evaluate(JsonNode.Parse(schemaText), options).IsValid)
            {
                throw Error("operator.json.schema.invalid", "The JSON Schema is invalid.");
            }

            var schema = JsonSchema.FromText(schemaText);
            var text = Text(execution, "value").Value;
            JsonDocument document;
            try
            {
                document = Read(text, cancellationToken);
            }
            catch (JsonException)
            {
                return ValueTask.FromResult(Output(new OperatorBoolean(false)));
            }

            using (document)
            {
                var inputCount = Count(document.RootElement, "operator.json.invalid", cancellationToken);
                if (referenceCost > Configuration.MaximumJsonSchemaEvaluations / schemaCount
                    || referenceCost * schemaCount > Configuration.MaximumJsonSchemaEvaluations / inputCount)
                {
                    throw Error("operator.resource.limit", "JSON Schema evaluation exceeds the configured work limit.");
                }

                var work = referenceCost * schemaCount * inputCount;
                if (hasUniqueItems && inputCount > Configuration.MaximumJsonSchemaEvaluations / work)
                {
                    throw Error("operator.resource.limit", "JSON Schema evaluation exceeds the configured work limit.");
                }
                if (patternCost > 0 && (patternCost > Configuration.MaximumJsonSchemaEvaluations / referenceCost
                    || (long)text.Length + 1 > Configuration.MaximumJsonSchemaEvaluations / (patternCost * referenceCost)))
                {
                    throw Error("operator.resource.limit", "JSON Schema pattern matching exceeds the configured work limit.");
                }
                if (quadraticPatterns && (long)text.Length + 1 >
                    Configuration.MaximumJsonSchemaEvaluations / (patternCost * referenceCost) / ((long)text.Length + 1))
                {
                    throw Error("operator.resource.limit", "JSON Schema pattern matching exceeds the configured work limit.");
                }

                cancellationToken.ThrowIfCancellationRequested();
                JsonNode? instance;
                try
                {
                    instance = JsonNode.Parse(text);
                }
                catch (ArgumentException)
                {
                    throw Error("operator.json.duplicate", "JSON object property names must be unique.");
                }

                var valid = schema.Evaluate(instance, options).IsValid;
                cancellationToken.ThrowIfCancellationRequested();
                return ValueTask.FromResult(Output(new OperatorBoolean(valid)));
            }
        }
        catch (JsonException)
        {
            throw Error("operator.json.schema.invalid", "The JSON Schema is invalid.");
        }
        catch (JsonSchemaException)
        {
            throw Error("operator.json.schema.invalid", "The JSON Schema is invalid.");
        }
        catch (ArgumentException)
        {
            throw Error("operator.json.schema.invalid", "The JSON Schema is invalid.");
        }
    }

    private JsonDocument ReadSchema(string text, CancellationToken cancellationToken)
    {
        try
        {
            return Read(text, cancellationToken);
        }
        catch (JsonException)
        {
            throw Error("operator.json.schema.invalid", "The JSON Schema is invalid.");
        }
    }

    private int Count(JsonElement root, string errorCode, CancellationToken cancellationToken)
    {
        var pending = new Stack<JsonElement>();
        pending.Push(root);
        var count = 0;
        while (pending.TryPop(out var item))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++count > Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "JSON values exceed the configured item limit.");
            }

            if (item.ValueKind == JsonValueKind.Array)
            {
                foreach (var child in item.EnumerateArray())
                {
                    pending.Push(child);
                }
            }
            else if (item.ValueKind == JsonValueKind.Object)
            {
                var names = new HashSet<string>(StringComparer.Ordinal);
                foreach (var property in item.EnumerateObject())
                {
                    string name;
                    try
                    {
                        name = property.Name;
                    }
                    catch (InvalidOperationException)
                    {
                        throw Error(errorCode, "JSON property names must contain valid Unicode.");
                    }

                    if (!names.Add(name))
                    {
                        throw Error(errorCode, "JSON object property names must be unique.");
                    }

                    pending.Push(property.Value);
                }
            }
            else if (item.ValueKind == JsonValueKind.String)
            {
                try
                {
                    _ = item.GetString();
                }
                catch (InvalidOperationException)
                {
                    throw Error(errorCode, "JSON strings must contain valid Unicode.");
                }
            }
        }

        return count;
    }

    private bool CheckSchema(JsonElement schema, bool root, ref long patternCost, ref bool quadraticPatterns, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        var unique = false;
        foreach (var property in schema.EnumerateObject())
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (property.Name)
            {
                case "$dynamicRef":
                case "$dynamicAnchor":
                case "$recursiveRef":
                case "propertyDependencies":
                    throw Error("operator.json.schema.unsupported", "Dynamic schema references and property dependencies are not supported.");
                case "pattern":
                    if (property.Value.ValueKind == JsonValueKind.String)
                    {
                        CheckPattern(property.Value.GetString()!, ref patternCost, ref quadraticPatterns, cancellationToken);
                    }
                    break;
                case "patternProperties":
                    if (property.Value.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var child in property.Value.EnumerateObject())
                        {
                            CheckPattern(child.Name, ref patternCost, ref quadraticPatterns, cancellationToken);
                            unique |= CheckSchema(child.Value, false, ref patternCost, ref quadraticPatterns, cancellationToken);
                        }
                    }
                    break;
                case "$schema":
                    if (!root || property.Value.ValueKind != JsonValueKind.String
                        || property.Value.GetString() != "https://json-schema.org/draft/2020-12/schema")
                    {
                        throw Error("operator.json.schema.unsupported", "Only JSON Schema draft 2020-12 is supported.");
                    }

                    break;
                case "uniqueItems":
                    unique |= property.Value.ValueKind == JsonValueKind.True;
                    break;
                case "properties":
                case "$defs":
                case "definitions":
                case "dependentSchemas":
                case "dependencies":
                    if (property.Value.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var child in property.Value.EnumerateObject())
                        {
                            unique |= CheckSchema(child.Value, false, ref patternCost, ref quadraticPatterns, cancellationToken);
                        }
                    }

                    break;
                case "allOf":
                case "anyOf":
                case "oneOf":
                case "prefixItems":
                    if (property.Value.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var child in property.Value.EnumerateArray())
                        {
                            unique |= CheckSchema(child, false, ref patternCost, ref quadraticPatterns, cancellationToken);
                        }
                    }

                    break;
                case "items":
                case "contains":
                case "additionalProperties":
                case "additionalItems":
                case "contentSchema":
                case "unevaluatedProperties":
                case "unevaluatedItems":
                case "propertyNames":
                case "not":
                case "if":
                case "then":
                case "else":
                    unique |= CheckSchema(property.Value, false, ref patternCost, ref quadraticPatterns, cancellationToken);
                    break;
            }
        }

        return unique;
    }

    private void CheckPattern(string pattern, ref long patternCost, ref bool quadraticPatterns, CancellationToken cancellationToken)
    {
        if (pattern.Length > Configuration.MaximumRegexPatternCharacters)
        {
            throw Error("operator.resource.limit", "JSON Schema patterns exceed the configured length limit.");
        }

        var inClass = false;
        var repeated = false;
        var alternated = false;
        var repeatable = false;
        for (var index = 0; index < pattern.Length; index++)
        {
            if ((index & 8191) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }
            var character = pattern[index];
            if (character == '\\')
            {
                if (++index == pattern.Length)
                {
                    throw Error("operator.json.schema.invalid", "The JSON Schema pattern is invalid.");
                }
                var escaped = pattern[index];
                if (char.IsLetterOrDigit(escaped) && "dDsSwWbB".IndexOf(escaped) < 0)
                {
                    throw Error("operator.json.schema.unsupported", "The JSON Schema pattern is unsupported.");
                }
                repeatable = escaped is not ('b' or 'B');
            }
            else if (character == '[')
            {
                if (inClass)
                {
                    throw Error("operator.json.schema.unsupported", "The JSON Schema pattern is unsupported.");
                }
                inClass = true;
                repeatable = false;
            }
            else if (character == ']')
            {
                inClass = false;
                repeatable = true;
            }
            else if (!inClass && character is '*' or '+' or '?' or '{')
            {
                if (repeated || alternated)
                {
                    throw Error("operator.json.schema.unsupported", "The JSON Schema pattern is unsupported.");
                }

                var terminalRepetition = character != '{' && index == pattern.Length - 1;
                if (!pattern.StartsWith('^') && !terminalRepetition)
                {
                    if (character == '{')
                    {
                        var closingIndex = index;
                        CheckCountedRepetition(pattern, ref closingIndex);
                        terminalRepetition = closingIndex == pattern.Length - 1;
                    }
                    if (!terminalRepetition)
                    {
                        quadraticPatterns = true;
                    }
                }
                if (!repeatable)
                {
                    throw Error("operator.json.schema.invalid", "The JSON Schema pattern is invalid.");
                }
                if (character == '{')
                {
                    CheckCountedRepetition(pattern, ref index);
                }
                repeated = true;
                repeatable = false;
            }
            else if (!inClass && character == '|')
            {
                if (repeated)
                {
                    throw Error("operator.json.schema.unsupported", "The JSON Schema pattern is unsupported.");
                }

                alternated = true;
                repeatable = false;
            }
            else if (!inClass && "{}()".Contains(character))
            {
                throw Error("operator.json.schema.unsupported", "The JSON Schema pattern is unsupported.");
            }
            else if (!inClass)
            {
                repeatable = character is not ('^' or '$');
            }
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.ECMAScript, TimeSpan.FromMilliseconds(Configuration.RegexTimeoutMilliseconds));
        }
        catch (ArgumentException)
        {
            throw Error("operator.json.schema.invalid", "The JSON Schema pattern is invalid.");
        }
        patternCost += (long)pattern.Length + 1;
    }

    private void CheckCountedRepetition(string pattern, ref int index)
    {
        index++;
        var minimum = ReadCount(pattern, ref index);
        if (index < pattern.Length && pattern[index] == ',')
        {
            index++;
            if (index < pattern.Length && char.IsAsciiDigit(pattern[index]))
            {
                var maximum = ReadCount(pattern, ref index);
                if (maximum < minimum)
                {
                    throw Error("operator.json.schema.invalid", "The JSON Schema pattern is invalid.");
                }
            }
        }
        if (index >= pattern.Length || pattern[index] != '}')
        {
            throw Error("operator.json.schema.invalid", "The JSON Schema pattern is invalid.");
        }
    }

    private int ReadCount(string pattern, ref int index)
    {
        if (index >= pattern.Length || !char.IsAsciiDigit(pattern[index]))
        {
            throw Error("operator.json.schema.invalid", "The JSON Schema pattern is invalid.");
        }

        var count = 0;
        var limit = Configuration.MaximumTextCharacters;
        while (index < pattern.Length && char.IsAsciiDigit(pattern[index]))
        {
            var digit = pattern[index++] - '0';
            if (count > limit / 10 || count == limit / 10 && digit > limit % 10)
            {
                throw Error("operator.resource.limit", "JSON Schema repetition exceeds the configured text limit.");
            }
            count = count * 10 + digit;
        }
        return count;
    }
}

internal sealed class JsonFormatExecutor(bool indented, OperatorBuiltInNodeConfiguration configuration) : JsonExecutor(
    indented ? "operator.transform.beautify-json" : "operator.transform.minify-json",
    [Input("value", OperatorDataType.Text)], OperatorDataType.Text, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var document = Read(Text(execution, "value").Value, cancellationToken);
            using var stream = new JsonOutputStream(Configuration.MaximumTextCharacters, cancellationToken);
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Indented = indented,
                MaxDepth = Configuration.MaximumStructuredDataDepth
            }))
            {
                document.RootElement.WriteTo(writer);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Output(new OperatorText(Encoding.UTF8.GetString(stream.ToArray()))));
        }
        catch (JsonException)
        {
            throw Error("operator.json.invalid", "The JSON document is invalid.");
        }
    }
}

internal sealed class JsonOutputStream(int limit, CancellationToken cancellationToken) : MemoryStream
{
    public override void Write(byte[] buffer, int offset, int count)
    {
        CheckLength(count);
        base.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        CheckLength(buffer.Length);
        base.Write(buffer);
    }

    private void CheckLength(int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Length + count > limit)
        {
            throw new OperatorExecutionException("operator.resource.limit", "Formatted JSON exceeds the configured character limit.");
        }
    }
}

internal sealed class JsonParseExecutor(OperatorBuiltInNodeConfiguration configuration) : JsonExecutor(
    "operator.transform.parse-json", [Input("value", OperatorDataType.Text)], OperatorDataType.Object, configuration,
    [
        new OperatorPort("object", OperatorDataType.Object, false),
        new OperatorPort("list", OperatorDataType.List, false),
        new OperatorPort("text", OperatorDataType.Text, false),
        new OperatorPort("number", OperatorDataType.Number, false),
        new OperatorPort("boolean", OperatorDataType.Boolean, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            using var document = Read(Text(execution, "value").Value, cancellationToken);
            var count = 0;
            var value = Convert(document.RootElement, ref count, cancellationToken);
            var port = value switch
            {
                OperatorObject => "object",
                OperatorList => "list",
                OperatorText => "text",
                OperatorNumber => "number",
                OperatorBoolean => "boolean",
                _ => throw Error("operator.json.unsupported", "The JSON value cannot be represented.")
            };
            return ValueTask.FromResult(Output(port, value));
        }
        catch (JsonException)
        {
            throw Error("operator.json.invalid", "The JSON document is invalid.");
        }
    }

    private OperatorValue Convert(JsonElement element, ref int count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (++count > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "JSON values exceed the configured item limit.");
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                var properties = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
                foreach (var property in element.EnumerateObject())
                {
                    string name;
                    try
                    {
                        name = property.Name;
                    }
                    catch (InvalidOperationException)
                    {
                        throw Error("operator.json.invalid", "A JSON property name contains invalid Unicode.");
                    }

                    if (properties.ContainsKey(name))
                    {
                        throw Error("operator.json.duplicate", "JSON object property names must be unique.");
                    }

                    properties.Add(name, Convert(property.Value, ref count, cancellationToken));
                }

                return new OperatorObject(properties.ToImmutable());
            case JsonValueKind.Array:
                var values = ImmutableArray.CreateBuilder<OperatorValue>();
                foreach (var item in element.EnumerateArray())
                {
                    values.Add(Convert(item, ref count, cancellationToken));
                }

                return new OperatorList(values.ToImmutable());
            case JsonValueKind.String:
                try
                {
                    return new OperatorText(element.GetString() ?? throw Error("operator.json.invalid", "Invalid JSON string."));
                }
                catch (InvalidOperationException)
                {
                    throw Error("operator.json.invalid", "A JSON string contains invalid Unicode.");
                }
            case JsonValueKind.Number:
                if (!element.TryGetDecimal(out var number) || !OperatorNumericText.RepresentsExactly(element.GetRawText(), number))
                {
                    throw Error("operator.json.number", "The JSON number cannot be represented exactly.");
                }

                return new OperatorNumber(number);
            case JsonValueKind.True:
                return new OperatorBoolean(true);
            case JsonValueKind.False:
                return new OperatorBoolean(false);
            default:
                throw Error("operator.json.unsupported", "JSON null cannot be represented as an Operator value.");
        }
    }

}
