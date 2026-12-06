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

namespace Behind.Operator.Domain;

public abstract record OperatorEntityDefinition;

public sealed record OperatorNodeDefinition(OperatorCapabilityReference Capability) : OperatorEntityDefinition
{
    public ImmutableDictionary<string, OperatorValue> Configuration { get; init; } =
        ImmutableDictionary<string, OperatorValue>.Empty;
}

public sealed record OperatorFixtureDefinition(OperatorValue Value) : OperatorEntityDefinition;

public sealed record OperatorPortDefinition(OperatorDataType Type, bool Required) : OperatorEntityDefinition;

public sealed record OperatorTriggerDefinition(
    OperatorTriggerKind Kind, ImmutableDictionary<string, OperatorValue> Parameters) : OperatorEntityDefinition;

public sealed record OperatorDataModelDefinition(ImmutableArray<OperatorDataField> Fields) : OperatorEntityDefinition;

[TypeConverter(typeof(OperatorEntityDocumentTypeConverter))]
[JsonConverter(typeof(OperatorEntityDocumentJsonConverterFactory))]
[JsonSchemaResource("operator-entity-1.0.0")]
public sealed record OperatorEntityDocument(VersionedKey<Guid> Id, string Name, OperatorEntityDefinition Definition)
{
    public const string SchemaVersion = "1.0.0";
}

public sealed class OperatorEntityDocumentJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(OperatorEntityDocument);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => new Converter();

    private sealed record Payload(string SchemaVersion, VersionedKey<Guid> Id, string Name, OperatorEntityDefinition Definition);

    private sealed class Converter : JsonConverter<OperatorEntityDocument>
    {
        public override bool HandleNull => true;

        public override OperatorEntityDocument Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var json = JsonNode.Parse(ref reader);
            JsonSchemas.Validate("operator-entity-1.0.0", json);
            var payload = json!.Deserialize<Payload>(EntityOptions) ?? throw new JsonException("An entity is required.");
            var document = new OperatorEntityDocument(payload.Id, payload.Name, payload.Definition);
            ValidateDataModel(document);
            return document;
        }

        public override void Write(Utf8JsonWriter writer, OperatorEntityDocument value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                throw new JsonException("An entity is required.");
            }

            try
            {
                ValidateDataModel(value);
                var json = JsonSerializer.SerializeToNode(
                    new Payload(OperatorEntityDocument.SchemaVersion, value.Id, value.Name, value.Definition), EntityOptions);
                JsonSchemas.Validate("operator-entity-1.0.0", json);
                json!.WriteTo(writer);
            }

            catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
            {
                throw new JsonException("The entity cannot be serialized.", exception);
            }
        }

        private static void ValidateDataModel(OperatorEntityDocument document)
        {
            if (document.Definition is OperatorDataModelDefinition definition
                && !new OperatorDataModel(document.Id, document.Name, definition.Fields).Validate().IsValid)
            {
                throw new JsonException("The data model fields or identifiers are invalid.");
            }
        }
    }

    private static readonly JsonSerializerOptions EntityOptions = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();
        var resolver = (DefaultJsonTypeInfoResolver)options.TypeInfoResolver!;
        resolver.Modifiers.Add(info =>
        {
            if (info.Type == typeof(OperatorEntityDefinition))
            {
                info.PolymorphismOptions = new JsonPolymorphismOptions { TypeDiscriminatorPropertyName = "definitionType" };
                info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(typeof(OperatorNodeDefinition), "node"));
                info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(typeof(OperatorFixtureDefinition), "fixture"));
                info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(typeof(OperatorPortDefinition), "port"));
                info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(typeof(OperatorTriggerDefinition), "trigger"));
                info.PolymorphismOptions.DerivedTypes.Add(new JsonDerivedType(typeof(OperatorDataModelDefinition), "dataModel"));
            }
        });
        return options;
    }
}

public sealed class OperatorEntityDocumentTypeConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string json
            ? JsonSerializer.Deserialize<OperatorEntityDocument>(json) ?? throw new JsonException("An entity is required.")
            : base.ConvertFrom(context, culture, value);

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType) =>
        destinationType == typeof(string) && value is OperatorEntityDocument document
            ? JsonSerializer.Serialize(document)
            : base.ConvertTo(context, culture, value, destinationType);
}
