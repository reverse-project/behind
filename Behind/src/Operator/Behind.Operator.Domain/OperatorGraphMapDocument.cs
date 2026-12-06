using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Behind.Common.Configuration;

namespace Behind.Operator.Domain;

[TypeConverter(typeof(OperatorGraphMapDocumentTypeConverter))]
[JsonConverter(typeof(OperatorGraphMapDocumentJsonConverterFactory))]
[JsonSchemaResource("operator-graph-map-1.0.0")]
public sealed record OperatorGraphMapDocument(OperatorGraphMap Graph)
{
    public const string SchemaVersion = "1.0.0";
}

public sealed class OperatorGraphMapDocumentJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(OperatorGraphMapDocument);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => new Converter();

    private sealed class Converter : JsonConverter<OperatorGraphMapDocument>
    {
        private static readonly JsonSerializerOptions Options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();

        public override bool HandleNull => true;

        public override OperatorGraphMapDocument Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var json = JsonNode.Parse(ref reader);
            JsonSchemas.Validate("operator-graph-map-1.0.0", json);
            return new OperatorGraphMapDocument(json!["graph"]!.Deserialize<OperatorGraphMap>(Options)
                ?? throw new JsonException("A graph map is required."));
        }

        public override void Write(Utf8JsonWriter writer, OperatorGraphMapDocument value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                throw new JsonException("A graph map is required.");
            }
            var json = new JsonObject
            {
                ["schemaVersion"] = OperatorGraphMapDocument.SchemaVersion,
                ["graph"] = JsonSerializer.SerializeToNode(value.Graph, Options)
            };
            JsonSchemas.Validate("operator-graph-map-1.0.0", json);
            json.WriteTo(writer);
        }
    }
}

public sealed class OperatorGraphMapDocumentTypeConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string json
            ? JsonSerializer.Deserialize<OperatorGraphMapDocument>(json) ?? throw new JsonException("A graph map is required.")
            : base.ConvertFrom(context, culture, value);

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType) =>
        destinationType == typeof(string) && value is OperatorGraphMapDocument document
            ? JsonSerializer.Serialize(document)
            : base.ConvertTo(context, culture, value, destinationType);
}
