using System.Collections.Immutable;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

[TypeConverter(typeof(OperatorGraphDocumentTypeConverter))]
[JsonConverter(typeof(OperatorGraphDocumentJsonConverterFactory))]
[JsonSchemaResource("operator-graph-1.1.0")]
public sealed record OperatorGraphDocument(OperatorGraph Graph, ImmutableArray<OperatorGraph> ChildGraphs)
{
    public const string SchemaVersion = "1.1.0";
    public const string PreviousSchemaVersion = "1.0.0";

    public static Validation<OperatorGraphDocument> Create(OperatorGraph graph, IEnumerable<OperatorGraph> availableGraphs)
    {
        var catalog = new Dictionary<VersionedKey<Guid>, OperatorGraph> { [graph.Id] = graph };
        foreach (var child in availableGraphs)
        {
            if (child.Id == graph.Id && child == graph)
            {
                continue;
            }

            if (!catalog.TryAdd(child.Id, child))
            {
                return Invalid<OperatorGraphDocument>(Error("operator.document.conflictingRevision"));
            }
        }

        var children = ImmutableArray.CreateBuilder<OperatorGraph>();
        var visited = new HashSet<VersionedKey<Guid>>();
        var errors = new List<Error>();
        Visit(graph, []);
        return errors.Count > 0
            ? Invalid<OperatorGraphDocument>(errors.ToImmutableArray())
            : new OperatorGraphDocument(graph, children.ToImmutable());

        void Visit(OperatorGraph current, ImmutableHashSet<Guid> ancestors)
        {
            if (ancestors.Contains(current.Id.Key))
            {
                errors.Add(Error("operator.document.recursiveGraph"));
                return;
            }

            if (!visited.Add(current.Id))
            {
                return;
            }

            if (current.Subgraphs.IsDefault)
            {
                errors.Add(Error("operator.document.uninitializedSubgraphs"));
                return;
            }

            if (current.Id != graph.Id)
            {
                children.Add(current);
            }

            foreach (var invocation in current.Subgraphs)
            {
                if (!catalog.TryGetValue(invocation.ChildGraphId, out var child))
                {
                    errors.Add(Error("operator.document.missingChildRevision"));
                }
                else
                {
                    Visit(child, ancestors.Add(current.Id.Key));
                }
            }
        }
    }
}

public sealed class OperatorGraphDocumentJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(OperatorGraphDocument);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => new Converter();

    private sealed class Converter : JsonConverter<OperatorGraphDocument>
    {
        public override bool HandleNull => true;

        public override OperatorGraphDocument Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var json = JsonNode.Parse(ref reader) as JsonObject
                ?? throw new JsonException("A graph bundle is required.");
            var version = json["schemaVersion"] is JsonValue versionValue
                && versionValue.TryGetValue<string>(out var parsedVersion)
                    ? parsedVersion
                    : throw new JsonException("A graph schema version is required.");
            var schemaName = version switch
            {
                OperatorGraphDocument.PreviousSchemaVersion => "operator-graph-1.0.0",
                OperatorGraphDocument.SchemaVersion => "operator-graph-1.1.0",
                _ => throw new JsonException($"Unsupported graph schema version '{version}'.")
            };
            JsonSchemas.Validate(schemaName, json);
            var graph = json!["graph"].Deserialize<OperatorGraph>(GraphOptions)
                ?? throw new JsonException("A graph is required.");
            var children = json["childGraphs"].Deserialize<ImmutableArray<OperatorGraph>>(GraphOptions);
            var document = Validate(new OperatorGraphDocument(graph, children));
            return document;
        }

        public override void Write(Utf8JsonWriter writer, OperatorGraphDocument value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                throw new JsonException("A graph bundle is required.");
            }

            Validate(value);
            var version = ContainsLayout(value)
                ? OperatorGraphDocument.SchemaVersion
                : OperatorGraphDocument.PreviousSchemaVersion;
            var schemaName = version == OperatorGraphDocument.SchemaVersion
                ? "operator-graph-1.1.0"
                : "operator-graph-1.0.0";
            var json = new JsonObject
            {
                ["schemaVersion"] = version,
                ["graph"] = JsonSerializer.SerializeToNode(value.Graph, GraphOptions),
                ["childGraphs"] = JsonSerializer.SerializeToNode(value.ChildGraphs, GraphOptions)
            };
            JsonSchemas.Validate(schemaName, json);
            json.WriteTo(writer);
        }

        private static bool ContainsLayout(OperatorGraphDocument value) =>
            value.Graph.Layout is not null || value.ChildGraphs.Any(graph => graph.Layout is not null);
    }

    private static OperatorGraphDocument Validate(OperatorGraphDocument value)
    {
        if (value.ChildGraphs.IsDefault)
        {
            throw new JsonException("Child graphs must be initialized.");
        }

        var result = OperatorGraphDocument.Create(value.Graph, value.ChildGraphs);
        return result.Match(
            errors => throw new JsonException(string.Join("; ", errors)),
            document => document.ChildGraphs.Length == value.ChildGraphs.Length
                ? value : throw new JsonException("The bundle contains unreferenced child graphs."));
    }

    private static readonly JsonSerializerOptions GraphOptions = CreateOptions();

    public static JsonSerializerOptions CreateOptions()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            (Type Type, string Token)[] derived = info.Type == typeof(OperatorInput)
                ? [(typeof(OperatorLiteralInput), "literal"), (typeof(OperatorFixtureInput), "fixture"),
                    (typeof(OperatorOutputInput), "output"), (typeof(OperatorGraphInput), "graphInput"), (typeof(OperatorEntityInput), "entity")]
                : info.Type == typeof(OperatorGraphEntity)
                    ? [(typeof(OperatorFixtureEntity), "fixture"), (typeof(OperatorNodeEntity), "node"),
                        (typeof(OperatorNodeInputEntity), "nodeInput"), (typeof(OperatorNodeOutputEntity), "nodeOutput"),
                        (typeof(OperatorGraphInputEntity), "graphInput"), (typeof(OperatorGraphOutputEntity), "graphOutput")]
                    : info.Type == typeof(OperatorValue)
                        ? [(typeof(OperatorText), "text"), (typeof(OperatorTextList), "textList"), (typeof(OperatorSecretReference), "secret"),
                            (typeof(OperatorNumber), "number"), (typeof(OperatorBoolean), "boolean"), (typeof(OperatorDate), "date"),
                            (typeof(OperatorTime), "time"), (typeof(OperatorDateTime), "dateTime"),
                            (typeof(OperatorList), "list"), (typeof(OperatorObject), "object")]
                        : [];
            if (derived.Length > 0)
            {
                info.PolymorphismOptions = new JsonPolymorphismOptions { TypeDiscriminatorPropertyName = "kind" };
                foreach (var type in derived)
                {
                    info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(type.Type, type.Token));
                }
            }

            if (typeof(OperatorValue).IsAssignableFrom(info.Type))
            {
                var property = info.Properties.FirstOrDefault(property => property.Name == "type");
                if (property is not null)
                {
                    info.Properties.Remove(property);
                }
            }
        });
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            TypeInfoResolver = resolver,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, false));
        return options;
    }
}

public sealed class OperatorGraphDocumentTypeConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string json
            ? JsonSerializer.Deserialize<OperatorGraphDocument>(json) ?? throw new JsonException("A graph bundle is required.")
            : base.ConvertFrom(context, culture, value);

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType) =>
        destinationType == typeof(string) && value is OperatorGraphDocument document
            ? JsonSerializer.Serialize(document)
            : base.ConvertTo(context, culture, value, destinationType);
}
